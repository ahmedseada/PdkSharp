// Padauk programmer: a firmware for Padauk microcontroller programmers built with ChipSharp.
// Copyright (C) 2026 Ahmed Seada
//
// The calibration follows free-pdk's Easy PDK programmer firmware closely (easy-pdk-programmer-software,
// Firmware/source/Src/fpdk.c's FPDK_Calibrate and its helpers, and the calibration loops easypdkprog puts into the
// program, fpdkiccalib.c; Copyright (C) 2019-2020 freepdk, https://free-pdk.github.io). The Easy PDK counts the
// target's clock with an SPI slave and a timer; this firmware uses the board's pulse counter for both.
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
/// 'C': trims an IC's oscillator (IHRC, ILRC) or its bandgap while the IC runs the calibration loop easypdkprog has
/// written into it (in place of the program's calibration marker).
/// </summary>
/// <remarks>
/// <para>
/// The loop, 7 cycles a pass whichever way its test goes: PA3 high; the trim register = A; if PA4 is high, A + 1; PA3
/// low; again. A starts at 0. So PA3 runs at the system clock / 7, and each pass in which PA4 is high moves the trim one
/// step. The programmer powers the IC at the voltage asked for (VPP off: the IC runs its program), then, for each trim
/// value in turn, puts PA4 high for exactly as many passes as the step (<see cref="IBoard.CounterGate"/>: from a falling
/// edge of PA3 to the step's falling edges after it) and measures PA3's frequency over an exact time
/// (<see cref="IBoard.CounterMeasure"/>); times the multiplier (the loop's 7 cycles) that is the system clock. It keeps
/// the trim value whose clock is nearest the one asked for, and answers it with that clock.
/// </para>
/// <para>
/// IHRC: values 1 to 0x9F, one step each (the Easy PDK's range: "0x9F seems maximum"; the first value is the one after
/// one step from 0). ILRC: 0 to 0xF0 in steps of 0x10 (only the upper 4 bits count; each measurement follows one more
/// step, as on the Easy PDK). Bandgap: the loop puts the comparator's result on PA0; values 0 to 0xF0 in steps of 0x10,
/// the first at which PA0 reads low, 500 us after each step.
/// </para>
/// <para>
/// The Easy PDK measures with a 48 MHz timer over a few thousand of PA3's periods; a pulse counter counts edges in an exact
/// time, so each measurement here lasts long enough for about 4000 of them (<see cref="WindowPeriods"/>; 10 ms at the
/// least, 250 ms at the most): about 0.03 % for an IHRC, all of it inside easypdkprog's 10 s for the command. A sweep
/// whose frequencies do not move (less than <see cref="FlatPercent"/> % between the lowest and the highest) means the IC
/// never saw PA4 high: that fails instead of answering an untrimmed value.
/// </para>
/// </remarks>
public static class Calibration
{
    public const int Ihrc = 1;
    public const int Ilrc = 2;
    public const int Bandgap = 3;

    /// <summary>After VDD comes up, before the first step: the IC starts its program (the loop).</summary>
    public const int StartupMicroseconds = 1000;

    /// <summary>After VDD goes off at the end, before anything else.</summary>
    public const int EndMicroseconds = 50000;

    /// <summary>How long a step may wait for PA3's edges (the Easy PDK waits 1 s).</summary>
    public const int StepTimeoutMicroseconds = 1000000;

    /// <summary>A measurement counts about this many of PA3's periods.</summary>
    public const int WindowPeriods = 4000;

    public const int MinimumWindowMicroseconds = 10000;
    public const int MaximumWindowMicroseconds = 250000;

    /// <summary>A sweep whose frequencies stay within this part of the target did not move the trim.</summary>
    public const int FlatPercent = 1;

    /// <summary>A bandgap step's wait before PA0 is read.</summary>
    public const int BandgapSettleMicroseconds = 500;

    /// <summary>
    /// Runs a calibration: the IC powered at <paramref name="vddMillivolts"/>, the trim found as the remarks say.
    /// True with the value and the frequency it gave (the clock, in Hz; 0 for the bandgap); false when the IC's loop did
    /// not answer, the trims did not move it, the kind is unknown or the supply failed. Everything off afterwards.
    /// </summary>
    public static bool Run<TBoard>(ref TBoard board, int kind, int vddMillivolts, int frequency, int multiplier,
        out int value, out int measured)
        where TBoard : struct, IBoard
    {
        value = 0;
        measured = 0;
        // the bandgap's marker has no clock (easypdkprog sends 0)
        if (kind is not (Ihrc or Ilrc or Bandgap) || (kind != Bandgap && (frequency <= 0 || multiplier <= 0)))
        {
            return false;
        }

        board.TargetLinesIdle();
        var ok = false;
        if (Supplies.Set(ref board, Supply.Vdd, vddMillivolts))
        {
            board.DelayMicroseconds(StartupMicroseconds);
            board.CounterOpen();
            ok = kind == Bandgap
                ? FindBandgap(ref board, 0, 0xF0, 0x10, out value)
                : SingleFrequency(ref board, frequency, multiplier, 0, kind == Ihrc ? 0x9F : 0xF0, kind == Ihrc ? 1 : 0x10,
                    kind == Ihrc, out value, out measured);
            board.CounterClose();
        }

        Supplies.Off(ref board);
        board.TargetLinesIdle();
        board.DelayMicroseconds(EndMicroseconds);
        return ok;
    }

    /// <summary>The measurement's length for a system clock and the loop's multiplier: about <see cref="WindowPeriods"/> of PA3's periods.</summary>
    public static int WindowMicroseconds(int frequency, int multiplier)
    {
        var periodsPerSecond = (long)frequency / multiplier;
        var window = periodsPerSecond <= 0 ? MaximumWindowMicroseconds : WindowPeriods * 1000000L / periodsPerSecond;
        return (int)Math.Clamp(window, MinimumWindowMicroseconds, MaximumWindowMicroseconds);
    }

    // the sweep of an oscillator's trim: the value whose clock is nearest the target (fpdk.c's
    // _FPDK_CalibrateSingleFrequency)
    private static bool SingleFrequency<TBoard>(ref TBoard board, int target, int multiplier, int first, int last,
        int step, bool skipFirst, out int best, out int bestFrequency)
        where TBoard : struct, IBoard
    {
        best = 0;
        bestFrequency = 0;
        var bestDistance = long.MaxValue;
        var lowest = long.MaxValue;
        var highest = 0L;
        var measurements = 0;
        var window = WindowMicroseconds(target, multiplier);
        if (first > 0 && !board.CounterGate(first, StepTimeoutMicroseconds))
        {
            return false;
        }

        for (var t = first + (skipFirst ? 1 : 0); t <= last; t += step)
        {
            // one step, then the clock measured
            if (!board.CounterGate(1, StepTimeoutMicroseconds))
            {
                break;
            }

            var edges = board.CounterMeasure(window);
            var clock = (long)edges * multiplier * 1000000L / window;
            if (clock == 0)
            {
                break;
            }

            measurements++;
            lowest = Math.Min(lowest, clock);
            highest = Math.Max(highest, clock);
            var distance = Math.Abs(clock - target);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = t;
                bestFrequency = (int)Math.Min(clock, int.MaxValue);
            }

            if (step > 1 && !board.CounterGate(step - 1, StepTimeoutMicroseconds))
            {
                break;
            }
        }

        // nothing measured, or a trim that never moved the clock (the IC did not see PA4 high)
        return measurements > 0 && (measurements < 4 || (highest - lowest) * 100 >= (long)target * FlatPercent);
    }

    // the bandgap: the first value at which the comparator, on PA0, reads low (fpdk.c's _FPDK_CalibrateBG)
    private static bool FindBandgap<TBoard>(ref TBoard board, int first, int last, int step, out int value)
        where TBoard : struct, IBoard
    {
        value = 0;
        if (!board.CounterGate(1 + first, StepTimeoutMicroseconds))
        {
            return false;
        }

        for (var t = first; t <= last; t += step)
        {
            board.DelayMicroseconds(BandgapSettleMicroseconds);
            if (!board.Pa0Read())
            {
                value = t;
                return true;
            }

            if (!board.CounterGate(step, StepTimeoutMicroseconds))
            {
                return false;
            }
        }

        return false;
    }
}
