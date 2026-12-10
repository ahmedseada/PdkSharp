// Padauk programmer. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.

using PadaukProgrammer;

// The engine keeps its state in static fields (one programmer per firmware): the tests run one at a time.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace PadaukProgrammer.Tests;

/// <summary>The other end of the link: the chunks the PC sent, as the board reads them, and what the board answered.</summary>
internal sealed class Wire
{
    public Queue<byte[]> Incoming { get; } = new();

    public List<byte> Outgoing { get; } = [];

    public int Offset { get; set; }   // how much of Incoming's first chunk the board has read
}

/// <summary>A link that gives the board the PC's chunks one at a time (a chunk never runs into the next).</summary>
internal readonly struct FakeLink(Wire wire) : IHostLink
{
    public int Read(Span<byte> buffer)
    {
        if (wire.Incoming.Count == 0)
        {
            return 0;
        }

        var chunk = wire.Incoming.Peek();
        var count = Math.Min(buffer.Length, chunk.Length - wire.Offset);
        chunk.AsSpan(wire.Offset, count).CopyTo(buffer);
        wire.Offset += count;
        if (wire.Offset == chunk.Length)
        {
            wire.Incoming.Dequeue();
            wire.Offset = 0;
        }

        return count;
    }

    public void Write(ReadOnlySpan<byte> bytes) => wire.Outgoing.AddRange(bytes.ToArray());
}

/// <summary>What the fake board shows: its LEDs, its button and its clock.</summary>
internal sealed class BoardState
{
    public int Leds { get; set; } = -1;   // -1 until the engine sets them

    public bool Button { get; set; }

    public int Milliseconds { get; set; }
}

internal readonly struct FakeBoard(BoardState state) : IBoard
{
    public int HardwareMinor => 1;

    public void SetLeds(int mask) => state.Leds = mask;

    public bool ButtonPressed() => state.Button;

    public int Milliseconds => state.Milliseconds;
}

/// <summary>An engine on a fake link and board, started afresh; the PC's side of the protocol.</summary>
internal sealed class Session
{
    private readonly Wire _wire = new();
    private FakeLink _link;
    private FakeBoard _board;

    public Session()
    {
        Engine.Reset();
        _link = new FakeLink(_wire);
        _board = new FakeBoard(Board);
    }

    public BoardState Board { get; } = new();

    /// <summary>Sends one chunk of bytes and lets the engine take all of it.</summary>
    public void Send(params byte[] chunk)
    {
        _wire.Incoming.Enqueue(chunk);
        while (_wire.Incoming.Count > 0)
        {
            Engine.Poll(ref _link, ref _board);
        }
    }

    /// <summary>A command frame, as easypdkprog writes it: the command, the payload's length, the payload.</summary>
    public void Command(char command, params byte[] payload) =>
        Send([(byte)command, (byte)payload.Length, .. payload]);

    public void Wait(int milliseconds) => Board.Milliseconds += milliseconds;

    /// <summary>Every byte the board sent since the last call.</summary>
    public byte[] Output()
    {
        var bytes = _wire.Outgoing.ToArray();
        _wire.Outgoing.Clear();
        return bytes;
    }

    /// <summary>
    /// The answers the board sent since the last call, each read as easypdkprog reads one: a type, a length of two bytes
    /// (low first), the payload; anything left over fails the test.
    /// </summary>
    public List<(char Type, byte[] Payload)> Answers()
    {
        var bytes = Output();
        var answers = new List<(char, byte[])>();
        var at = 0;
        while (at < bytes.Length)
        {
            Assert.True(bytes.Length - at >= 3, $"a header cut short at byte {at}: {Convert.ToHexString(bytes)}");
            var length = bytes[at + 1] | (bytes[at + 2] << 8);
            Assert.True(bytes.Length - at - 3 >= length, $"a payload cut short at byte {at}: {Convert.ToHexString(bytes)}");
            answers.Add(((char)bytes[at], bytes.AsSpan(at + 3, length).ToArray()));
            at += 3 + length;
        }

        return answers;
    }

    /// <summary>The one answer the board sent since the last call.</summary>
    public (char Type, byte[] Payload) Answer() => Assert.Single(Answers());
}
