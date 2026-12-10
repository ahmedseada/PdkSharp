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

/// <summary>
/// The analog stage of the classic ESP32 board as the tests model it: an 8-bit DAC (0 to its full scale), an LM358
/// stage per supply (gain, an output no higher than its supply less its headroom, and a floor), a 100k/20k divider and
/// a 12-bit ADC against 3.3 V (quantised), with errors to set: the DAC's real full scale, the gains, a sense that reads
/// low or high, a broken sense, a missing +15 V.
/// </summary>
internal sealed class AnalogStage
{
    public int Steps { get; set; } = 256;

    public double DacFullScaleVolts { get; set; } = 3.3;

    public double VddGain { get; set; } = 2.0;

    public double VppGain { get; set; } = 1 + 20.0 / 6.8;

    /// <summary>The op-amp's supply (0: the +15 V source is missing).</summary>
    public double SupplyVolts { get; set; } = 15.0;

    /// <summary>How far below its supply the LM358's output can go (TI: 2 V typical at 10 kohm).</summary>
    public double HeadroomVolts { get; set; } = 2.0;

    public double FloorVolts { get; set; } = 0.005;

    /// <summary>The measurement reads the true output times this (0.98: a sense 2 % low).</summary>
    public double SenseFactor { get; set; } = 1.0;

    public bool SenseBroken { get; set; }

    public int[] Step { get; } = new int[2];

    /// <summary>The highest true output each supply has had, in volts.</summary>
    public double[] Highest { get; } = new double[2];

    public List<(Supply Supply, int Step)> Moves { get; } = [];

    public double TrueVolts(Supply supply)
    {
        if (SupplyVolts <= 0)
        {
            return 0;
        }

        var gain = supply == Supply.Vdd ? VddGain : VppGain;
        var ideal = Step[(int)supply] * DacFullScaleVolts / (Steps - 1) * gain;
        return Math.Min(SupplyVolts - HeadroomVolts, Math.Max(FloorVolts, ideal));
    }

    public void Set(Supply supply, int step)
    {
        Assert.InRange(step, 0, Steps - 1);
        Step[(int)supply] = step;
        Moves.Add((supply, step));
        Highest[(int)supply] = Math.Max(Highest[(int)supply], TrueVolts(supply));
    }

    public int MeasureMillivolts(Supply supply)
    {
        if (SenseBroken)
        {
            return 0;
        }

        // the divider's output (/6) on a 12-bit ADC against 3.3 V, then times 6 again
        var atPin = TrueVolts(supply) * SenseFactor / 6;
        var reading = Math.Min(4095, (int)Math.Round(atPin / 3.3 * 4096));
        return (int)Math.Round(reading * 3300.0 / 4096 * 6);
    }
}

/// <summary>What the fake board shows: its LEDs, its button, its clock and its analog stage.</summary>
internal sealed class BoardState
{
    public int Leds { get; set; } = -1;   // -1 until the engine sets them

    public bool Button { get; set; }

    public long Microseconds { get; set; }

    public AnalogStage Analog { get; } = new();
}

internal readonly struct FakeBoard(BoardState state) : IBoard
{
    public int HardwareMinor => 1;

    public void SetLeds(int mask) => state.Leds = mask;

    public bool ButtonPressed() => state.Button;

    public int Milliseconds => (int)(state.Microseconds / 1000);

    public int ControlSteps => state.Analog.Steps;

    // the design's numbers, as the ESP32 board gives them: 3.3 V times the stage's gain
    public int FullScaleMillivolts(Supply supply) => supply == Supply.Vdd ? 6600 : 13006;

    public int LimitMillivolts(Supply supply) => supply == Supply.Vdd ? 6000 : 11000;

    public void SetControl(Supply supply, int step) => state.Analog.Set(supply, step);

    public int MeasureMillivolts(Supply supply) => state.Analog.MeasureMillivolts(supply);

    public int ReferenceMillivolts => 3300;

    public int SettleMicroseconds => 1000;

    public void DelayMicroseconds(int microseconds) => state.Microseconds += microseconds;
}

/// <summary>An engine on a fake link and board, started as the firmware starts; the PC's side of the protocol.</summary>
internal sealed class Session
{
    private readonly Wire _wire = new();
    private FakeLink _link;
    private FakeBoard _board;

    public Session(Action<AnalogStage>? analog = null)
    {
        analog?.Invoke(Board.Analog);
        _link = new FakeLink(_wire);
        _board = new FakeBoard(Board);
        Engine.Start(ref _board);
        Board.Analog.Moves.Clear();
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

    /// <summary>'O' with VDD and VPP in millivolts.</summary>
    public void SetVoltages(int vddMillivolts, int vppMillivolts) =>
        Command('O', [.. BitConverter.GetBytes(vddMillivolts), .. BitConverter.GetBytes(vppMillivolts)]);

    public void Wait(int milliseconds) => Board.Microseconds += milliseconds * 1000L;

    /// <summary>Lets time pass with nothing from the PC, the engine polling once a millisecond.</summary>
    public void Idle(int milliseconds)
    {
        for (var i = 0; i < milliseconds; i++)
        {
            Wait(1);
            Engine.Poll(ref _link, ref _board);
        }
    }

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
