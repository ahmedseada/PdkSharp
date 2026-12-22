// PdkSharp. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.

using System.Text;
using PdkSharp;
using static PdkSharp.Tests.Checks;

namespace PdkSharp.Tests;

/// <summary>
/// The +15 V that powers the supplies' op-amp stages (<see cref="IBoard.BoostSwitch"/>): off from the start, switched on
/// before either supply's control leaves 0 and off once both are back at 0, never on for a request the board refuses,
/// off when the PC goes quiet, and off after any failure, even one that keeps the supplies' switch-off from finishing.
/// The board's events (<see cref="BoardState.Events"/>) give the order.
/// </summary>
public sealed class BoostTests
{
    [Fact]
    public void The_firmware_starts_with_VDD_VPP_and_the_15_V_off_in_that_order()
    {
        var session = new Session();

        Assert.Equal(["VDD 0", "VPP 0", "boost off"], session.Board.StartEvents);
        Assert.False(session.Board.BoostOn);
        Assert.False(Supplies.BoostOn);
    }

    [Fact]
    public void O_switches_the_15_V_on_before_the_first_step_above_0_and_Q_switches_it_off_after_both_supplies()
    {
        var session = new Session();

        session.SetVoltages(2000, 4500);

        Assert.Equal(new byte[] { (byte)'A', 0, 0 }, session.Output());
        Assert.Equal(["on", "VDD", "VPP"], Collapsed(session.Board.Events));
        Assert.True(session.Board.BoostOn && Supplies.BoostOn);

        session.Command('Q');

        Assert.Equal(new byte[] { (byte)'A', 0, 0 }, session.Output());
        Assert.Equal(["VDD 0", "VPP 0", "boost off"], session.Board.Events[^3..]);
        Assert.False(session.Board.BoostOn || Supplies.BoostOn);
    }

    [Theory]
    [InlineData(0, 12000)]     // VPP above the board's 11 V
    [InlineData(6500, 0)]      // VDD above its 6 V
    public void A_request_above_the_limits_never_switches_the_15_V_on(int vdd, int vpp)
    {
        var session = new Session();

        session.SetVoltages(vdd, vpp);

        Assert.Equal(new byte[] { (byte)'E', 0, 0 }, session.Output());
        Assert.DoesNotContain("boost on", session.Board.Events);
        Assert.All(session.Board.Events.Where(e => e.StartsWith('V')), e => Assert.EndsWith(" 0", e, StringComparison.Ordinal));
        Assert.False(session.Board.BoostOn);
    }

    [Fact]
    public void O_of_0_V_switches_the_15_V_off_once_VPP_is_back_at_0()
    {
        var session = new Session();
        session.SetVoltages(2000, 4500);
        session.Output();
        session.Board.Events.Clear();

        session.SetVoltages(0, 0);

        Assert.Equal(new byte[] { (byte)'A', 0, 0 }, session.Output());
        Assert.Equal(["VDD 0", "VPP 0", "boost off"], session.Board.Events);
    }

    [Fact]
    public void Each_of_Ps_five_tries_has_the_15_V_on_around_VPP_then_VDD_and_off_after_both()
    {
        var session = new Session();

        session.Command('P');

        session.Answer();
        string[] onePowerUp = ["on", "VPP", "VDD", "VDD 0", "VPP 0", "off"];
        Assert.Equal(Enumerable.Repeat(onePowerUp, 5).SelectMany(steps => steps), Collapsed(session.Board.Events));
    }

    [Fact]
    public void Calibration_and_run_mode_switch_the_15_V_on_before_VDD_and_off_at_their_end()
    {
        var loop = new FakeCalibrationLoop(Calibration.Ihrc, trim => 2000000 * (0.70 + 0.0045 * trim));
        var session = new Session(ic: new FakePadauk { Loop = loop, Serial = new FakeSerial(9600, Encoding.ASCII.GetBytes("Uhi")) });

        session.Command('C', [.. BitConverter.GetBytes(1u), .. BitConverter.GetBytes(5000u), .. BitConverter.GetBytes(2000000u),
            .. BitConverter.GetBytes(7u)]);

        Assert.Equal('A', session.Answer().Type);
        AssertOnBeforeVddAndOffAtTheEnd(session.Board.Events);
        session.Board.Events.Clear();

        session.Command('X', BitConverter.GetBytes(5000u));
        session.Idle(5);
        session.Command('Q');

        AssertOnBeforeVddAndOffAtTheEnd(session.Board.Events);
        Assert.False(session.Board.BoostOn);
    }

    [Fact]
    public void The_15_V_goes_off_with_the_supplies_when_the_PC_goes_quiet()
    {
        var session = new Session();
        session.SetVoltages(5000, 8000);
        session.Output();

        session.Idle(Engine.QuietMilliseconds - 10);
        Assert.True(session.Board.BoostOn);
        session.Idle(20);

        Assert.False(session.Board.BoostOn || Supplies.BoostOn);
        Assert.Equal(["VDD 0", "VPP 0", "boost off"], session.Board.Events[^3..]);
    }

    [Fact]
    public void A_board_whose_15_V_takes_time_to_start_is_waited_for_before_the_first_step_counts()
    {
        var session = new Session();
        session.Board.BoostStartMicroseconds = 10000;   // the ESP32 board's 10 ms (Esp32Board.BoostStartMilliseconds)
        var before = session.Board.Nanoseconds;

        session.SetVoltages(5000, 8000);

        Assert.Equal(new byte[] { (byte)'A', 0, 0 }, session.Output());
        Assert.True(session.Board.Nanoseconds - before >= 10_000_000);
        Assert.InRange(session.Board.Analog.TrueVolts(Supply.Vpp), 7.9, 8.0 + 0.005);
    }

    [Fact]
    public void When_switching_a_supply_off_fails_the_safe_state_still_switches_the_15_V_off()
    {
        var session = new Session();
        session.SetVoltages(5000, 8000);
        session.Output();
        session.Board.Events.Clear();
        session.Board.FailOn = "SetControl";
        session.Board.FailAlways = true;   // Supplies.Off cannot set a control either

        session.SetVoltages(0, 0);

        Assert.Equal(new byte[] { (byte)'E', 0, 0 }, session.Output());
        Assert.Equal("boost off", session.Board.Events[^1]);
        Assert.False(session.Board.BoostOn || Supplies.BoostOn);
        Assert.Equal(0, session.Board.Leds);

        // the engine knows the switch is off: the next supply switches it on again and is reached
        session.Board.FailOn = null;
        session.Board.FailAlways = false;
        session.SetVoltages(5000, 8000);
        Assert.Equal(new byte[] { (byte)'A', 0, 0 }, session.Output());
        Assert.True(session.Board.BoostOn && Supplies.BoostOn);
    }

    [Fact]
    public void A_switch_that_fails_coming_on_leaves_nothing_up_and_the_engine_answers_on()
    {
        var session = new Session();
        session.Board.FailOn = "BoostSwitch";

        session.SetVoltages(5000, 8000);

        Assert.Equal(new byte[] { (byte)'E', 0, 0 }, session.Output());
        Assert.Equal([0, 0], session.Board.Analog.Step);
        Assert.False(session.Board.BoostOn || Supplies.BoostOn || Supplies.On);
        session.Command('I');
        Assert.Equal('A', session.Answer().Type);
    }

    // the +15 V on before VDD's first step and never again after, then VDD, VPP and the +15 V off at the end
    private static void AssertOnBeforeVddAndOffAtTheEnd(List<string> events)
    {
        var steps = Collapsed(events);
        Assert.Equal(["on", "VDD"], steps[..2]);
        Assert.Equal(["VDD 0", "VPP 0", "off"], steps[^3..]);
        Assert.Equal(1, steps.Count(step => step == "on"));
        Assert.DoesNotContain("VPP", steps);
    }
}