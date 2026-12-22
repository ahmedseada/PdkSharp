// PdkSharp. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.

using PdkSharp;
using static PdkSharp.Tests.Checks;

namespace PdkSharp.Tests;

/// <summary>
/// The PMS150G's write VDD (ChipSharp's own Easy PDK client writes the chip at VDD 6.5 V, VPP 6.5 V: its
/// targets/chip/pms150g.json): a 'W' whose payload names the PMS150G (<see cref="Padauk.IsPms150g"/>: id 0x639, OTP1_2,
/// 13-bit words) may set the write's VDD up to <see cref="Padauk.Pms150gVddMillivolts"/> (6.6 V), and only after the chip
/// in the socket has answered with that id at the command's own voltages; every other request, of this chip or another,
/// keeps the board's 6.0 V. 'O' with the PMS150G's id as a third u32 gets the same 6.6 V for the meter check. The power
/// order and everything off after each command are as for every chip. On the classic ESP32's analog stage (VDD: the DAC's
/// 3.3 V times 2, 6.6 V at its top step) with a write-once PMS150G in the socket (<see cref="FakeOtp"/>, its writes
/// executing only at VDD and VPP 6.0 V or more).
/// </summary>
public sealed class Pms150gTests
{
    // one ADC step on the stage's side: 3.3 V / 4096 times the divider's 6, about 4.8 mV
    private const double SenseStepVolts = 3.3 / 4096 * 6;

    private static readonly IcData Pms150g = IcData.Pms150g;

    private static Session WithPms150g(out FakeOtp ic, int id = 0x639)
    {
        ic = new FakeOtp(id) { WriteVppAtLeast = 6.0, WriteVddAtLeast = 6.0 };
        return new Session(ic: ic);
    }

    // a PMS150G write payload whose operation's VDD is vdd (volts); the command pair stays 3.5 V / 6.5 V
    private static IcData WriteAt(double vdd) => Pms150g with { WriteVoltages = (3.5, 6.5, vdd, 6.5) };

    // a PMS150G read (blank check, verify) payload whose operation's VDD is vdd (volts)
    private static IcData ReadAt(double vdd) => Pms150g with { ReadVoltages = (2.5, 5.5, vdd, 2.0) };

    [Fact]
    public void Only_the_PMS150Gs_id_OTP1_2_and_13_bit_words_name_the_PMS150G()
    {
        Assert.Equal(0x639, Padauk.Pms150gId);
        Assert.Equal(6600, Padauk.Pms150gVddMillivolts);
        Assert.True(Padauk.IsPms150g(0x639, 0x12, 13));
        Assert.False(Padauk.IsPms150g(0xA16, 0x12, 13));   // the PMS150C
        Assert.False(Padauk.IsPms150g(0x639, 0x22, 13));   // OTP2_2
        Assert.False(Padauk.IsPms150g(0x639, 0x21, 13));   // OTP2_1
        Assert.False(Padauk.IsPms150g(0x639, 0xF1, 13));   // a flash kind
        Assert.False(Padauk.IsPms150g(0x639, 0x12, 14));   // 14-bit words
        Assert.False(Padauk.IsPms150g(0x639, 0x12, 15));
    }

    [Fact]
    public void A_PMS150G_write_at_VDD_6_5_V_is_written_verified_and_never_above_6_5_V()
    {
        var session = WithPms150g(out var ic);
        var image = Pms150g.Image(40, seed: 150);
        Load(session, image);

        session.Command('W', Pms150g.Write(count: 40));
        session.Command('V', Pms150g.Verify(count: 40));

        var answers = session.Answers();
        Assert.Equal(Pms150g.Id, Result(answers[0]));
        Assert.Equal(Pms150g.Id, Result(answers[1]));
        Assert.All(Enumerable.Range(0, 40), a => Assert.Equal(BitConverter.ToUInt16(image, 2 * a) & 0x1FFF, ic.Memory[a]));
        Assert.All(ic.Memory[40..ic.FactoryStart], word => Assert.Equal(0x1FFF, word));
        Assert.Equal(20, ic.Writes.Count);   // 2 words a block, each written once
        Assert.All(ic.Writes, write => Assert.InRange(write.Vdd, 6.4, 6.5 + SenseStepVolts));
        Assert.All(ic.Writes, write => Assert.InRange(write.Vpp, 6.4, 6.5 + SenseStepVolts));
        Assert.Empty(ic.Problems);
        Assert.InRange(session.Board.Analog.Highest[(int)Supply.Vdd], 6.4, 6.5 + SenseStepVolts);
        Assert.InRange(ic.HighestWriteVdd, 6.4, 6.5 + SenseStepVolts);
        AssertLeftSafe(session);
    }

    [Fact]
    public void A_PMS150G_write_above_6_6_V_is_refused_with_the_supplies_off_and_no_write_pulse()
    {
        var session = WithPms150g(out var ic);
        Load(session, Pms150g.Image(8, seed: 151));

        session.Command('W', WriteAt(6.7).Write(count: 8));

        Assert.Equal(Protocol.ErrorOperationVoltages, Result(session.Answer()));   // 0xFFFD
        Assert.Empty(ic.Writes);
        Assert.Empty(ic.Problems);
        Assert.Equal(0, ic.WritePulses);
        Assert.All(ic.Memory[..ic.FactoryStart], word => Assert.Equal(0x1FFF, word));
        // the id check's command pair only: VDD never past its 3.5 V
        Assert.InRange(session.Board.Analog.Highest[(int)Supply.Vdd], 0, 3.5 + SenseStepVolts);
        AssertLeftSafe(session);
    }

    [Fact]
    public void A_PMS150G_write_at_exactly_6_6_V_is_allowed_and_one_just_above_is_not()
    {
        var allowed = WithPms150g(out _);
        Load(allowed, Pms150g.Image(2, seed: 152));
        allowed.Command('W', WriteAt(6.6).Write(count: 2));
        Assert.Equal(Pms150g.Id, Result(allowed.Answer()));
        Assert.InRange(allowed.Board.Analog.Highest[(int)Supply.Vdd], 6.5, 6.6 + SenseStepVolts);

        var refused = WithPms150g(out var ic);
        Load(refused, Pms150g.Image(2, seed: 152));
        refused.Command('W', WriteAt(6.601).Write(count: 2));
        Assert.Equal(Protocol.ErrorOperationVoltages, Result(refused.Answer()));
        Assert.Empty(ic.Writes);
        AssertLeftSafe(refused);
    }

    [Fact]
    public void A_PMS150C_write_at_6_1_V_keeps_the_boards_6_0_V_limit()
    {
        var pms150c = Pms150g with { Id = 0xA16, ExcludeStart = 0x3F6, WriteVoltages = (4.3, 8.0, 6.1, 10.5) };
        var session = new Session(ic: new FakeOtp(0xA16));
        Load(session, pms150c.Image(8, seed: 153));

        session.Command('W', pms150c.Write(count: 8));

        Assert.Equal(Protocol.ErrorOperationVoltages, Result(session.Answer()));
        Assert.InRange(session.Board.Analog.Highest[(int)Supply.Vdd], 0, 4.3 + SenseStepVolts);
        AssertLeftSafe(session);
    }

    [Fact]
    public void A_PMS150G_payload_with_another_chip_in_the_socket_is_refused_before_VDD_passes_the_command_pairs()
    {
        // a PMS150C in the socket, the payload names the PMS150G: its id is checked at the command's 3.5 V / 6.5 V, never
        // at the write's 6.5 V VDD
        var session = WithPms150g(out var ic, id: 0xA16);
        Load(session, Pms150g.Image(8, seed: 154));

        session.Command('W', Pms150g.Write(count: 8));

        Assert.Equal(Protocol.ErrorWrongIc, Result(session.Answer()));   // 0xFFFC
        Assert.Empty(ic.Writes);
        Assert.Equal(0, ic.WritePulses);
        var (vdd, vpp) = Assert.Single(ic.Entries);   // the id check's entry alone
        Assert.InRange(vpp, 6.4, 6.5 + SenseStepVolts);
        Assert.InRange(vdd, 1.5, 3.5 + SenseStepVolts);
        // never past the command's 3.5 V, and well inside its 108 % cap
        Assert.InRange(session.Board.Analog.Highest[(int)Supply.Vdd], 0, 3.5 + SenseStepVolts);
        Assert.InRange(session.Board.Analog.Highest[(int)Supply.Vdd], 0, 3.5 * 1.08);
        AssertLeftSafe(session);
    }

    [Fact]
    public void The_PMS150Gs_reads_blank_checks_verifies_and_calibration_keep_6_0_V()
    {
        var read = WithPms150g(out _);
        read.Command('R', ReadAt(6.1).Read());
        Assert.Equal(Protocol.ErrorOperationVoltages, Result(read.Answer()));
        Assert.InRange(read.Board.Analog.Highest[(int)Supply.Vdd], 0, 2.5 + SenseStepVolts);
        AssertLeftSafe(read);

        var blank = WithPms150g(out _);
        blank.Command('Z', ReadAt(6.1).BlankCheck());
        Assert.Equal(Protocol.ErrorOperationVoltages, Result(blank.Answer()));
        Assert.InRange(blank.Board.Analog.Highest[(int)Supply.Vdd], 0, 2.5 + SenseStepVolts);
        AssertLeftSafe(blank);

        var verify = WithPms150g(out _);
        verify.Command('V', ReadAt(6.1).Verify(count: 8));
        Assert.Equal(Protocol.ErrorOperationVoltages, Result(verify.Answer()));
        Assert.InRange(verify.Board.Analog.Highest[(int)Supply.Vdd], 0, 2.5 + SenseStepVolts);
        AssertLeftSafe(verify);

        // 'C' at 6.1 V: an error frame, VDD never set
        var calibrate = WithPms150g(out _);
        calibrate.Command('C', [.. BitConverter.GetBytes(1u), .. BitConverter.GetBytes(6100u), .. BitConverter.GetBytes(2000000u),
            .. BitConverter.GetBytes(7u)]);
        Assert.Equal(new byte[] { (byte)'E', 0, 0 }, calibrate.Output());
        Assert.InRange(calibrate.Board.Analog.Highest[(int)Supply.Vdd], 0, 0.01);
        AssertLeftSafe(calibrate);
    }

    [Fact]
    public void The_PMS150Gs_reads_at_its_own_voltages_answer_its_id()
    {
        var session = WithPms150g(out var ic);
        ic.Memory[0x123] = 0x0A55;

        session.Command('R', Pms150g.Read());
        session.Command('Z', Pms150g.BlankCheck());

        var answers = session.Answers();
        Assert.Equal(Pms150g.Id, Result(answers[0]));
        Assert.Equal(0x0A55, BitConverter.ToUInt16(Engine.Buffer.Slice(2 * 0x123, 2)));
        Assert.Equal(Protocol.ErrorNotBlank, Result(answers[1]));   // the word set above
        Assert.InRange(session.Board.Analog.Highest[(int)Supply.Vdd], 0, 2.5 + SenseStepVolts);
        AssertLeftSafe(session);
    }

    [Fact]
    public void O_with_the_PMS150Gs_id_reaches_6_5_V_and_without_it_or_with_another_id_is_refused()
    {
        // 'O' with the PMS150G's id as its third u32: VDD up to 6.6 V
        var named = new Session();
        named.Command('O', [.. BitConverter.GetBytes(6500u), .. BitConverter.GetBytes(6500u), .. BitConverter.GetBytes(0x639u)]);
        Assert.Equal(new byte[] { (byte)'A', 0, 0 }, named.Output());
        Assert.InRange(named.Board.Analog.TrueVolts(Supply.Vdd), 6.4, 6.5 + SenseStepVolts);
        Assert.InRange(named.Board.Analog.Highest[(int)Supply.Vdd], 0, 6.5 + SenseStepVolts);
        Assert.True(Supplies.On);

        // without it: the board's 6.0 V, refused before anything moves
        var plain = new Session();
        plain.SetVoltages(6500, 6500);
        AssertOffWithError(plain);
        Assert.InRange(plain.Board.Analog.Highest[(int)Supply.Vdd], 0, 0.01);
        Assert.DoesNotContain("boost on", plain.Board.Events);

        // another id (the PMS150C's) changes nothing
        var other = new Session();
        other.Command('O', [.. BitConverter.GetBytes(6500u), .. BitConverter.GetBytes(6500u), .. BitConverter.GetBytes(0xA16u)]);
        AssertOffWithError(other);
        Assert.InRange(other.Board.Analog.Highest[(int)Supply.Vdd], 0, 0.01);

        // the PMS150G's id, but above its 6.6 V
        var above = new Session();
        above.Command('O', [.. BitConverter.GetBytes(6700u), .. BitConverter.GetBytes(6500u), .. BitConverter.GetBytes(0x639u)]);
        AssertOffWithError(above);
        Assert.InRange(above.Board.Analog.Highest[(int)Supply.Vdd], 0, 0.01);

        // 8 bytes as before: below 6.0 V still set
        var old = new Session();
        old.SetVoltages(5800, 6500);
        Assert.Equal(new byte[] { (byte)'A', 0, 0 }, old.Output());
    }

    [Fact]
    public void The_PMS150Gs_write_powers_VPP_before_VDD_and_VDD_off_before_VPP()
    {
        var session = WithPms150g(out var ic);
        Load(session, Pms150g.Image(4, seed: 155));
        session.Board.Events.Clear();

        session.Command('W', Pms150g.Write(count: 4));

        Assert.Equal(Pms150g.Id, Result(session.Answer()));
        // the id check's entry and leave, then the write's entry (VPP, VDD), its operation's VDD up to 6.5 V, VPP's, and
        // the leave: VDD off, VPP off, the +15 V off
        var events = Collapsed(session.Board.Events);
        Assert.True(events.SequenceEqual(["on", "VPP", "VDD", "VDD 0", "VPP 0", "off", "on", "VPP", "VDD", "VPP", "VDD 0", "VPP 0", "off"]),
            string.Join(", ", events));
        Assert.All(ic.Entries, entry => Assert.True(entry.Vpp >= entry.Vdd + 2.0, $"entered at VDD {entry.Vdd}, VPP {entry.Vpp}"));
        Assert.Equal(2, ic.Entries.Count);
        AssertLeftSafe(session);
    }

    [Fact]
    public void Supplies_Set_takes_the_limit_it_is_given_and_refuses_above_it_without_a_step()
    {
        var session = new Session();
        var board = new FakeBoard(session.Board);

        Assert.True(Supplies.Set(ref board, Supply.Vdd, 6500, Padauk.Pms150gVddMillivolts));
        Assert.InRange(session.Board.Analog.TrueVolts(Supply.Vdd), 6.4, 6.5 + SenseStepVolts);
        Supplies.Off(ref board);
        session.Board.Analog.Moves.Clear();

        Assert.False(Supplies.Set(ref board, Supply.Vdd, 6500, 6000));
        Assert.Empty(session.Board.Analog.Moves);   // refused before any step
        Assert.False(Supplies.Set(ref board, Supply.Vdd, 6500));   // the board's own limit, 6.0 V
        Assert.Empty(session.Board.Analog.Moves);
        Assert.True(Supplies.Set(ref board, Supply.Vdd, 5800));
        Assert.NotEmpty(session.Board.Analog.Moves);
        Supplies.Off(ref board);
    }

    [Fact]
    public void On_an_RP2_whose_VDD_stage_tops_out_at_6_33_V_a_PMS150G_write_fails_before_its_first_pulse()
    {
        // the RP2 boards' stage (Rp2BoardTests): 4096 steps, VDD's full scale 6328 mV, two RC poles of 0.47 ms
        var ic = new FakeOtp(0x639) { WriteVppAtLeast = 6.0, WriteVddAtLeast = 6.0 };
        var session = new Session(analog =>
        {
            analog.Steps = 4096;
            analog.DacFullScaleVolts = 1.0;
            analog.VddGain = 6.328;
            analog.VppGain = 12.469;
            analog.LagMicroseconds = 470;
            analog.Poles = 2;
            analog.TrackDelays = true;
        }, ic, board =>
        {
            board.HardwareMinor = 2;
            board.VddFullScaleMillivolts = 6328;
            board.VppFullScaleMillivolts = 12469;
            board.SettleMicroseconds = 5000;
            board.SenseToleranceMillivolts = 15;
        });
        Load(session, Pms150g.Image(4, seed: 156));

        session.Command('W', Pms150g.Write(count: 4));

        Assert.Equal(Protocol.ErrorOperationVoltages, Result(session.Answer()));   // 6.5 V not reached
        Assert.Empty(ic.Writes);
        Assert.Equal(0, ic.WritePulses);
        Assert.All(ic.Memory[..ic.FactoryStart], word => Assert.Equal(0x1FFF, word));
        Assert.InRange(session.Board.Analog.Highest[(int)Supply.Vdd], 0, 6.5);
        AssertLeftSafe(session);
    }

    private static void AssertOffWithError(Session session)
    {
        Assert.Equal(new byte[] { (byte)'E', 0, 0 }, session.Output());
        Assert.Equal([0, 0], session.Board.Analog.Step);
        Assert.False(Supplies.On);
    }
}
