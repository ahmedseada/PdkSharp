// PdkSharp: a Padauk programmer whose firmware is C#, built with ChipSharp.
// Copyright (C) 2026 Ahmed Seada
//
// The supplies follow free-pdk's Easy PDK programmer (its fpdk.c sets VDD and VPP from a DAC through op-amp stages);
// the regulation against a measurement is this firmware's own.
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later
// version. This program is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the
// implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the GNU General Public License for more
// details. You should have received a copy of the GNU General Public License along with this program. If not, see
// <https://www.gnu.org/licenses/>.

using System;

namespace PdkSharp;

/// <summary>
/// The target's two supplies, VDD and VPP, set to a voltage and held there by measuring them: the board drives a control
/// output (a DAC step) into an op-amp stage and measures the stage's output; this class decides the steps.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Set"/> approaches the voltage asked for from below and stops at the highest step whose measured output is
/// not above it (within one step of it), so the supply is never left above the request as the board measures it:
/// </para>
/// <list type="number">
/// <item>It starts at the board's model's step for <see cref="StartPercent"/> % of the voltage, waits the board's settle
/// time and measures, and again half a settle time later until two measurements agree (a stage slower than the board
/// says is waited for: read too early, it would look low and push the next step past the request).</item>
/// <item>Then it moves up by <see cref="ApproachPercent"/> % of the distance left (at least one step), with the volts per
/// step it has seen so far, until less than one step is left; a measurement above the request moves it down again.</item>
/// <item>It never goes past the model's step for <see cref="CapPercent"/> % of the request: a supply that does not get
/// there (no +15 V, a broken stage) or a measurement that reads low (a broken divider) cannot push the output far above
/// the request. A measurement under <see cref="ImplausiblePercent"/> % of what the model expects is taken as such a fault
/// at once.</item>
/// </list>
/// <para>
/// A request above the board's limit, or one that cannot be met so, fails: the caller then switches both supplies off
/// (<see cref="Off"/>), as everything that fails does. A request above the limit is refused before anything moves, so
/// the +15 V is not switched on for it either; there is no clamping to the limit. The limit is the board's
/// (<see cref="IBoard.LimitMillivolts"/>: VDD 6.0 V, VPP 11.0 V on every board), with one exception, which the caller
/// gives explicitly: a PMS150G's write may have VDD up to 6.6 V (<see cref="Padauk.Pms150gVddMillivolts"/>), once the
/// chip in the socket has answered with the PMS150G's id.
/// </para>
/// <para>
/// The +15 V that powers the stages (<see cref="IBoard.BoostSwitch"/>) is on only while a supply is: switched on before
/// the first control step above 0, and off once both controls are back at 0 (<see cref="Off"/> always switches it off,
/// after both controls).
/// </para>
/// </remarks>
public static class Supplies
{
    /// <summary>The first step: the model's for this part of the voltage asked for, safely below it.</summary>
    public const int StartPercent = 90;

    /// <summary>Each move up covers this part of the distance left (the rest is margin for a slope that is off).</summary>
    public const int ApproachPercent = 80;

    /// <summary>The highest step ever set: the model's for this part of the voltage asked for (and one step more).</summary>
    public const int CapPercent = 108;

    /// <summary>A first measurement under this part of what the model expects is a fault (only from 1 V up).</summary>
    public const int ImplausiblePercent = 50;

    /// <summary>The most moves before the regulation gives up.</summary>
    public const int MaxMoves = 16;

    /// <summary>How much longer than the board's settle time a move may wait for two measurements to agree (times the settle time).</summary>
    public const int MaxSettleFactor = 8;

    private static int _vddStep;
    private static int _vppStep;
    private static int _learnedSettle;   // the settle time the measurements showed the stages need, when longer than the board says
    private static bool _boostOn;        // the +15 V switched on (IBoard.BoostSwitch)

    /// <summary>True while either supply's control output is above 0.</summary>
    public static bool On => _vddStep != 0 || _vppStep != 0;

    /// <summary>True while the +15 V is switched on (from before a supply's first step above 0 until both are at 0).</summary>
    public static bool BoostOn => _boostOn;

    /// <summary>The control step a supply is at.</summary>
    public static int Step(Supply supply) => supply == Supply.Vdd ? _vddStep : _vppStep;

    /// <summary>
    /// Both supplies off (VDD first, then VPP, as the Easy PDK leaves programming mode), then the +15 V off, whatever
    /// state they were in.
    /// </summary>
    public static void Off<TBoard>(ref TBoard board)
        where TBoard : struct, IBoard
    {
        board.SetControl(Supply.Vdd, 0);
        _vddStep = 0;
        board.SetControl(Supply.Vpp, 0);
        _vppStep = 0;
        board.BoostSwitch(false);
        _boostOn = false;
    }

    /// <summary>
    /// The +15 V off on its own, whatever the supplies' state (<see cref="Engine.SafeState"/>'s step after <see cref="Off"/>,
    /// for when Off failed before it got there): the engine first forgets it was on, so that the next step above 0
    /// switches it on again, then the board switches it off.
    /// </summary>
    public static void BoostOff<TBoard>(ref TBoard board)
        where TBoard : struct, IBoard
    {
        _boostOn = false;
        board.BoostSwitch(false);
    }

    /// <summary>
    /// Sets <paramref name="supply"/> to <paramref name="millivolts"/> (0: off) as the remarks say, and waits until it has
    /// settled. False when the request is above the board's limit or cannot be met; the supply is then left where the
    /// regulation stopped, and the caller switches everything off.
    /// </summary>
    public static bool Set<TBoard>(ref TBoard board, Supply supply, int millivolts)
        where TBoard : struct, IBoard =>
        Set(ref board, supply, millivolts, board.LimitMillivolts(supply));

    /// <summary>
    /// <see cref="Set{TBoard}(ref TBoard, Supply, int)"/> with the limit given: <paramref name="limitMillivolts"/> instead
    /// of the board's. Only a PMS150G's write and the meter check that names it pass more than the board's (6.6 V VDD:
    /// <see cref="Padauk.Pms150gVddMillivolts"/>); the regulation is the same, never above the request.
    /// </summary>
    public static bool Set<TBoard>(ref TBoard board, Supply supply, int millivolts, int limitMillivolts)
        where TBoard : struct, IBoard
    {
        if (millivolts <= 0)
        {
            Apply(ref board, supply, 0);
            return true;
        }

        if (millivolts > limitMillivolts)
        {
            return false;
        }

        var top = board.ControlSteps - 1;
        var fullScale = board.FullScaleMillivolts(supply);
        var modelSlope = fullScale * 100 / top;   // the model's millivolts per step, times 100
        var slope = modelSlope;
        var close = board.SenseToleranceMillivolts * 100;   // closer than this the measurement cannot tell
        var cap = Math.Min(top, StepFor(millivolts * CapPercent / 100, top, fullScale) + 1);
        var step = Math.Min(cap, StepFor(millivolts * StartPercent / 100, top, fullScale));

        var measured = Move(ref board, supply, step);
        var expected = (int)((long)step * fullScale / top);
        if (expected >= 1000 && measured * 100 < expected * ImplausiblePercent)
        {
            return false;   // the stage does not follow its control, or its measurement is broken
        }

        for (var move = 0; move < MaxMoves; move++)
        {
            if (measured > millivolts)
            {
                if (step == 0)
                {
                    return false;   // above the request with the control at 0: something else drives it
                }

                step = Math.Max(0, step - Math.Max(1, CeilingDivide((measured - millivolts) * 100, slope)));
                measured = Move(ref board, supply, step);
                continue;
            }

            var left = millivolts - measured;
            if (left * 100 < Math.Max(slope, close))
            {
                return true;   // less than one step (or than the measurement can tell) below: not above, as close as can be
            }

            if (step >= cap)
            {
                return false;   // not there at the cap: no supply to the stage, or a measurement that reads low
            }

            var up = Math.Min(cap - step, Math.Max(1, left * ApproachPercent / slope));
            var before = measured;
            step += up;
            measured = Move(ref board, supply, step);

            // the volts per step seen, when they are plausible (half to twice the model's)
            var seen = (measured - before) * 100 / up;
            if (seen * 2 > modelSlope && seen < modelSlope * 2)
            {
                slope = seen;
            }
        }

        return measured <= millivolts && (millivolts - measured) * 100 < 2 * Math.Max(slope, close);
    }

    /// <summary>The supply's output, measured, in millivolts (0 for a reading below 0).</summary>
    public static int Measure<TBoard>(ref TBoard board, Supply supply)
        where TBoard : struct, IBoard =>
        Math.Max(0, board.MeasureMillivolts(supply));

    // the model's step for a voltage: millivolts * top / full scale, to the nearest step
    private static int StepFor(int millivolts, int top, int fullScale) =>
        (int)Math.Min(top, ((long)millivolts * top + fullScale / 2) / fullScale);

    // a step set, then the settle time, then measured until two measurements half a settle time apart agree (within the
    // measurement's tolerance), at most MaxSettleFactor of the board's settle times more: a stage slower than the board
    // says is waited for instead of being read too early (which would push the next step past the request), and from
    // then on every move waits as long as that stage took
    private static int Move<TBoard>(ref TBoard board, Supply supply, int step)
        where TBoard : struct, IBoard
    {
        Apply(ref board, supply, step);
        var boardSettle = Math.Max(board.SettleMicroseconds, 2);
        var settle = Math.Max(boardSettle, _learnedSettle);
        board.DelayMicroseconds(settle);
        var measured = Measure(ref board, supply);
        var tolerance = Math.Max(board.SenseToleranceMillivolts, 1);
        var waited = 0;
        while (waited < MaxSettleFactor * boardSettle)
        {
            board.DelayMicroseconds(settle / 2);
            waited += settle / 2;
            var again = Measure(ref board, supply);
            var moved = again - measured;
            measured = again;
            if (moved <= tolerance && moved >= -tolerance)
            {
                break;
            }
        }

        if (waited > settle / 2)
        {
            // it was still moving after the settle time: the stage takes longer, so wait that long from now on
            _learnedSettle = Math.Min(settle + waited, MaxSettleFactor * boardSettle);
        }

        return measured;
    }

    // a control step set: the +15 V on first when it goes above 0 (the board returns once it is up), off again once both
    // controls are at 0
    private static void Apply<TBoard>(ref TBoard board, Supply supply, int step)
        where TBoard : struct, IBoard
    {
        if (step > 0 && !_boostOn)
        {
            board.BoostSwitch(true);
            _boostOn = true;
        }

        board.SetControl(supply, step);
        if (supply == Supply.Vdd)
        {
            _vddStep = step;
        }
        else
        {
            _vppStep = step;
        }

        if (_boostOn && _vddStep == 0 && _vppStep == 0)
        {
            board.BoostSwitch(false);
            _boostOn = false;
        }
    }

    private static int CeilingDivide(int dividend, int divisor) => (dividend + divisor - 1) / divisor;

    /// <summary>Forgets the steps (the tests' fresh start; the board's outputs are switched off by <see cref="Off"/>).</summary>
    internal static void Reset()
    {
        _vddStep = 0;
        _vppStep = 0;
        _learnedSettle = 0;
        _boostOn = false;
    }
}
