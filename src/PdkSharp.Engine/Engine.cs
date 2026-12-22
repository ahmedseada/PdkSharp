// PdkSharp: a Padauk programmer whose firmware is C#, built with ChipSharp.
// Copyright (C) 2026 Ahmed Seada
//
// The framing, the command handling and the IC buffer follow free-pdk's Easy PDK programmer firmware
// (easy-pdk-programmer-software, Firmware/source/Src/fpdkusb.c, Copyright (C) 2019-2020 freepdk,
// https://free-pdk.github.io), so that easypdkprog drives this programmer as it drives an Easy PDK.
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later
// version. This program is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the
// implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the GNU General Public License for more
// details. You should have received a copy of the GNU General Public License along with this program. If not, see
// <https://www.gnu.org/licenses/>.

using System;
using System.Buffers.Binary;

namespace PdkSharp;

/// <summary>
/// The programmer's engine, the same on every board: it collects the PC's frames from the link, runs each command and
/// answers it. A board's firmware calls <see cref="Poll"/> in its main loop, with its link and its board as structs:
/// <code>
/// var link = new UartLink();
/// var board = new Esp32Board();
/// while (true)
/// {
///     Engine.Poll(ref link, ref board);
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// Steps 1 to 3 answer 'I' (the version), 'L' (LEDs), 'B' (the button), 'S' and 'G' (the IC buffer), 'O' (set VDD
/// and VPP, regulated: <see cref="Supplies"/>), 'U' (measure them), 'Q', and 'P' (probe: the flash ICs, then the OTP
/// kinds, OTP3_1 last), 'R' (read), 'Z' (blank check), 'E' (erase: flash ICs only), 'W' (write) and 'V' (verify) for the
/// flash and OTP ICs of every core, 13, 14 or 15 bits a word (<see cref="Padauk"/>; an OTP3_1 IC, found by 'P', gets
/// <see cref="Protocol.ErrorUnknown"/>, "FPDK_ERROR: unknown", for the rest); 'C' (calibrate: <see cref="Calibration"/>);
/// 'X', 'Q' and 'D' (run mode: <see cref="RunMode"/>), 'D' never answered.
/// </para>
/// <para>
/// The supplies, and the +15 V that powers their stages (<see cref="IBoard.BoostSwitch"/>), are off from
/// <see cref="Start"/> on, and go off again whenever setting them fails. 'O' lights all the
/// LEDs while a supply is on. The Easy PDK keeps the voltages of an 'O' after the PC closes its port; a programmer
/// behind a UART bridge cannot see the port close, so here they go off once no frame has come for
/// <see cref="QuietMilliseconds"/> (a PC tool that watches them keeps asking 'U').
/// </para>
/// <para>
/// A frame is complete when its <c>2 + length</c> bytes have come. The Easy PDK, a USB device, clears a half-received
/// frame when the PC opens or closes its port (DTR); a programmer behind a UART bridge cannot see that, so a frame left
/// unfinished for <see cref="ResyncMilliseconds"/> is dropped instead: a PC never pauses inside a frame (easypdkprog
/// writes each in one go), so a pause means the bytes before it were the end of an old session or noise.
/// </para>
/// <para>
/// A command that fails with an exception (a wrong pin, bus or index in the code: ChipSharp throws .NET's exceptions
/// for them, and a chip with a heap catches them) never leaves the supplies up: <see cref="SafeState"/> switches
/// everything off and releases the target's lines, then the PC gets an error frame. What a catch cannot cover: a stack
/// overflow, a CPU fault, a hang; the board's LEDs stay lit while a supply is on, and the README says to unplug then.
/// </para>
/// <para>
/// The engine keeps its state in static fields (one programmer per firmware): <see cref="Reset"/> starts it afresh.
/// </para>
/// </remarks>
public static class Engine
{
    /// <summary>How long a frame may stay unfinished before its bytes are dropped (see the remarks).</summary>
    public const int ResyncMilliseconds = 25;

    /// <summary>How long the supplies an 'O' set stay on with no frame from the PC (see the remarks).</summary>
    public const int QuietMilliseconds = 5000;

    // the longest frame: command, length, 255 bytes of payload
    private const int FrameCapacity = 2 + 255;

    private static readonly byte[] Frame = new byte[FrameCapacity];
    private static int _received;      // bytes of the frame received so far
    private static int _lastByteAt;    // when the last bytes came (the board's milliseconds)
    private static int _lastFrameAt;   // when the last complete frame came

    // the IC buffer: 0x1000 words, which 'S' and 'G' address by byte (the words little-endian)
    private static readonly byte[] IcBuffer = new byte[Protocol.BufferBytes];

    /// <summary>The IC buffer (what 'S' wrote), for the tests and the IC commands of later steps.</summary>
    public static ReadOnlySpan<byte> Buffer => IcBuffer;

    /// <summary>
    /// The firmware's start: the engine afresh (<see cref="Reset"/>), both supplies off and the LEDs off. A board calls it
    /// once its pins are set up, before the first <see cref="Poll"/>.
    /// </summary>
    public static void Start<TBoard>(ref TBoard board)
        where TBoard : struct, IBoard
    {
        Reset();
        Supplies.Off(ref board);
        board.SetLeds(0);
        _lastFrameAt = board.Milliseconds;
    }

    /// <summary>Drops any half-received frame and fills the IC buffer with 0xFF, as at start-up.</summary>
    public static void Reset()
    {
        _received = 0;
        _lastByteAt = 0;
        _lastFrameAt = 0;
        Supplies.Reset();
        RunMode.Reset();
        new Span<byte>(IcBuffer).Fill(0xFF);
    }

    /// <summary>
    /// Takes the bytes that have arrived on <paramref name="link"/> and runs each frame they complete, answering it on
    /// the link. Returns at once when nothing has arrived.
    /// </summary>
    public static void Poll<TLink, TBoard>(ref TLink link, ref TBoard board)
        where TLink : struct, IHostLink
        where TBoard : struct, IBoard
    {
        Span<byte> chunk = stackalloc byte[64];
        var count = link.Read(chunk);
        var now = board.Milliseconds;
        if (count <= 0)
        {
            if (!RunMode.Running && Supplies.On && now - _lastFrameAt > QuietMilliseconds)
            {
                SuppliesOff(ref board);   // the PC went quiet (see the remarks)
            }

            ServeRunModeSafely(ref link, ref board);
            return;
        }

        if (_received > 0 && now - _lastByteAt > ResyncMilliseconds)
        {
            _received = 0;   // a frame left unfinished: a new session (see the remarks)
        }

        _lastByteAt = now;
        for (var i = 0; i < count; i++)
        {
            Frame[_received] = chunk[i];
            _received++;
            if (_received >= 2 && _received == 2 + Frame[1])
            {
                var length = (int)Frame[1];
                _received = 0;
                _lastFrameAt = now;
                Run(Frame[0], new ReadOnlySpan<byte>(Frame, 2, length), ref link, ref board);
            }
        }

        ServeRunModeSafely(ref link, ref board);
    }

    // run mode: the IC's speed found ("Connected @<baud> baud\n"), then its bytes, in 'D' frames
    private static void ServeRunMode<TLink, TBoard>(ref TLink link, ref TBoard board)
        where TLink : struct, IHostLink
        where TBoard : struct, IBoard
    {
        if (!RunMode.Running)
        {
            return;
        }

        Span<byte> received = stackalloc byte[64];
        var count = RunMode.Poll(ref board, received, out var connected);
        if (connected != 0)
        {
            Span<byte> text = stackalloc byte[40];
            var length = Append(text, 0, "Connected @"u8);
            length = AppendDecimal(text, length, connected);
            length = Append(text, length, " baud\n"u8);
            Send(ref link, Protocol.DebugData, text.Slice(0, length));
        }

        if (count > 0)
        {
            Send(ref link, Protocol.DebugData, received.Slice(0, count));
        }
    }

    // a command, run so that a failure (an exception: a pin, a bus, an index the code got wrong) can never leave the
    // supplies up: everything is switched off and released first, then the PC gets an error frame
    private static void Run<TLink, TBoard>(byte command, ReadOnlySpan<byte> payload, ref TLink link, ref TBoard board)
        where TLink : struct, IHostLink
        where TBoard : struct, IBoard
    {
        try
        {
            Dispatch(command, payload, ref link, ref board);
        }
        catch (Exception)
        {
            SafeState(ref board);
            SendError(ref link);
        }
    }

    /// <summary>
    /// Everything off and released, each step on its own so that one that fails does not keep the next from running:
    /// run mode stopped, the counter closed, VDD and VPP off (then the +15 V, by <see cref="Supplies.Off"/>), the +15 V
    /// off once more on its own (in case switching a supply off failed), the target's lines inputs, the LEDs off.
    /// </summary>
    public static void SafeState<TBoard>(ref TBoard board)
        where TBoard : struct, IBoard
    {
        try
        {
            RunMode.Stop(ref board);
        }
        catch (Exception)
        {
        }

        try
        {
            board.CounterClose();
        }
        catch (Exception)
        {
        }

        try
        {
            Supplies.Off(ref board);
        }
        catch (Exception)
        {
        }

        try
        {
            Supplies.BoostOff(ref board);
        }
        catch (Exception)
        {
        }

        try
        {
            board.TargetLinesIdle();
        }
        catch (Exception)
        {
        }

        try
        {
            board.SetLeds(0);
        }
        catch (Exception)
        {
        }
    }

    // run mode's share of the loop, made safe as a command is
    private static void ServeRunModeSafely<TLink, TBoard>(ref TLink link, ref TBoard board)
        where TLink : struct, IHostLink
        where TBoard : struct, IBoard
    {
        try
        {
            ServeRunMode(ref link, ref board);
        }
        catch (Exception)
        {
            SafeState(ref board);
        }
    }

    private static void Dispatch<TLink, TBoard>(byte command, ReadOnlySpan<byte> payload, ref TLink link, ref TBoard board)
        where TLink : struct, IHostLink
        where TBoard : struct, IBoard
    {
        switch (command)
        {
            case Protocol.GetVersion:
                SendVersion(ref link, board.HardwareMinor);
                break;

            case Protocol.SetLeds:
                if (payload.Length < 1)
                {
                    SendError(ref link);
                    break;
                }

                board.SetLeds(payload[0]);
                Send(ref link, Protocol.Ack, ReadOnlySpan<byte>.Empty);
                break;

            case Protocol.GetButton:
            {
                Span<byte> pressed = stackalloc byte[1];
                pressed[0] = board.ButtonPressed() ? (byte)1 : (byte)0;
                Send(ref link, Protocol.Ack, pressed);
                break;
            }

            case Protocol.SetBuffer:
                SetBuffer(payload, ref link);
                break;

            case Protocol.GetBuffer:
                GetBuffer(payload, ref link);
                break;

            case Protocol.ProbeIc:
            {
                RunMode.Stop(ref board);
                // four u32: the IC's response (0 for none), the VPP and VDD used, and the IC type
                var response = Padauk.Probe(ref board, out var type);
                Span<byte> result = stackalloc byte[16];
                BinaryPrimitives.WriteUInt32LittleEndian(result, response & 0x7FFFFFFF);
                BinaryPrimitives.WriteUInt32LittleEndian(result.Slice(4), Padauk.ProbeVpp);
                BinaryPrimitives.WriteUInt32LittleEndian(result.Slice(8), Padauk.ProbeVdd);
                BinaryPrimitives.WriteUInt32LittleEndian(result.Slice(12), type);
                Send(ref link, Protocol.Ack, result);
                break;
            }

            case Protocol.BlankCheckIc:
            case Protocol.EraseIc:
            case Protocol.ReadIc:
            case Protocol.WriteIc:
            case Protocol.VerifyIc:
                RunMode.Stop(ref board);
                RunIcCommand(command, payload, ref link, ref board);
                break;

            case Protocol.SetVoltages:
                RunMode.Stop(ref board);
                SetVoltages(payload, ref link, ref board);
                break;

            case Protocol.GetVoltages:
            {
                // three u32: the reference, VDD and VPP, in millivolts, measured
                Span<byte> result = stackalloc byte[12];
                BinaryPrimitives.WriteUInt32LittleEndian(result, (uint)board.ReferenceMillivolts);
                BinaryPrimitives.WriteUInt32LittleEndian(result.Slice(4), (uint)Supplies.Measure(ref board, Supply.Vdd));
                BinaryPrimitives.WriteUInt32LittleEndian(result.Slice(8), (uint)Supplies.Measure(ref board, Supply.Vpp));
                Send(ref link, Protocol.Ack, result);
                break;
            }

            case Protocol.CalibrateIc:
            {
                // four u32: the kind (1 IHRC, 2 ILRC, 3 bandgap), VDD in mV, the clock wanted in Hz, the loop's cycles;
                // answers two u32: the trim value and the clock it gave; an error frame when it fails
                if (payload.Length < 16)
                {
                    SendError(ref link);
                    break;
                }

                RunMode.Stop(ref board);
                var done = Calibration.Run(ref board, (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(payload), 255),
                    Millivolts(payload, 4), Millivolts(payload, 8), Millivolts(payload, 12), out var value, out var clock);
                board.SetLeds(0);
                if (!done)
                {
                    SendError(ref link);
                    break;
                }

                Span<byte> result = stackalloc byte[8];
                BinaryPrimitives.WriteUInt32LittleEndian(result, (uint)value);
                BinaryPrimitives.WriteUInt32LittleEndian(result.Slice(4), (uint)clock);
                Send(ref link, Protocol.Ack, result);
                break;
            }

            case Protocol.ExecuteIc:
                // a u32: VDD in mV; the IC runs, its serial port forwarded (RunMode)
                if (payload.Length < 4 || !RunMode.Start(ref board, Millivolts(payload, 0)))
                {
                    board.SetLeds(0);
                    SendError(ref link);
                    break;
                }

                board.SetLeds(0b100);
                Send(ref link, Protocol.Ack, ReadOnlySpan<byte>.Empty);
                break;

            case Protocol.StopIc:
                RunMode.Stop(ref board);
                SuppliesOff(ref board);
                Send(ref link, Protocol.Ack, ReadOnlySpan<byte>.Empty);
                break;

            case Protocol.DebugDataCommand:
                // bytes for the running IC's serial port; the PC expects no answer
                RunMode.Send(ref board, payload);
                break;

            default:
                // every unknown command
                SendError(ref link);
                break;
        }
    }

    // 'O': VDD then VPP, two u32 in millivolts (as the Easy PDK sets them); an error frame and both off when either
    // cannot be set (above the board's limit, or not reached). A third u32, when it is the PMS150G's id (0x639), lets VDD
    // go up to 6.6 V (Padauk.Pms150gVddMillivolts), for the meter check of the voltage its write takes, with the socket
    // empty (tools\meter.ps1 -Pms150g); any other third u32, or none, keeps the board's limit. easypdkprog never sends 'O'
    private static void SetVoltages<TLink, TBoard>(ReadOnlySpan<byte> payload, ref TLink link, ref TBoard board)
        where TLink : struct, IHostLink
        where TBoard : struct, IBoard
    {
        if (payload.Length < 8)
        {
            SendError(ref link);
            return;
        }

        var vdd = BinaryPrimitives.ReadUInt32LittleEndian(payload);
        var vpp = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(4));
        var vddLimit = payload.Length >= 12 && BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(8)) == Padauk.Pms150gId
            ? Padauk.Pms150gVddMillivolts
            : board.LimitMillivolts(Supply.Vdd);
        if (vdd > int.MaxValue || vpp > int.MaxValue
            || !Supplies.Set(ref board, Supply.Vdd, (int)vdd, vddLimit) || !Supplies.Set(ref board, Supply.Vpp, (int)vpp))
        {
            SuppliesOff(ref board);
            SendError(ref link);
            return;
        }

        board.SetLeds(Supplies.On ? 0b111 : 0);
        Send(ref link, Protocol.Ack, ReadOnlySpan<byte>.Empty);
    }

    private static void SuppliesOff<TBoard>(ref TBoard board)
        where TBoard : struct, IBoard
    {
        Supplies.Off(ref board);
        board.SetLeds(0);
    }

    // 'Z', 'E', 'R', 'W', 'V': their payloads as easypdkprog sends them (fpdkusb.c's offsets), a u16 result (the IC's
    // id, or an error code); an error frame for a payload too short or a buffer range outside the buffer
    private static void RunIcCommand<TLink, TBoard>(byte command, ReadOnlySpan<byte> payload, ref TLink link,
        ref TBoard board)
        where TLink : struct, IHostLink
        where TBoard : struct, IBoard
    {
        var needed = command switch
        {
            Protocol.BlankCheckIc => 28,
            Protocol.EraseIc => 20,
            Protocol.ReadIc => 27,
            Protocol.WriteIc => 30,
            _ => 32,   // VerifyIc
        };
        if (payload.Length < needed)
        {
            SendError(ref link);
            return;
        }

        var icId = BinaryPrimitives.ReadUInt16LittleEndian(payload);
        var type = payload[2];
        var voltages = new Padauk.Voltages(Millivolts(payload, 3), Millivolts(payload, 7), Millivolts(payload, 11),
            Millivolts(payload, 15));
        ushort result;
        switch (command)
        {
            case Protocol.BlankCheckIc:
                result = Padauk.BlankCheck(ref board, icId, type, voltages, payload[19], payload[20],
                    BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(21)), payload[23] != 0,
                    BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(24)),
                    BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(26)));
                break;

            case Protocol.EraseIc:
                result = Padauk.Erase(ref board, icId, type, voltages, payload[19]);
                break;

            default:
            {
                // 'R', 'W', 'V': an address, its bits, the words' offset in the buffer (in words), their bits, a count
                int address = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(19));
                int addressBits = payload[21];
                int offset = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(22));
                int dataBits = payload[24];
                int count = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(25));
                if (offset + count > Protocol.BufferBytes / 2)
                {
                    SendError(ref link);
                    return;
                }

                var words = new Span<byte>(IcBuffer, 2 * offset, 2 * count);
                result = command switch
                {
                    Protocol.ReadIc => Padauk.Read(ref board, icId, type, voltages, address, addressBits, words, dataBits,
                        count),
                    Protocol.WriteIc => Padauk.Write(ref board, icId, type, voltages, address, addressBits, words,
                        dataBits, count, payload[27], payload[28], payload[29]),
                    _ => Padauk.Verify(ref board, icId, type, voltages, address, addressBits, words, dataBits, count,
                        payload[27] != 0, BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(28)),
                        BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(30))),
                };
                break;
            }
        }

        board.SetLeds(0);
        Span<byte> answer = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(answer, result);
        Send(ref link, Protocol.Ack, answer);
    }

    // a u32 of millivolts as an int (anything above int.MaxValue: above every board's limit)
    private static int Millivolts(ReadOnlySpan<byte> payload, int at) =>
        (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(at)), int.MaxValue);

    // 'S': a u16 byte offset, then the bytes, all inside the buffer
    private static void SetBuffer<TLink>(ReadOnlySpan<byte> payload, ref TLink link)
        where TLink : struct, IHostLink
    {
        if (payload.Length < 2)
        {
            SendError(ref link);
            return;
        }

        int offset = BinaryPrimitives.ReadUInt16LittleEndian(payload);
        var data = payload.Slice(2);
        if (offset + data.Length > IcBuffer.Length)
        {
            SendError(ref link);
            return;
        }

        data.CopyTo(new Span<byte>(IcBuffer, offset, data.Length));
        Send(ref link, Protocol.Ack, ReadOnlySpan<byte>.Empty);
    }

    // 'G': a u16 byte offset and a u16 count, inside the buffer; answers the bytes
    private static void GetBuffer<TLink>(ReadOnlySpan<byte> payload, ref TLink link)
        where TLink : struct, IHostLink
    {
        if (payload.Length < 4)
        {
            SendError(ref link);
            return;
        }

        int offset = BinaryPrimitives.ReadUInt16LittleEndian(payload);
        int count = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(2));
        if (offset + count > IcBuffer.Length)
        {
            SendError(ref link);
            return;
        }

        Send(ref link, Protocol.Ack, new ReadOnlySpan<byte>(IcBuffer, offset, count));
    }

    // 'I': "FREE-PDK EASY PROG - HW:9.<board> SW:0.<step> PROTO:1.3\n", the text easypdkprog parses (it needs PROTO 1.3)
    private static void SendVersion<TLink>(ref TLink link, int hardwareMinor)
        where TLink : struct, IHostLink
    {
        Span<byte> text = stackalloc byte[64];
        var length = 0;
        length = Append(text, length, "FREE-PDK EASY PROG - HW:"u8);
        length = AppendNumber(text, length, Protocol.HardwareMajor);
        text[length++] = (byte)'.';
        length = AppendNumber(text, length, hardwareMinor);
        length = Append(text, length, " SW:"u8);
        length = AppendNumber(text, length, Protocol.SoftwareMajor);
        text[length++] = (byte)'.';
        length = AppendNumber(text, length, Protocol.SoftwareMinor);
        length = Append(text, length, " PROTO:"u8);
        length = AppendNumber(text, length, Protocol.ProtocolMajor);
        text[length++] = (byte)'.';
        length = AppendNumber(text, length, Protocol.ProtocolMinor);
        text[length++] = (byte)'\n';
        Send(ref link, Protocol.Ack, text.Slice(0, length));
    }

    private static int Append(Span<byte> text, int length, ReadOnlySpan<byte> part)
    {
        part.CopyTo(text.Slice(length));
        return length + part.Length;
    }

    // a number from 0 up in decimal
    private static int AppendDecimal(Span<byte> text, int length, int number)
    {
        Span<byte> digits = stackalloc byte[10];
        var count = 0;
        do
        {
            digits[count++] = (byte)('0' + number % 10);
            number /= 10;
        }
        while (number > 0);

        while (count > 0)
        {
            text[length++] = digits[--count];
        }

        return length;
    }

    // a number from 0 to 999 in decimal
    private static int AppendNumber(Span<byte> text, int length, int number)
    {
        if (number >= 100)
        {
            text[length++] = (byte)('0' + number / 100);
        }

        if (number >= 10)
        {
            text[length++] = (byte)('0' + number / 10 % 10);
        }

        text[length++] = (byte)('0' + number % 10);
        return length;
    }

    private static void SendError<TLink>(ref TLink link)
        where TLink : struct, IHostLink =>
        Send(ref link, Protocol.Error, ReadOnlySpan<byte>.Empty);

    // an answer: its type, its length (two bytes, low first) and its payload
    private static void Send<TLink>(ref TLink link, byte type, ReadOnlySpan<byte> payload)
        where TLink : struct, IHostLink
    {
        Span<byte> header = stackalloc byte[3];
        header[0] = type;
        header[1] = (byte)payload.Length;
        header[2] = (byte)(payload.Length >> 8);
        link.Write(header);
        if (payload.Length > 0)
        {
            link.Write(payload);
        }
    }
}
