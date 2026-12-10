// Padauk programmer: a firmware for Padauk microcontroller programmers built with ChipSharp.
// Copyright (C) 2026 Ahmed Seada
//
// The programming sequences follow free-pdk's Easy PDK programmer firmware closely (easy-pdk-programmer-software,
// Firmware/source/Src/fpdk.c, Copyright (C) 2019-2020 freepdk, https://free-pdk.github.io): its entry and leave
// sequences, its command preambles, its read, write and erase bit sequences and its timings, which rest on the "Clean
// room analysis of the PMS150C/PFS154 programming sequence" (cpldcpu, free-pdk/fppa-pdk-documentation).
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later
// version. This program is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the
// implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the GNU General Public License for more
// details. You should have received a copy of the GNU General Public License along with this program. If not, see
// <https://www.gnu.org/licenses/>.

using System;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;

// tools/bench times the bit sequences on a chip
[assembly: InternalsVisibleTo("PadaukProgrammer.Bench")]

namespace PadaukProgrammer;

/// <summary>
/// Talking to a Padauk IC in programming mode over its clock (ICPCK, PA3) and data (ICPDA, PA6) lines, as the Easy PDK
/// does: enter (VPP, then VDD), send a command key, read the IC's id, then read, write or erase, and leave (VDD and VPP
/// off). Step 3 has the flash ICs (FLASH_1: PFS154, PFS173; FLASH_2: PFS172); the OTP ICs answer
/// <see cref="Protocol.ErrorUnknown"/> until a later step.
/// </summary>
/// <remarks>
/// <para>
/// Bits go MSB first. The programmer sets its data while the clock is low; the IC takes it on the rising edge; the IC's
/// own bits are read while the clock is high. A clock pulse is high for <see cref="ClockHighMicroseconds"/>, low as
/// long as the code between two takes. Every bit sequence runs with the interrupts off (the board's
/// <see cref="IBoard.InterruptsOff"/>): the protocol is synchronous, so an interrupt would only stretch a clock, but the
/// write and erase pulses are timed, and a chip's microsecond delay is most exact with nothing to interrupt it.
/// </para>
/// <para>
/// The supplies are set with <see cref="Supplies.Set"/>, regulated, and then held for the settle times the Easy PDK
/// waits (<see cref="VppEntrySettle"/> and the others); the voltages come in each command, as pairs: the "cmd" pair to
/// enter and send the key, the operation's pair (read, write, erase) after it.
/// </para>
/// </remarks>
public static class Padauk
{
    // ---- IC types (the host sends them; easypdkprog's fpdkicdata.c) ----

    public const byte Otp1_2 = 0x12;
    public const byte Otp2_1 = 0x21;
    public const byte Otp2_2 = 0x22;
    public const byte Otp3_1 = 0x31;
    public const byte Flash = 0xF0;    // a flash IC found by 'P', its kind not known yet
    public const byte Flash1 = 0xF1;   // PFS154, PFS173
    public const byte Flash2 = 0xF2;   // PFS172

    /// <summary>True for the flash types (0xF0-0xFF).</summary>
    public static bool IsFlash(byte type) => (type & 0xF0) == 0xF0;

    // ---- commands (the low nibble of the key) ----

    private const int CommandRead = 0x6;
    private const int CommandReadFlash2 = 0xC;
    private const int CommandWrite = 0x7;
    private const int CommandErase = 0x3;
    private const int CommandEraseFlash2 = 0x5;

    // ---- timings (fpdk.c), in microseconds ----

    public const int ClockHighMicroseconds = 1;
    public const int VppEntrySettle = 100;          // after VPP, before VDD
    public const int VddEntrySettle = 500;          // after VDD, before the key
    public const int ReadVoltageSettle = 1000;      // after each read voltage, when they differ from the entry's
    public const int WriteVoltageSettle = 10000;    // after each write or erase voltage
    public const int LeaveDelay = 10000;            // after VDD and VPP off: the IC must be gone before the next entry
    public const int LeaveExtraAfterWrite = 100000; // after a write or an erase, on top
    public const int FirstReadBitDelay = 5;         // a flash read's first data bit comes on this clock's rising edge
    public const int WritePulseFlash1 = 15;         // FLASH_1: 8 x (15 us high, 15 us low) per block
    public const int WritePulseFlash2 = 40;         // FLASH_2: 8 x (40 us, 40 us)
    public const int ErasePulseFlash1 = 5000;       // a long clock per erase clock
    public const int ErasePulseFlash2 = 40000;
    public const int BetweenBlocks = 100;           // after each write block: the supplies recover

    /// <summary>The probe's voltages: low, so that any IC answers safely.</summary>
    public const int ProbeVpp = 4500;
    public const int ProbeVdd = 2000;

    /// <summary>A command's voltages: the pair to enter and send the key, and the pair for the operation.</summary>
    public readonly record struct Voltages(int VddCommand, int VppCommand, int VddOperation, int VppOperation);

    // ---- the commands ----

    /// <summary>
    /// 'P': looks for a flash IC at the probe's low voltages. The response is the 16 bits the IC answers its read key with
    /// (its id in the low 12; 0 for nothing); <paramref name="type"/> is <see cref="Flash"/> when one answered.
    /// </summary>
    public static uint Probe<TBoard>(ref TBoard board, out byte type)
        where TBoard : struct, IBoard
    {
        type = 0;
        var id = GetId(ref board, Flash, ProbeVpp, ProbeVdd);
        if (id != 0 && id < Protocol.ErrorOperationVoltages)
        {
            type = Flash;
        }

        // the OTP ICs (an aborted write on PA4) come with their step
        return id;
    }

    /// <summary>'R': reads <paramref name="count"/> words from <paramref name="address"/> into <paramref name="words"/>.</summary>
    public static ushort Read<TBoard>(ref TBoard board, ushort icId, byte type, Voltages voltages, int address,
        int addressBits, Span<byte> words, int dataBits, int count)
        where TBoard : struct, IBoard
    {
        if (!IsFlash(type))
        {
            return Protocol.ErrorUnknown;
        }

        var result = EnterForRead(ref board, icId, type, voltages);
        if (result == icId)
        {
            for (var p = 0; p < count; p++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(words.Slice(2 * p),
                    (ushort)ReadWord(ref board, address + p, addressBits, dataBits));
            }
        }

        Leave(ref board, 0);
        return result;
    }

    /// <summary>
    /// 'V': reads <paramref name="count"/> words from <paramref name="address"/> and compares them with
    /// <paramref name="words"/>, skipping word 0 when asked and the excluded range; a word the buffer holds as blank (all
    /// ones) is not compared (the host's way of saying "not written"). The IC's id, or <see cref="Protocol.ErrorVerify"/>.
    /// </summary>
    public static ushort Verify<TBoard>(ref TBoard board, ushort icId, byte type, Voltages voltages, int address,
        int addressBits, ReadOnlySpan<byte> words, int dataBits, int count, bool skipFirst, int excludeStart,
        int excludeEnd)
        where TBoard : struct, IBoard
    {
        if (!IsFlash(type))
        {
            return Protocol.ErrorUnknown;
        }

        var result = EnterForRead(ref board, icId, type, voltages);
        if (result == icId)
        {
            var blank = (1 << dataBits) - 1;
            for (var p = 0; p < count; p++)
            {
                if (skipFirst && address + p == 0)
                {
                    continue;
                }

                if (p < excludeStart || p > excludeEnd)
                {
                    var wanted = BinaryPrimitives.ReadUInt16LittleEndian(words.Slice(2 * p)) & blank;
                    var read = ReadWord(ref board, address + p, addressBits, dataBits) & blank;
                    if (wanted != read && wanted != blank)
                    {
                        result = Protocol.ErrorVerify;
                        break;
                    }
                }
            }
        }

        Leave(ref board, 0);
        return result;
    }

    /// <summary>'Z': every word from 0 blank (all ones), but word 0 when asked and the excluded range; or <see cref="Protocol.ErrorNotBlank"/>.</summary>
    public static ushort BlankCheck<TBoard>(ref TBoard board, ushort icId, byte type, Voltages voltages, int addressBits,
        int dataBits, int count, bool skipFirst, int excludeStart, int excludeEnd)
        where TBoard : struct, IBoard
    {
        if (!IsFlash(type))
        {
            return Protocol.ErrorUnknown;
        }

        var result = EnterForRead(ref board, icId, type, voltages);
        if (result == icId)
        {
            var blank = (1 << dataBits) - 1;
            for (var p = 0; p < count; p++)
            {
                if (skipFirst && p == 0)
                {
                    continue;
                }

                if ((p < excludeStart || p > excludeEnd) && ReadWord(ref board, p, addressBits, dataBits) != blank)
                {
                    result = Protocol.ErrorNotBlank;
                    break;
                }
            }
        }

        Leave(ref board, 0);
        return result;
    }

    /// <summary>'E': erases a flash IC: the erase key, the erase voltages, <paramref name="eraseClocks"/> long clocks.</summary>
    public static ushort Erase<TBoard>(ref TBoard board, ushort icId, byte type, Voltages voltages, int eraseClocks)
        where TBoard : struct, IBoard
    {
        if (!IsFlash(type))
        {
            return Protocol.ErrorUnknown;
        }

        if (!Enter(ref board, type, voltages.VppCommand, voltages.VddCommand))
        {
            return Protocol.ErrorVoltages;
        }

        var response = SendCommand(ref board, type, type == Flash2 ? CommandEraseFlash2 : CommandErase);
        if (icId != (response & 0xFFF))
        {
            Leave(ref board, 0);
            return Protocol.ErrorWrongIc;
        }

        if (!SetOperationVoltages(ref board, voltages, WriteVoltageSettle))
        {
            Leave(ref board, 0);
            return Protocol.ErrorOperationVoltages;
        }

        var pulse = type == Flash2 ? ErasePulseFlash2 : ErasePulseFlash1;
        for (var e = 0; e < eraseClocks; e++)
        {
            // the long clock with the interrupts on (the delay sleeps), the short one after it with them off
            board.ClockWrite(true);
            board.DelayMicroseconds(pulse);
            var state = board.InterruptsOff();
            board.ClockWrite(false);
            board.DelayMicroseconds(1);
            board.ClockWrite(true);
            board.DelayMicroseconds(1);
            board.ClockWrite(false);
            board.DelayMicroseconds(4);
            board.InterruptsRestore(state);
        }

        var last = board.InterruptsOff();
        Clock(ref board);
        board.InterruptsRestore(last);
        Leave(ref board, LeaveExtraAfterWrite);
        return icId;
    }

    /// <summary>
    /// 'W': writes <paramref name="count"/> words from <paramref name="words"/> at <paramref name="address"/>, in blocks
    /// of <paramref name="blockSize"/> words aligned to the block size; a block whose words are all blank (all ones) is
    /// not written. Writing only clears bits: a flash IC is erased first.
    /// </summary>
    public static ushort Write<TBoard>(ref TBoard board, ushort icId, byte type, Voltages voltages, int address,
        int addressBits, ReadOnlySpan<byte> words, int dataBits, int count, int blockSize, int clockGroups,
        int clocksPerGroup)
        where TBoard : struct, IBoard
    {
        if (blockSize == 0 || blockSize > 8)
        {
            return Protocol.ErrorUnknown;
        }

        if (!IsFlash(type))
        {
            return Protocol.ErrorUnknown;
        }

        if (!Enter(ref board, type, voltages.VppCommand, voltages.VddCommand))
        {
            return Protocol.ErrorVoltages;
        }

        var response = SendCommand(ref board, type, CommandWrite);
        if (icId != (response & 0xFFF))
        {
            Leave(ref board, 0);
            return Protocol.ErrorWrongIc;
        }

        if (!SetOperationVoltages(ref board, voltages, WriteVoltageSettle))
        {
            Leave(ref board, 0);
            return Protocol.ErrorOperationVoltages;
        }

        var blank = (1 << dataBits) - 1;
        Span<ushort> block = stackalloc ushort[8];
        for (var p = 0; p < count; p += blockSize)
        {
            // the block's words, the rest blank, placed as the start address sits in its block (as the Easy PDK does)
            block.Fill(0xFFFF);
            var take = Math.Min(blockSize, count - p);
            var at = address % blockSize;
            for (var w = 0; w < take && at + w < blockSize; w++)
            {
                block[at + w] = BinaryPrimitives.ReadUInt16LittleEndian(words.Slice(2 * (p + w)));
            }

            var empty = true;
            for (var w = 0; w < blockSize; w++)
            {
                if ((block[w] & blank) != blank)
                {
                    empty = false;
                    break;
                }
            }

            if (!empty)
            {
                WriteBlock(ref board, type, (address + p) / blockSize * blockSize, addressBits, block.Slice(0, blockSize),
                    dataBits, clockGroups, clocksPerGroup);
            }

            board.DelayMicroseconds(BetweenBlocks);
        }

        Leave(ref board, LeaveExtraAfterWrite);
        return icId;
    }

    // ---- entering, leaving, the key ----

    // the IC's response to a read key at the given voltages (0 for none), the IC left afterwards
    private static uint GetId<TBoard>(ref TBoard board, byte type, int vpp, int vdd)
        where TBoard : struct, IBoard
    {
        if (!Enter(ref board, type, vpp, vdd))
        {
            return Protocol.ErrorVoltages;
        }

        var id = SendCommand(ref board, type, CommandRead);
        Leave(ref board, 0);
        return id;
    }

    // enters with the cmd pair, sends the read key, checks the id, sets the read pair: the IC's id, or an error code
    private static ushort EnterForRead<TBoard>(ref TBoard board, ushort icId, byte type, Voltages voltages)
        where TBoard : struct, IBoard
    {
        if (!Enter(ref board, type, voltages.VppCommand, voltages.VddCommand))
        {
            return Protocol.ErrorVoltages;
        }

        var response = SendCommand(ref board, type, type == Flash2 ? CommandReadFlash2 : CommandRead);
        if (icId != (response & 0xFFF))
        {
            return Protocol.ErrorWrongIc;
        }

        if ((voltages.VppCommand != voltages.VppOperation || voltages.VddCommand != voltages.VddOperation)
            && !SetOperationVoltages(ref board, voltages, ReadVoltageSettle))
        {
            return Protocol.ErrorOperationVoltages;
        }

        return icId;
    }

    // VDD then VPP to the operation's pair, each held for the settle time
    private static bool SetOperationVoltages<TBoard>(ref TBoard board, Voltages voltages, int settle)
        where TBoard : struct, IBoard
    {
        if (!Supplies.Set(ref board, Supply.Vdd, voltages.VddOperation))
        {
            return false;
        }

        board.DelayMicroseconds(settle);
        if (!Supplies.Set(ref board, Supply.Vpp, voltages.VppOperation))
        {
            return false;
        }

        board.DelayMicroseconds(settle);
        return true;
    }

    // programming mode: the clock an output (low), VPP, then VDD (the IC resets into programming mode as VDD comes up
    // with VPP well above it), then the data line an output for a flash IC; false (everything off) when a supply fails
    private static bool Enter<TBoard>(ref TBoard board, byte type, int vpp, int vdd)
        where TBoard : struct, IBoard
    {
        board.ClockOutput();
        if (!Supplies.Set(ref board, Supply.Vpp, vpp))
        {
            Leave(ref board, 0);
            return false;
        }

        board.DelayMicroseconds(VppEntrySettle);
        if (!Supplies.Set(ref board, Supply.Vdd, vdd))
        {
            Leave(ref board, 0);
            return false;
        }

        board.DelayMicroseconds(VddEntrySettle);
        if (IsFlash(type))
        {
            board.DataOutput();
        }

        return true;
    }

    // out of programming mode: the lines released, VDD and VPP off, then a wait before anything else, then the clock
    // released (pulled down)
    private static void Leave<TBoard>(ref TBoard board, int extraWait)
        where TBoard : struct, IBoard
    {
        board.DataInput();
        Supplies.Off(ref board);
        board.DelayMicroseconds(LeaveDelay);
        board.DelayMicroseconds(extraWait + 1);
        board.TargetLinesIdle();
    }

    // the key (0xA5A5A5A0 | command) on the data line, then the IC's 16-bit response (FLASH_2: 17 bits) read with the
    // data line an input, then one more clock with the data line an output again
    internal static uint SendCommand<TBoard>(ref TBoard board, byte type, int command)
        where TBoard : struct, IBoard
    {
        var state = board.InterruptsOff();
        SendBits(ref board, 0xA5A5A5A0u | (uint)command, 32);
        board.DataInput();
        var response = ReceiveBits(ref board, type == Flash2 ? 17 : 16);
        board.DataOutput();
        Clock(ref board);
        board.InterruptsRestore(state);
        return response;
    }

    // ---- words ----

    // a flash read: the address out, the data line turned round, the first bit on a held clock, the rest, one more clock
    internal static uint ReadWord<TBoard>(ref TBoard board, int address, int addressBits, int dataBits)
        where TBoard : struct, IBoard
    {
        var state = board.InterruptsOff();
        SendBits(ref board, (uint)address, addressBits);
        board.DataInput();
        board.ClockWrite(true);
        board.DelayMicroseconds(FirstReadBitDelay);
        var data = ReceiveBits(ref board, dataBits);
        board.DataOutput();
        Clock(ref board);
        board.InterruptsRestore(state);
        return data;
    }

    // one block: FLASH_1 the words then the address, FLASH_2 the address then the words; then the data line an input
    // and the timed write clocks
    internal static void WriteBlock<TBoard>(ref TBoard board, byte type, int address, int addressBits,
        ReadOnlySpan<ushort> block, int dataBits, int clockGroups, int clocksPerGroup)
        where TBoard : struct, IBoard
    {
        var state = board.InterruptsOff();
        if (type == Flash2)
        {
            SendBits(ref board, (uint)address, addressBits);
            for (var w = 0; w < block.Length; w++)
            {
                SendBits(ref board, block[w], dataBits);
            }

            board.DataInput();
            for (var g = 0; g < clockGroups; g++)
            {
                Clock(ref board);
                board.DelayMicroseconds(2);
                for (var c = 0; c < clocksPerGroup; c++)
                {
                    TimedClock(ref board, WritePulseFlash2);
                }

                for (var e = 0; e < 4; e++)
                {
                    TimedClock(ref board, 2);
                }
            }
        }
        else
        {
            for (var w = 0; w < block.Length; w++)
            {
                SendBits(ref board, block[w], dataBits);
            }

            SendBits(ref board, (uint)address, addressBits);
            board.DataInput();
            board.DelayMicroseconds(4);
            for (var g = 0; g < clockGroups; g++)
            {
                for (var c = 0; c < clocksPerGroup; c++)
                {
                    TimedClock(ref board, WritePulseFlash1);
                }

                Clock(ref board);
                board.DelayMicroseconds(4);
            }
        }

        board.DataOutput();
        board.DelayMicroseconds(25);
        board.InterruptsRestore(state);
    }

    // ---- bits ----

    private static void Clock<TBoard>(ref TBoard board)
        where TBoard : struct, IBoard
    {
        board.ClockWrite(true);
        board.DelayMicroseconds(ClockHighMicroseconds);
        board.ClockWrite(false);
    }

    private static void TimedClock<TBoard>(ref TBoard board, int microseconds)
        where TBoard : struct, IBoard
    {
        board.ClockWrite(true);
        board.DelayMicroseconds(microseconds);
        board.ClockWrite(false);
        board.DelayMicroseconds(microseconds);
    }

    // the low `count` bits of `value`, MSB first, each set while the clock is low and taken on its rising edge
    private static void SendBits<TBoard>(ref TBoard board, uint value, int count)
        where TBoard : struct, IBoard
    {
        for (var bit = count - 1; bit >= 0; bit--)
        {
            board.DataWrite(((value >> bit) & 1) != 0);
            Clock(ref board);
        }
    }

    // `count` bits from the IC, MSB first, each read while the clock is high
    private static uint ReceiveBits<TBoard>(ref TBoard board, int count)
        where TBoard : struct, IBoard
    {
        var value = 0u;
        for (var i = 0; i < count; i++)
        {
            board.ClockWrite(true);
            board.DelayMicroseconds(ClockHighMicroseconds);
            value = (value << 1) | (board.DataRead() ? 1u : 0u);
            board.ClockWrite(false);
        }

        return value;
    }
}
