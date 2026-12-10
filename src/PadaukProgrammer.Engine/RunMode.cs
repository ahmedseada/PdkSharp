// Padauk programmer: a firmware for Padauk microcontroller programmers built with ChipSharp.
// Copyright (C) 2026 Ahmed Seada
//
// Run mode follows free-pdk's Easy PDK programmer firmware (easy-pdk-programmer-software, Firmware/source/Src/fpdkusb.c
// and fpdkuart.c, Copyright (C) 2019-2020 freepdk, https://free-pdk.github.io): the IC powered, its serial port found
// by its first character and forwarded both ways. The Easy PDK's UART detects the speed in hardware; here the board
// measures the first character's low pulses.
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later
// version. This program is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the
// implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the GNU General Public License for more
// details. You should have received a copy of the GNU General Public License along with this program. If not, see
// <https://www.gnu.org/licenses/>.

using System;

namespace PadaukProgrammer;

/// <summary>
/// 'X', 'Q', 'D': the IC runs its program at a VDD, and its serial port (its PA7 sends, its PA0 receives) reaches the PC
/// in 'D' frames, as easypdkprog's <c>start</c> shows it.
/// </summary>
/// <remarks>
/// <para>
/// The IC's program is expected to send 'U' (0x55) first, as for the Easy PDK: its bits alternate, so each of its low
/// pulses is one bit long. The board measures low pulses on PA7 (<see cref="IBoard.TargetLowPulse"/>); two in a row
/// within a quarter of each other give the bit time, the speed is that or the standard speed within 6 % of it, the
/// rest of the 'U' is let pass, and the board's UART opens at that speed. The PC then gets "Connected @&lt;baud&gt;
/// baud\n" in a 'D' frame, and every byte from the IC in 'D' frames after it; 'D' frames from the PC go to the IC.
/// </para>
/// <para>
/// 'Q', a new 'X', and any IC command stop it: the UART's pins released, VDD off. The supplies' quiet switch-off does not
/// apply while the IC runs (easypdkprog sends nothing while it shows the IC's output).
/// </para>
/// </remarks>
public static class RunMode
{
    /// <summary>How long one look for a low pulse may wait, so the PC's frames are not kept waiting.</summary>
    public const int PulseWaitMicroseconds = 3000;

    /// <summary>The speeds a measured one snaps to when within 6 %.</summary>
    private static ReadOnlySpan<int> StandardBauds => [1200, 2400, 4800, 9600, 14400, 19200, 28800, 38400, 57600, 76800, 115200, 230400, 460800];

    private static bool _running;
    private static int _baud;          // 0 while the IC's first character is awaited
    private static int _firstPulse;    // the first low pulse of a pair, in microseconds

    /// <summary>True from 'X' to 'Q'.</summary>
    public static bool Running => _running;

    /// <summary>The IC's serial speed once found; 0 before.</summary>
    public static int Baud => _baud;

    /// <summary>'X': VDD on at <paramref name="vddMillivolts"/> (VPP off), PA7 watched for the IC's first character. False when VDD fails (everything off).</summary>
    public static bool Start<TBoard>(ref TBoard board, int vddMillivolts)
        where TBoard : struct, IBoard
    {
        Stop(ref board);
        board.TargetLinesIdle();
        if (!Supplies.Set(ref board, Supply.Vdd, vddMillivolts))
        {
            Supplies.Off(ref board);
            return false;
        }

        _running = true;
        _baud = 0;
        _firstPulse = 0;
        return true;
    }

    /// <summary>'Q' (and before anything else the IC is used for): the UART's pins released, VDD and VPP off.</summary>
    public static void Stop<TBoard>(ref TBoard board)
        where TBoard : struct, IBoard
    {
        if (!_running)
        {
            return;
        }

        _running = false;
        _baud = 0;
        board.TargetLinesIdle();   // releases the UART's pins too
        Supplies.Off(ref board);
    }

    /// <summary>
    /// Run mode's share of the main loop: while the speed is unknown, one look for the IC's 'U'; once known, the bytes the
    /// IC sent, into <paramref name="received"/>. Returns how many bytes to forward; sets <paramref name="connected"/>
    /// to the speed the moment it is found (0 otherwise).
    /// </summary>
    public static int Poll<TBoard>(ref TBoard board, Span<byte> received, out int connected)
        where TBoard : struct, IBoard
    {
        connected = 0;
        if (!_running)
        {
            return 0;
        }

        if (_baud != 0)
        {
            return board.TargetUartRead(received);
        }

        var pulse = board.TargetLowPulse(PulseWaitMicroseconds);
        if (pulse <= 0)
        {
            return 0;
        }

        if (_firstPulse == 0 || Math.Abs(pulse - _firstPulse) * 4 > _firstPulse)
        {
            _firstPulse = pulse;   // the first of a pair, or a pair that disagrees: start again from this one
            return 0;
        }

        var bitMicroseconds = (pulse + _firstPulse) / 2.0;
        _baud = Snap((int)Math.Round(1000000 / bitMicroseconds));
        board.DelayMicroseconds((int)Math.Ceiling(10 * 1000000.0 / _baud));   // the rest of the 'U' passes
        board.TargetUartOpen(_baud);
        connected = _baud;
        return 0;
    }

    /// <summary>'D' from the PC: to the IC once its speed is known (dropped before, as nothing could take it).</summary>
    public static void Send<TBoard>(ref TBoard board, ReadOnlySpan<byte> bytes)
        where TBoard : struct, IBoard
    {
        if (_running && _baud != 0 && bytes.Length > 0)
        {
            board.TargetUartWrite(bytes);
        }
    }

    /// <summary>The standard speed within 6 % of <paramref name="baud"/>, or the speed as measured.</summary>
    public static int Snap(int baud)
    {
        foreach (var standard in StandardBauds)
        {
            if (Math.Abs(baud - standard) * 100 <= standard * 6)
            {
                return standard;
            }
        }

        return baud;
    }

    internal static void Reset()
    {
        _running = false;
        _baud = 0;
        _firstPulse = 0;
    }
}
