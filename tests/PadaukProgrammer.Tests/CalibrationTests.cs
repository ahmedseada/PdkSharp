// Padauk programmer. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.

using PadaukProgrammer;

namespace PadaukProgrammer.Tests;

/// <summary>
/// Step 4: 'C' on a PFS154 that runs easypdkprog's calibration loop (<see cref="FakeCalibrationLoop"/>): the trim found,
/// the clock answered, the steps in step with PA3, the voltages, the time, and the failures.
/// </summary>
public sealed class CalibrationTests
{
    // an IHRC whose system clock goes from 0.70 to 1.42 of the nominal over the trims 0-0x9F (0.45 % a step); the
    // nominal (2 MHz: ChipSharp's pfs154-bare, the IHRC / 8) is reached between 66 and 67
    private static double Ihrc(int trim, double nominal) => nominal * (0.70 + 0.0045 * trim);

    // an ILRC: only the upper 4 bits count
    private static double IlrcClock(int trim) => 55000 * (0.6 + 0.05 * (trim >> 4));

    private static byte[] Payload(int kind, int vddMillivolts, int frequency, int multiplier = 7) =>
        [.. BitConverter.GetBytes((uint)kind), .. BitConverter.GetBytes((uint)vddMillivolts),
            .. BitConverter.GetBytes((uint)frequency), .. BitConverter.GetBytes((uint)multiplier)];

    private static Session WithLoop(FakeCalibrationLoop? loop, out FakePadauk ic)
    {
        ic = new FakePadauk { Loop = loop };
        return new Session(ic: ic);
    }

    private static (uint Value, uint Clock) Calibrated(Session session)
    {
        var (type, payload) = session.Answer();
        Assert.Equal('A', type);
        Assert.Equal(8, payload.Length);
        return (BitConverter.ToUInt32(payload, 0), BitConverter.ToUInt32(payload, 4));
    }

    private static void AssertLeftSafe(Session session)
    {
        Assert.False(Supplies.On);
        Assert.Equal([0, 0], session.Board.Analog.Step);
        Assert.True(session.Board.Lines.Idle, "a target line is still an output");
        Assert.False(session.Board.CounterOpen);
        Assert.Equal(0, session.Board.Leds);
    }

    [Theory]
    [InlineData(2000000)]   // ChipSharp's pfs154-bare: the IHRC / 8
    [InlineData(8000000)]   // the IHRC / 2, free-pdk's examples' usual
    [InlineData(1000000)]
    public void IHRC_finds_the_trim_nearest_the_clock_asked_for(int frequency)
    {
        var loop = new FakeCalibrationLoop(Calibration.Ihrc, trim => Ihrc(trim, frequency));
        var session = WithLoop(loop, out var ic);

        session.Command('C', Payload(Calibration.Ihrc, 5000, frequency));

        var (value, clock) = Calibrated(session);
        var nearest = Enumerable.Range(1, 0x9F).MinBy(t => Math.Abs(Ihrc(t, frequency) - frequency));
        Assert.Equal((uint)nearest, value);
        Assert.InRange(clock, frequency * 0.997, frequency * 1.003);   // within the step, and inside easypdkprog's 10 %
        // the trims 1 to 0x9F, one step each: the IC ends at 0x9F
        Assert.Equal(0x9F, loop.Trim);
        Assert.All(loop.Gates, gate => Assert.Equal(1, gate));
        Assert.InRange(ic.RunningVdd, 4.9, 5.0);   // the voltage asked for, from below; VPP off: the IC runs its program
        Assert.InRange(session.Board.Analog.Highest[(int)Supply.Vpp], 0, 0.01);
        AssertLeftSafe(session);
    }

    [Fact]
    public void IHRC_with_a_window_long_enough_tells_neighbouring_trims_apart()
    {
        // 0.45 % a step; a 2 MHz clock measured over 14 ms (4000 of PA3's periods): about 0.03 % a count
        Assert.Equal(14000, Calibration.WindowMicroseconds(2000000, 7));
        Assert.Equal(10000, Calibration.WindowMicroseconds(8000000, 7));      // at least 10 ms
        Assert.Equal(250000, Calibration.WindowMicroseconds(55000, 7));       // at most 250 ms (the ILRC)
    }

    [Fact]
    public void ILRC_steps_by_16_and_finds_the_nearest()
    {
        var loop = new FakeCalibrationLoop(Calibration.Ilrc, IlrcClock);
        var session = WithLoop(loop, out _);

        session.Command('C', Payload(Calibration.Ilrc, 5000, 55000));

        var (value, clock) = Calibrated(session);
        // 0.6 + 0.05 n = 1 at n = 8: the value 0x80 (measured at 0x81, the Easy PDK's one step ahead: the same upper bits)
        Assert.Equal(0x80u, value);
        Assert.InRange(clock, 55000 * 0.995, 55000 * 1.005);
        Assert.Equal([1, 15, 1, 15, 1], loop.Gates.Take(5));
    }

    [Fact]
    public void Bandgap_finds_the_first_value_where_the_comparator_reads_low()
    {
        var loop = new FakeCalibrationLoop(Calibration.Bandgap, _ => 2000000, bandgapThreshold: 0x55);
        var session = WithLoop(loop, out _);

        session.Command('C', Payload(Calibration.Bandgap, 5000, 0));

        var (value, clock) = Calibrated(session);
        Assert.Equal(0x60u, value);   // the first of 0x00, 0x10, ... at or past the threshold (the trim one step ahead)
        Assert.Equal(0u, clock);
        AssertLeftSafe(session);
    }

    [Fact]
    public void An_IC_without_the_loop_fails_the_calibration()
    {
        var session = WithLoop(null, out _);

        session.Command('C', Payload(Calibration.Ihrc, 5000, 2000000));

        Assert.Equal(new byte[] { (byte)'E', 0, 0 }, session.Output());   // easypdkprog: "Calibration failed"
        AssertLeftSafe(session);
    }

    [Fact]
    public void An_IC_that_does_not_see_PA4_high_fails_instead_of_answering_an_untrimmed_value()
    {
        // at VDD 5 V the PFS154 needs 0.7 x VDD = 3.5 V on PA4; a 3.3 V programmer is below that on paper
        var loop = new FakeCalibrationLoop(Calibration.Ihrc, trim => Ihrc(trim, 2000000)) { SeesPa4High = false };
        var session = WithLoop(loop, out _);

        session.Command('C', Payload(Calibration.Ihrc, 5000, 2000000));

        Assert.Equal(new byte[] { (byte)'E', 0, 0 }, session.Output());
        Assert.Equal(0, loop.Trim);
        AssertLeftSafe(session);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public void An_unknown_kind_is_an_error(int kind)
    {
        var loop = new FakeCalibrationLoop(Calibration.Ihrc, trim => Ihrc(trim, 2000000));
        var session = WithLoop(loop, out var ic);

        session.Command('C', Payload(kind, 5000, 2000000));

        Assert.Equal(new byte[] { (byte)'E', 0, 0 }, session.Output());
        Assert.Equal(0.0, ic.RunningVdd);   // never powered
    }

    [Fact]
    public void A_voltage_above_the_limit_is_an_error_and_nothing_is_powered()
    {
        var loop = new FakeCalibrationLoop(Calibration.Ihrc, trim => Ihrc(trim, 2000000));
        var session = WithLoop(loop, out var ic);

        session.Command('C', Payload(Calibration.Ihrc, 6500, 2000000));

        Assert.Equal(new byte[] { (byte)'E', 0, 0 }, session.Output());
        Assert.Equal(0.0, ic.RunningVdd);
        AssertLeftSafe(session);
    }

    [Fact]
    public void A_payload_too_short_is_an_error()
    {
        var session = WithLoop(null, out _);

        session.Command('C', 1, 0, 0, 0);

        Assert.Equal(new byte[] { (byte)'E', 0, 0 }, session.Output());
    }

    [Theory]
    [InlineData(Calibration.Ihrc, 2000000)]
    [InlineData(Calibration.Ihrc, 8000000)]
    [InlineData(Calibration.Ilrc, 55000)]
    public void A_calibration_fits_easypdkprogs_10_s(int kind, int frequency)
    {
        var loop = kind == Calibration.Ihrc
            ? new FakeCalibrationLoop(kind, trim => Ihrc(trim, frequency))
            : new FakeCalibrationLoop(kind, IlrcClock);
        var session = WithLoop(loop, out _);
        var before = session.Board.Nanoseconds;

        session.Command('C', Payload(kind, 5000, frequency));

        Calibrated(session);
        Assert.InRange((session.Board.Nanoseconds - before) / 1e9, 0, 8);
    }

    [Fact]
    public void A_whole_flash_with_calibration_as_easypdkprog_runs_it()
    {
        // write, verify, then 'C', then the program written again with the result in place of the loop
        var loop = new FakeCalibrationLoop(Calibration.Ihrc, trim => Ihrc(trim, 2000000));
        var session = WithLoop(loop, out var ic);
        var image = new byte[2 * 16];
        Array.Fill(image, (byte)0x00);
        foreach (var frame in EasyPdkProg.SetBuffer(image))
        {
            session.Command('S', frame);
        }

        session.Command('W', EasyPdkProg.Write(count: 16));
        session.Command('V', EasyPdkProg.Verify(count: 16));
        session.Command('C', Payload(Calibration.Ihrc, 5000, 2000000));

        var answers = session.Answers();
        Assert.Equal('A', answers[^1].Type);
        Assert.Equal(8, answers[^1].Payload.Length);
        Assert.Equal(1, ic.BlocksWritten > 0 ? 1 : 0);
        Assert.InRange(ic.RunningVdd, 4.9, 5.0);
    }
}
