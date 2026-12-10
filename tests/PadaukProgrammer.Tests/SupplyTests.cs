// Padauk programmer. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.

using PadaukProgrammer;

namespace PadaukProgrammer.Tests;

/// <summary>
/// Step 2: 'O' sets VDD and VPP, regulated against their measurement, never above the request, everything off on a
/// fault; 'U' measures them; the supplies go off at start, on errors and when the PC goes quiet. On the classic ESP32's
/// analog stage as <see cref="AnalogStage"/> models it.
/// </summary>
public sealed class SupplyTests
{
    // one ADC step on the stage's side: 3.3 V / 4096 times the divider's 6, about 4.8 mV
    private const double SenseStepVolts = 3.3 / 4096 * 6;

    // the voltages easypdkprog's table asks for (cmd and operation pairs of the PMS150C, PFS154 and PFS173) and the probe's
    public static TheoryData<int, int> TableVoltages => new()
    {
        { 2000, 4500 },    // probe
        { 2500, 5500 },    // PFS154 / PFS173 read, entry
        { 3000, 5000 },    // PMS150C read
        { 2500, 6500 },    // PFS173 write entry
        { 3000, 9000 },    // PFS154 / PFS173 erase
        { 4300, 8000 },    // PMS150C write entry
        { 5800, 8500 },    // PFS154 write
        { 5800, 9000 },    // PFS173 write
        { 5800, 10500 },   // PMS150C write
        { 5000, 0 },       // run mode's VDD alone
    };

    [Theory]
    [MemberData(nameof(TableVoltages))]
    public void O_reaches_each_table_voltage_from_below_and_never_goes_above(int vdd, int vpp)
    {
        var session = new Session();

        session.SetVoltages(vdd, vpp);

        Assert.Equal(new byte[] { (byte)'A', 0, 0 }, session.Output());
        AssertJustBelow(session, Supply.Vdd, vdd);
        AssertJustBelow(session, Supply.Vpp, vpp);
        Assert.Equal(vdd > 0 || vpp > 0 ? 0b111 : 0, session.Board.Leds);
    }

    [Theory]
    [InlineData(3.10)]   // the ESP32's DAC tops out below its supply
    [InlineData(3.20)]
    [InlineData(3.35)]
    public void A_DAC_whose_full_scale_is_off_the_model_still_regulates(double dacFullScale)
    {
        var session = new Session(analog => analog.DacFullScaleVolts = dacFullScale);

        session.SetVoltages(5800, 8500);

        Assert.Equal(new byte[] { (byte)'A', 0, 0 }, session.Output());
        AssertJustBelow(session, Supply.Vdd, 5800);
        AssertJustBelow(session, Supply.Vpp, 8500);
    }

    [Theory]
    [InlineData(0.98, 1.0)]   // 2 % low and high gains (1 % resistors)
    [InlineData(1.02, 1.0)]
    [InlineData(1.0, 0.98)]
    [InlineData(1.0, 1.02)]
    public void Gains_off_the_model_still_regulate(double vddFactor, double vppFactor)
    {
        var session = new Session(analog =>
        {
            analog.VddGain *= vddFactor;
            analog.VppGain *= vppFactor;
        });

        session.SetVoltages(5000, 9000);

        Assert.Equal(new byte[] { (byte)'A', 0, 0 }, session.Output());
        AssertJustBelow(session, Supply.Vdd, 5000);
        AssertJustBelow(session, Supply.Vpp, 9000);
    }

    [Fact]
    public void A_measurement_that_reads_2_percent_low_leaves_the_supply_at_most_2_percent_high()
    {
        var session = new Session(analog => analog.SenseFactor = 0.98);

        session.SetVoltages(5000, 9000);

        Assert.Equal(new byte[] { (byte)'A', 0, 0 }, session.Output());
        Assert.InRange(session.Board.Analog.Highest[(int)Supply.Vpp], 0, 9.0 / 0.98 + SenseStepVolts);
    }

    [Fact]
    public void A_measurement_that_reads_10_percent_low_hits_the_cap_switches_off_and_errs()
    {
        var session = new Session(analog => analog.SenseFactor = 0.90);

        session.SetVoltages(5000, 9000);

        AssertOffWithError(session);
        // never past the cap: the model's nearest step for 108 % of the request, and one step more
        Assert.InRange(session.Board.Analog.Highest[(int)Supply.Vdd], 0, 5.0 * 1.08 + 1.5 * 6.6 / 255);
    }

    [Fact]
    public void A_broken_measurement_is_caught_at_the_first_step()
    {
        var session = new Session(analog => analog.SenseBroken = true);

        session.SetVoltages(5000, 9000);

        AssertOffWithError(session);
        Assert.InRange(session.Board.Analog.Highest[(int)Supply.Vdd], 0, 5.0 * Supplies.StartPercent / 100 + 0.03);
        Assert.InRange(session.Board.Analog.Highest[(int)Supply.Vpp], 0, 0.01);   // VPP never started (the stage's floor)
    }

    [Fact]
    public void Without_the_15_V_supply_O_switches_off_and_errs()
    {
        var session = new Session(analog => analog.SupplyVolts = 0);

        session.SetVoltages(5000, 9000);

        AssertOffWithError(session);
    }

    [Fact]
    public void A_12_V_supply_reaches_9_V_but_not_10_5_V()
    {
        // a PD trigger whose charger had no 15 V gives the next lower one: the LM358 then tops out near 10 V
        var session = new Session(analog => analog.SupplyVolts = 12.0);

        session.SetVoltages(5800, 9000);
        Assert.Equal(new byte[] { (byte)'A', 0, 0 }, session.Output());

        session.SetVoltages(5800, 10500);
        AssertOffWithError(session);
    }

    [Theory]
    [InlineData(6001, 0)]      // above the board's VDD limit
    [InlineData(0, 11001)]     // above its VPP limit
    [InlineData(-1, 5000)]     // 0xFFFFFFFF: above any limit
    public void A_request_above_the_limits_is_refused_and_everything_stays_off(int vdd, int vpp)
    {
        var session = new Session();

        session.SetVoltages(vdd, vpp);

        AssertOffWithError(session);
        Assert.InRange(session.Board.Analog.Highest[(int)Supply.Vdd], 0, 0.01);   // nothing was ever set
        Assert.InRange(session.Board.Analog.Highest[(int)Supply.Vpp], 0, 0.01);
    }

    [Fact]
    public void A_failed_O_switches_off_what_a_good_one_had_set()
    {
        var session = new Session();
        session.SetVoltages(5000, 8000);
        Assert.Equal(new byte[] { (byte)'A', 0, 0 }, session.Output());

        session.SetVoltages(5000, 12000);

        AssertOffWithError(session);
    }

    [Fact]
    public void O_of_zero_switches_both_off_and_the_LEDs_too()
    {
        var session = new Session();
        session.SetVoltages(5000, 8000);
        session.Output();

        session.SetVoltages(0, 0);

        Assert.Equal(new byte[] { (byte)'A', 0, 0 }, session.Output());
        Assert.Equal([0, 0], session.Board.Analog.Step);
        Assert.Equal(0, session.Board.Leds);
    }

    [Fact]
    public void O_with_too_short_a_payload_is_an_error()
    {
        var session = new Session();

        session.Command('O', 0x88, 0x13, 0, 0);

        Assert.Equal(new byte[] { (byte)'E', 0, 0 }, session.Output());
        Assert.DoesNotContain(session.Board.Analog.Moves, move => move.Step != 0);
    }

    [Fact]
    public void U_reports_the_reference_and_the_measured_supplies()
    {
        var session = new Session();
        session.SetVoltages(2500, 5500);
        session.Output();

        session.Command('U');

        var (type, payload) = session.Answer();
        Assert.Equal('A', type);
        Assert.Equal(12, payload.Length);
        Assert.Equal(3300u, BitConverter.ToUInt32(payload, 0));
        Assert.Equal((uint)session.Board.Analog.MeasureMillivolts(Supply.Vdd), BitConverter.ToUInt32(payload, 4));
        Assert.Equal((uint)session.Board.Analog.MeasureMillivolts(Supply.Vpp), BitConverter.ToUInt32(payload, 8));
        Assert.InRange((int)BitConverter.ToUInt32(payload, 4), 2500 - 30, 2500);
        Assert.InRange((int)BitConverter.ToUInt32(payload, 8), 5500 - 60, 5500);
    }

    [Fact]
    public void U_with_everything_off_reports_about_zero()
    {
        var session = new Session();

        session.Command('U');

        var payload = session.Answer().Payload;
        Assert.InRange((int)BitConverter.ToUInt32(payload, 4), 0, 10);
        Assert.InRange((int)BitConverter.ToUInt32(payload, 8), 0, 10);
    }

    [Fact]
    public void The_supplies_start_off()
    {
        var session = new Session(analog =>
        {
            // as if a previous program had left the outputs up
            analog.Step[0] = 200;
            analog.Step[1] = 200;
        });

        Assert.Equal([0, 0], session.Board.Analog.Step);
        Assert.Equal(0, session.Board.Leds);
        Assert.False(Supplies.On);
    }

    [Fact]
    public void The_supplies_go_off_when_the_PC_goes_quiet()
    {
        var session = new Session();
        session.SetVoltages(5000, 8000);
        session.Output();

        session.Idle(Engine.QuietMilliseconds - 10);
        Assert.True(Supplies.On);
        session.Idle(20);

        Assert.False(Supplies.On);
        Assert.Equal([0, 0], session.Board.Analog.Step);
        Assert.Equal(0, session.Board.Leds);
    }

    [Fact]
    public void A_PC_that_keeps_asking_U_keeps_them_on()
    {
        var session = new Session();
        session.SetVoltages(5000, 8000);

        for (var second = 0; second < 20; second++)
        {
            session.Idle(1000);
            session.Command('U');
        }

        Assert.True(Supplies.On);
        Assert.Equal(0b111, session.Board.Leds);
    }

    [Theory]
    [MemberData(nameof(TableVoltages))]
    public void Setting_a_supply_takes_a_bounded_number_of_moves(int vdd, int vpp)
    {
        var session = new Session();

        session.SetVoltages(vdd, vpp);

        // at most MaxMoves + 1 settles a supply: 2 x 17 x 1 ms here, well inside the PC's 1 s for an IC command
        Assert.InRange(session.Board.Analog.Moves.Count, 0, 2 * (Supplies.MaxMoves + 1));
    }

    // the supply ended within one step (and the sense's resolution) below the request, and was never above it
    private static void AssertJustBelow(Session session, Supply supply, int millivolts)
    {
        var analog = session.Board.Analog;
        var target = millivolts / 1000.0;
        var oneStep = analog.DacFullScaleVolts / (analog.Steps - 1) * (supply == Supply.Vdd ? analog.VddGain : analog.VppGain);
        var final = analog.TrueVolts(supply);
        if (millivolts == 0)
        {
            Assert.Equal(0, analog.Step[(int)supply]);
            return;
        }

        Assert.InRange(final, target - oneStep - SenseStepVolts, target + SenseStepVolts);
        Assert.InRange(analog.Highest[(int)supply], 0, target + SenseStepVolts);
    }

    private static void AssertOffWithError(Session session)
    {
        Assert.Equal(new byte[] { (byte)'E', 0, 0 }, session.Output());
        Assert.Equal([0, 0], session.Board.Analog.Step);
        Assert.Equal(0, session.Board.Leds);
        Assert.False(Supplies.On);
    }
}
