// Padauk programmer. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.

using PadaukProgrammer;

namespace PadaukProgrammer.Tests;

/// <summary>
/// The supplies through a stage that lags its control: PWM through an RC filter (the RP2040 and RP2350 boards to come:
/// 4096 steps of 0.8 mV at the filter, a measurement coarser than a step), or the ESP32's DAC stage if it turns out
/// slower than its board says. The regulation confirms each move by measuring, and still never leaves a supply above
/// its request.
/// </summary>
public sealed class PwmStageTests
{
    private const double SenseStepVolts = 3.3 / 4096 * 6;

    private static Session PwmBoard(double lagMicroseconds, int settleMicroseconds)
    {
        var session = new Session(analog =>
        {
            analog.Steps = 4096;
            analog.LagMicroseconds = lagMicroseconds;
        });
        session.Board.SettleMicroseconds = settleMicroseconds;
        session.Board.SenseToleranceMillivolts = 10;
        return session;
    }

    [Theory]
    [MemberData(nameof(SupplyTests.TableVoltages), MemberType = typeof(SupplyTests))]
    public void Every_table_voltage_is_reached_from_below_through_the_filter(int vdd, int vpp)
    {
        var session = PwmBoard(lagMicroseconds: 1000, settleMicroseconds: 5000);

        session.SetVoltages(vdd, vpp);

        Assert.Equal(new byte[] { (byte)'A', 0, 0 }, session.Output());
        session.Wait(20);   // the filter all the way settled
        AssertClose(session, Supply.Vdd, vdd);
        AssertClose(session, Supply.Vpp, vpp);
    }

    [Fact]
    public void A_stage_slower_than_the_board_says_is_waited_for_and_never_overshoots()
    {
        // the board claims 1 ms; the filter takes a 2 ms time constant (14 ms to 0.1 %)
        var session = PwmBoard(lagMicroseconds: 2000, settleMicroseconds: 1000);

        session.SetVoltages(5800, 10500);

        Assert.Equal(new byte[] { (byte)'A', 0, 0 }, session.Output());
        session.Wait(30);
        AssertClose(session, Supply.Vdd, 5800);
        AssertClose(session, Supply.Vpp, 10500);
    }

    [Fact]
    public void Setting_both_supplies_through_the_filter_stays_well_inside_a_commands_time()
    {
        var session = PwmBoard(lagMicroseconds: 1000, settleMicroseconds: 5000);
        var before = session.Board.Nanoseconds;

        session.SetVoltages(5800, 8500);

        session.Output();
        Assert.InRange((session.Board.Nanoseconds - before) / 1e6, 0, 150);
    }

    [Fact]
    public void A_DAC_stage_slower_than_the_board_says_never_overshoots()
    {
        // the ESP32's stage (256 steps): its board says 2 ms; suppose its output capacitor made it a 3 ms time constant
        var session = new Session(analog => analog.LagMicroseconds = 3000);
        session.Board.SettleMicroseconds = 2000;
        session.Board.SenseToleranceMillivolts = 10;

        session.SetVoltages(5800, 10500);

        Assert.Equal(new byte[] { (byte)'A', 0, 0 }, session.Output());
        session.Wait(40);
        var analog = session.Board.Analog;
        Assert.InRange(analog.Highest[(int)Supply.Vdd], 5.8 - 0.1, 5.8 + 0.001);
        Assert.InRange(analog.Highest[(int)Supply.Vpp], 10.5 - 0.15, 10.5 + 0.001);
    }

    private static void AssertClose(Session session, Supply supply, int millivolts)
    {
        var analog = session.Board.Analog;
        var target = millivolts / 1000.0;
        if (millivolts == 0)
        {
            Assert.Equal(0, analog.Step[(int)supply]);
            return;
        }

        // within the measurement's tolerance (and twice it, after the last move) below, never above
        Assert.InRange(analog.TrueVolts(supply), target - 0.02 - SenseStepVolts, target + SenseStepVolts);
        Assert.InRange(analog.Highest[(int)supply], 0, target + SenseStepVolts);
    }
}
