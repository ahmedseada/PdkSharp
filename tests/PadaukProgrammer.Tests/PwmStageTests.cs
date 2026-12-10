// Padauk programmer. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.

using PadaukProgrammer;

namespace PadaukProgrammer.Tests;

/// <summary>
/// Step 7: the supplies on a board whose control is PWM through an RC filter (the RP2040 and RP2350 boards): 4096
/// steps of 0.8 mV at the filter, an output that lags its control by the filter's time constant, a measurement coarser
/// than a step. The regulation still never leaves a supply above its request, also when the stage is slower than the
/// board says.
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
