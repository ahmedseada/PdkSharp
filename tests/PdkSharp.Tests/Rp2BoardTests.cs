// PdkSharp. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.

using System.Text;
using PdkSharp;
using static PdkSharp.Tests.Checks;

namespace PdkSharp.Tests;

/// <summary>
/// The engine on the second host's boards (piece C: src/PdkSharp.Rp2, the RP2040 Pico and the RP2350-Zero), as the fake
/// board gives their numbers: 'I' with each board's hardware number; the supplies through PWM into two RC poles of
/// 0.47 ms (4096 steps; the model's full scale VDD 6328 mV and VPP 12469 mV, the 220k divider's loss counted; the RP2's
/// ADC within 15 mV, an ADS1115 within 5 mV), every voltage of easypdkprog 1.3's table reached from below on a stage as
/// the model says, 4 % weaker or 4 % stronger; a missing ADS1115 (every measurement 0 V); and the +15 V switch on GPIO7,
/// 10 ms to come up, around every command that powers the IC.
/// </summary>
public sealed class Rp2BoardTests
{
    /// <summary>easypdkprog 1.3's table's voltages (fpdkicdata.c), VDD's and VPP's, in millivolts.</summary>
    public static TheoryData<int, int, double> Voltages
    {
        get
        {
            var data = new TheoryData<int, int, double>();
            foreach (var gain in new[] { 1.00, 0.96, 1.04 })
            {
                foreach (var vdd in new[] { 2000, 2500, 3000, 4300, 5000, 5300, 5500, 5800 })
                {
                    data.Add(vdd, 0, gain);
                }

                foreach (var vpp in new[] { 4500, 5000, 5500, 6500, 8000, 8500, 9000, 10500, 11000 })
                {
                    data.Add(0, vpp, gain);
                }
            }

            return data;
        }
    }

    [Theory]
    [InlineData(2, "FREE-PDK EASY PROG - HW:9.2 SW:0.8 PROTO:1.3\n")]   // the RP2040 Pico
    [InlineData(3, "FREE-PDK EASY PROG - HW:9.3 SW:0.8 PROTO:1.3\n")]   // the RP2350-Zero
    public void I_answers_each_RP2_boards_hardware_number(int minor, string version)
    {
        var session = new Session(board: board => board.HardwareMinor = minor);

        session.Command('I');

        Assert.Equal(new byte[] { (byte)'A', 45, 0 }.Concat(Encoding.ASCII.GetBytes(version)), session.Output());
        Assert.Equal(45, version.Length);
    }

    /// <summary>
    /// Each voltage of the table on one supply (the other at 0): the regulation ends at or below it, closer than a step or
    /// than the measurement can tell (the ADC's 15 mV), the output never above it on the way (followed through the
    /// stages' settling), no step past the model's for 108 % of it and one more, and within 150 ms of simulated time;
    /// with the model's gain, and with a stage 4 % weaker or 4 % stronger (the 220k's tolerance and the op-amps').
    /// </summary>
    [Theory]
    [MemberData(nameof(Voltages))]
    public void Every_table_voltage_is_reached_from_below_through_the_RP2s_two_RC_poles(int vdd, int vpp, double gain)
    {
        var session = Rp2(gain, ads1115: false);
        var before = session.Board.Nanoseconds;

        session.SetVoltages(vdd, vpp);

        Assert.Equal(new byte[] { (byte)'A', 0, 0 }, session.Output());
        AssertReachedFromBelow(session, vdd, vpp, before, toleranceMillivolts: 15);
    }

    /// <summary>The same with an ADS1115's measurement (0.375 mV a step after the divider: within 5 mV), with the model's gain.</summary>
    [Theory]
    [InlineData(2000, 0)]
    [InlineData(5800, 0)]
    [InlineData(0, 4500)]
    [InlineData(0, 8500)]
    [InlineData(0, 11000)]
    public void Every_table_voltage_is_reached_from_below_measured_by_an_ADS1115(int vdd, int vpp)
    {
        var session = Rp2(1.00, ads1115: true);
        var before = session.Board.Nanoseconds;

        session.SetVoltages(vdd, vpp);

        Assert.Equal(new byte[] { (byte)'A', 0, 0 }, session.Output());
        AssertReachedFromBelow(session, vdd, vpp, before, toleranceMillivolts: 5);
    }

    /// <summary>
    /// An ADS1115 build whose ADS1115 does not answer: every measurement 0 V. 'O' 2.0 V / 4.5 V: the +15 V on, VDD's first
    /// step (the model's for 90 % of 2.0 V: 1165), its measurement under half the model's, so VDD back to 0, VPP to 0 and
    /// the +15 V off; 'E'; VPP never above 0.
    /// </summary>
    [Fact]
    public void A_missing_ADS1115_fails_the_first_supply_at_its_first_step_and_switches_everything_off()
    {
        var session = Rp2(1.00, ads1115: true);
        session.Board.Analog.SenseBroken = true;

        session.SetVoltages(2000, 4500);

        Assert.Equal(new byte[] { (byte)'E', 0, 0 }, session.Output());
        Assert.Equal(["boost on", "VDD 1165", "VDD 0", "VPP 0", "boost off"], session.Board.Events);
        Assert.DoesNotContain(session.Board.Analog.Moves, move => move.Supply == Supply.Vpp && move.Step != 0);
        Assert.InRange(session.Board.Analog.Highest[(int)Supply.Vpp], 0, session.Board.Analog.FloorVolts);   // the op-amp's floor
        Assert.False(session.Board.BoostOn || Supplies.BoostOn || Supplies.On);
    }

    /// <summary>
    /// The RP2's +15 V switch takes 10 ms to come up (Rp2Board.BoostStartMilliseconds): 'P' on an empty socket still has
    /// it on around each of its five tries (VPP, then VDD, up; VDD, then VPP, off) and answers nothing found; with an IC,
    /// 'C' and 'X' switch it on before VDD's first step, and 'Q' switches VDD off, then VPP, then it.
    /// </summary>
    [Fact]
    public void With_a_10_ms_switch_P_C_X_and_Q_keep_the_15_V_around_the_supplies()
    {
        var empty = Rp2(1.00, ads1115: false, boostMicroseconds: 10000);

        empty.Command('P');

        var (type, payload) = empty.Answer();
        Assert.Equal(('A', 16), (type, payload.Length));
        Assert.Equal([0u, 4500u, 2000u, 0u], Enumerable.Range(0, 4).Select(i => BitConverter.ToUInt32(payload, 4 * i)));
        string[] onePowerUp = ["on", "VPP", "VDD", "VDD 0", "VPP 0", "off"];
        Assert.Equal(Enumerable.Repeat(onePowerUp, 5).SelectMany(steps => steps), Collapsed(empty.Board.Events));

        var loop = new FakeCalibrationLoop(Calibration.Ihrc, trim => 2000000 * (0.70 + 0.0045 * trim));
        var session = Rp2(1.00, ads1115: false, boostMicroseconds: 10000,
            ic: new FakePadauk { Loop = loop, Serial = new FakeSerial(9600, Encoding.ASCII.GetBytes("Uhi")) });

        session.Command('C', [.. BitConverter.GetBytes(1u), .. BitConverter.GetBytes(5000u), .. BitConverter.GetBytes(2000000u),
            .. BitConverter.GetBytes(7u)]);
        Assert.Equal('A', session.Answer().Type);
        var calibration = Collapsed(session.Board.Events);
        Assert.Equal(["on", "VDD"], calibration[..2]);
        Assert.Equal(["VDD 0", "VPP 0", "off"], calibration[^3..]);
        session.Board.Events.Clear();

        session.Command('X', BitConverter.GetBytes(5000u));
        session.Idle(5);
        var run = Collapsed(session.Board.Events);
        Assert.Equal(["on", "VDD"], run[..2]);
        Assert.True(session.Board.BoostOn);
        session.Board.Events.Clear();

        session.Command('Q');
        Assert.Equal(["VDD 0", "VPP 0", "boost off"], session.Board.Events[^3..]);
        // run mode's end and 'Q' each switch everything off, in that order (VDD, VPP, then the +15 V): nothing comes on
        Assert.All(session.Board.Events, e => Assert.Contains(e, (string[])["VDD 0", "VPP 0", "boost off"]));
        Assert.False(session.Board.BoostOn || Supplies.BoostOn);
    }

    /// <summary>
    /// A fake RP2 board: 4096 steps; the model's full scale VDD 6328 mV and VPP 12469 mV; the real stage that times
    /// <paramref name="gain"/>, through two RC poles of 0.47 ms; the board waits 5 ms for it; the RP2's ADC (12 bits, 15 mV)
    /// or an ADS1115 at +-2.048 V (5 mV).
    /// </summary>
    private static Session Rp2(double gain, bool ads1115, int boostMicroseconds = 0, IFakeIc? ic = null) =>
        new(analog =>
        {
            analog.Steps = 4096;
            analog.DacFullScaleVolts = 1.0;
            analog.VddGain = 6.328 * gain;
            analog.VppGain = 12.469 * gain;
            analog.LagMicroseconds = 470;
            analog.Poles = 2;
            analog.TrackDelays = true;
            if (ads1115)
            {
                analog.SenseFullScaleVolts = 2.048;
                analog.SenseCounts = 32768;
            }
        }, ic, board =>
        {
            board.HardwareMinor = 2;
            board.VddFullScaleMillivolts = 6328;
            board.VppFullScaleMillivolts = 12469;
            board.SettleMicroseconds = 5000;
            board.SenseToleranceMillivolts = ads1115 ? 5 : 15;
            board.BoostStartMicroseconds = boostMicroseconds;
        });

    private static void AssertReachedFromBelow(Session session, int vdd, int vpp, long before, int toleranceMillivolts)
    {
        var elapsed = (session.Board.Nanoseconds - before) / 1e6;
        Assert.InRange(elapsed, 0, 150);
        foreach (var (supply, millivolts) in new[] { (Supply.Vdd, vdd), (Supply.Vpp, vpp) })
        {
            var analog = session.Board.Analog;
            var top = analog.Steps - 1;
            var fullScale = supply == Supply.Vdd ? 6328 : 12469;
            if (millivolts == 0)
            {
                Assert.Equal(0, analog.Step[(int)supply]);
                Assert.DoesNotContain(analog.Moves, move => move.Supply == supply && move.Step != 0);
                continue;
            }

            // the model's step for 108 % of the request, and one more: the most ever set
            var cap = (int)Math.Min(top, ((long)(millivolts * 108 / 100) * top + fullScale / 2) / fullScale) + 1;
            Assert.All(analog.Moves.Where(move => move.Supply == supply), move => Assert.InRange(move.Step, 0, cap));
            var stepMillivolts = fullScale / (double)top;
            var measured = analog.MeasureMillivolts(supply);
            Assert.InRange(measured, millivolts - Math.Max(stepMillivolts, toleranceMillivolts), millivolts);
            // the true output: settled at or below the request, and never above it on the way
            session.Wait(10);
            Assert.InRange(analog.TrueVolts(supply) * 1000, millivolts - Math.Max(stepMillivolts, toleranceMillivolts) - 5, millivolts);
            Assert.InRange(analog.Highest[(int)supply] * 1000, 0, millivolts);
        }
    }
}
