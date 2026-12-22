// PdkSharp. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.

using PdkSharp;
using static PdkSharp.Tests.Checks;

namespace PdkSharp.Tests;

/// <summary>
/// The IC kinds past the PFS154 and the PMS150C, each with easypdkprog's numbers for it (<see cref="IcData"/>) and a fake
/// IC in the socket: FLASH_2 (the PFS172: its own read and erase commands, a 17-bit answer, the address before the words,
/// VPP at 0 V for its operations), FLASH_1 with 15-bit words (the PFS173, 3K of them), OTP2_2 (the PMS171B: its keys
/// 0x5A5A5A5x on PA4) and OTP2_1's read (the PMS133: 1 word a frame, 15-bit words). Nothing in the engine is the core's
/// width: the PC's numbers in each command make each.
/// </summary>
public sealed class IcKindTests
{
    // ---- FLASH_2: the PFS172 ----

    private static Session WithPfs172(out FakePadauk ic, ushort id = 0xCA6)
    {
        ic = new FakePadauk(id, 0x800, 14, 13, kind: 2);
        return new Session(ic: ic);
    }

    [Fact]
    public void R_reads_a_PFS172_with_its_read_key_and_17_bit_answer_at_VPP_0_V()
    {
        var pfs172 = IcData.Pfs172;
        var session = WithPfs172(out var ic);
        ic.Memory[0x123] = 0x2A55;

        session.Command('R', pfs172.Read());

        Assert.Equal(pfs172.Id, Result(session.Answer()));
        Assert.Equal([0xC], ic.Commands);   // 0xA5A5A5AC
        var words = Engine.Buffer.Slice(0, 2 * pfs172.CodeWords).ToArray();
        Assert.All(Enumerable.Range(0, pfs172.CodeWords), a => Assert.Equal(ic.Memory[a], BitConverter.ToUInt16(words, 2 * a)));
        var (vdd, vpp) = Assert.Single(ic.Entries);
        Assert.InRange(vdd, 1.5, 2.5);   // as VDD came up past 1.5 V, at the regulation's first step
        Assert.InRange(vpp, 5.4, 5.5);
        // the read at VPP 0 V with VDD up: VPP's 0 before the leave, the +15 V on until the end
        var events = session.Board.Events;
        Assert.Equal(["on", "VPP", "VDD", "VPP 0", "VDD 0", "VPP 0", "off"], Collapsed(events));
        Assert.Equal(1, events.Count(e => e == "boost off"));
        AssertLeftSafe(session);
    }

    [Fact]
    public void W_writes_a_PFS172_in_blocks_of_its_address_then_4_words_with_4_clocks_of_40_us()
    {
        var pfs172 = IcData.Pfs172;
        var session = WithPfs172(out var ic);
        var image = pfs172.Image(300, seed: 11);
        Load(session, image);

        session.Command('W', pfs172.Write(count: 300));
        session.Command('V', pfs172.Verify(count: 300));

        Assert.All(session.Answers(), answer => Assert.Equal(pfs172.Id, Result(answer)));
        Assert.All(Enumerable.Range(0, 300), a => Assert.Equal(BitConverter.ToUInt16(image, 2 * a) & 0x3FFF, ic.Memory[a]));
        Assert.All(ic.Memory[300..ic.FactoryStart], word => Assert.Equal(0x3FFF, word));
        Assert.Equal(75, ic.BlocksWritten);
        Assert.Equal(75 * 4, ic.WritePulses.Count);
        Assert.All(ic.WritePulses, pulse => Assert.InRange(pulse, 40, 41));
        Assert.Empty(ic.Problems);
        Assert.Equal([7, 0xC], ic.Commands);
        Assert.InRange(session.Board.Analog.Highest[(int)Supply.Vdd], 5.2, 5.3 + 0.005);   // never above 5.3 V
        Assert.InRange(session.Board.Analog.Highest[(int)Supply.Vpp], 5.4, 5.5 + 0.005);   // the entry's 5.5 V only
        AssertLeftSafe(session);
    }

    [Fact]
    public void E_erases_a_PFS172_with_its_key_and_14_clocks_of_40_ms_and_then_waits_100_ms()
    {
        var pfs172 = IcData.Pfs172;
        var session = WithPfs172(out var ic);
        ic.Memory[0x100] = 0x0000;
        var before = session.Board.Nanoseconds;

        session.Command('E', pfs172.Erase());

        Assert.Equal(pfs172.Id, Result(session.Answer()));
        Assert.Equal([5], ic.Commands);   // 0xA5A5A5A5
        Assert.Equal(1, ic.Erasures);
        Assert.Equal(0x3FFF, ic.Memory[0x100]);
        Assert.Equal(0x0200, ic.Memory[ic.FactoryStart]);
        Assert.Equal(14, ic.ErasePulses.Count);
        Assert.All(ic.ErasePulses, pulse => Assert.InRange(pulse, 40000, 40100));
        Assert.Empty(ic.Problems);
        Assert.InRange((session.Board.Nanoseconds - before) / 1e6, 14 * 40 + 100, 2000);
        AssertLeftSafe(session);
    }

    [Fact]
    public void Z_on_a_PFS172_is_blank_until_a_word_is_not()
    {
        var pfs172 = IcData.Pfs172;
        var session = WithPfs172(out var ic);

        session.Command('Z', pfs172.BlankCheck());
        ic.Memory[0x456] = 0x1234;
        session.Command('Z', pfs172.BlankCheck());

        var answers = session.Answers();
        Assert.Equal(pfs172.Id, Result(answers[0]));
        Assert.Equal(Protocol.ErrorNotBlank, Result(answers[1]));
        AssertLeftSafe(session);
    }

    [Theory]
    [InlineData('R')]
    [InlineData('W')]
    [InlineData('E')]
    public void Another_IC_where_a_PFS172_should_be_is_the_error_wrong_IC_and_nothing_is_written(char command)
    {
        var pfs172 = IcData.Pfs172;
        var session = WithPfs172(out var ic, id: 0xAA1);   // a PFS154's id, in a FLASH_2 IC
        ic.Memory[0] = 0x0000;
        Load(session, pfs172.Image(8, seed: 12));

        session.Command(command, command switch { 'R' => pfs172.Read(), 'W' => pfs172.Write(count: 8), _ => pfs172.Erase() });

        Assert.Equal(Protocol.ErrorWrongIc, Result(session.Answer()));
        Assert.Equal((0, 0, 0x0000), (ic.BlocksWritten, ic.Erasures, ic.Memory[0]));
        AssertLeftSafe(session);
    }

    // ---- FLASH_1 with 15-bit words: the PFS173 ----

    private static Session WithPfs173(out FakePadauk ic)
    {
        ic = new FakePadauk(0xEA2, 0xC00, 15, 13);
        return new Session(ic: ic);
    }

    [Fact]
    public void R_reads_a_PFS173s_3K_words_of_15_bits()
    {
        var pfs173 = IcData.Pfs173;
        var session = WithPfs173(out var ic);
        ic.Memory[0xA00] = 0x5AA5;

        session.Command('R', pfs173.Read());

        Assert.Equal(pfs173.Id, Result(session.Answer()));
        var words = Engine.Buffer.Slice(0, 2 * pfs173.CodeWords).ToArray();
        Assert.All(Enumerable.Range(0, pfs173.CodeWords), a => Assert.Equal(ic.Memory[a], BitConverter.ToUInt16(words, 2 * a)));
        Assert.Equal((0x7FFF, 0x5AA5, 0x0200), (BitConverter.ToUInt16(words, 0), BitConverter.ToUInt16(words, 2 * 0xA00),
            BitConverter.ToUInt16(words, 2 * 0xBE0)));
        AssertLeftSafe(session);
    }

    [Fact]
    public void A_whole_PFS173_write_erases_writes_15_bit_words_and_verifies_them_never_above_9_V()
    {
        var pfs173 = IcData.Pfs173;
        var session = WithPfs173(out var ic);
        ic.Memory[7] = 0x0000;
        var image = pfs173.Image(400, seed: 13);
        image[2 * 5 + 1] |= 0x40;   // bit 14 of word 5: a 15-bit word's own

        session.Command('E', pfs173.Erase());
        session.Command('Z', pfs173.BlankCheck());
        Assert.All(session.Answers(), answer => Assert.Equal(pfs173.Id, Result(answer)));
        Load(session, image);
        session.Command('W', pfs173.Write(count: 400));
        session.Command('V', pfs173.Verify(count: 400));

        Assert.All(session.Answers(), answer => Assert.Equal(pfs173.Id, Result(answer)));
        Assert.All(Enumerable.Range(0, 400), a => Assert.Equal(BitConverter.ToUInt16(image, 2 * a) & 0x7FFF, ic.Memory[a]));
        Assert.Equal(0x4000, ic.Memory[5] & 0x4000);
        Assert.Equal(100, ic.BlocksWritten);
        Assert.Equal(100 * 8, ic.WritePulses.Count);
        Assert.All(ic.WritePulses, pulse => Assert.InRange(pulse, 15, 16));
        Assert.Equal(4, ic.ErasePulses.Count);
        Assert.All(ic.ErasePulses, pulse => Assert.InRange(pulse, 5000, 5100));
        Assert.Empty(ic.Problems);
        Assert.Equal([3, 6, 7, 6], ic.Commands);
        // the write entered at its own command pair, 2.5 V and 6.5 V
        Assert.InRange(ic.Entries[2].Vpp, 6.4, 6.5);
        Assert.InRange(session.Board.Analog.Highest[(int)Supply.Vpp], 8.9, 9.0 + 0.005);   // never above 9.0 V
        Assert.InRange(session.Board.Analog.Highest[(int)Supply.Vdd], 5.7, 5.8 + 0.005);
        AssertLeftSafe(session);
    }

    [Fact]
    public void Z_on_a_PFS173_wants_15_bit_blank_words_outside_its_factory_area()
    {
        var pfs173 = IcData.Pfs173;
        var session = WithPfs173(out var ic);

        session.Command('Z', pfs173.BlankCheck());   // 0xBE0-0xBEF hold the factory's values: left out
        ic.Memory[0x300] = 0x3FFF;                   // a 14-bit chip's blank word: not blank in 15 bits
        session.Command('Z', pfs173.BlankCheck());

        var answers = session.Answers();
        Assert.Equal(pfs173.Id, Result(answers[0]));
        Assert.Equal(Protocol.ErrorNotBlank, Result(answers[1]));
    }

    [Fact]
    public void V_on_a_PFS173_compares_all_15_bits()
    {
        var pfs173 = IcData.Pfs173;
        var session = WithPfs173(out var ic);
        var image = new byte[2 * 8];
        Array.Fill(image, (byte)0xFF);
        image[2 * 3] = 0x34;
        image[2 * 3 + 1] = 0x52;   // 0x5234: bit 14 set
        Load(session, image);
        session.Command('W', pfs173.Write(count: 8));
        session.Command('V', pfs173.Verify(count: 8));
        Assert.All(session.Answers(), answer => Assert.Equal(pfs173.Id, Result(answer)));

        ic.Memory[3] &= 0x3FFF;   // only bit 14 differs
        session.Command('V', pfs173.Verify(count: 8));

        Assert.Equal(Protocol.ErrorVerify, Result(session.Answer()));
    }

    // ---- OTP2_2: the PMS171B ----

    private static Session WithPms171b(out FakeOtp ic, int id = 0xD36)
    {
        ic = new FakeOtp(id, 0x600, 14, 12, kind: 0x22);
        return new Session(ic: ic);
    }

    [Fact]
    public void P_finds_a_PMS171B_as_OTP2_2_its_id_4_bits_up_without_writing()
    {
        var session = WithPms171b(out var ic);

        session.Command('P');

        var payload = session.Answer().Payload;
        Assert.Equal(0x22u, BitConverter.ToUInt32(payload, 12));
        // 2 x 16 + 12 bits read of its 2 x 14 + 12: easypdkprog finds the id 4 bits up for 14-bit words
        Assert.Equal(0xD36u, (BitConverter.ToUInt32(payload, 0) >> 4) & 0xFFF);
        Assert.Empty(ic.Writes);
        Assert.Equal([7], ic.Commands);   // only OTP2_2's try reached it: OTP1_2's key is not its own
        AssertLeftSafe(session);
    }

    [Fact]
    public void R_reads_a_PMS171B_after_its_id_from_an_aborted_write_frame_keys_5A5A5A5x_on_PA4()
    {
        var pms171b = IcData.Pms171b;
        var session = WithPms171b(out var ic);
        ic.Memory[0x2AB] = 0x1357;

        session.Command('R', pms171b.Read());

        Assert.Equal(pms171b.Id, Result(session.Answer()));
        Assert.Equal([7, 6], ic.Commands);   // 0x5A5A5A57 (the id), 0x5A5A5A56 (the read)
        var words = Engine.Buffer.Slice(0, 2 * pms171b.CodeWords).ToArray();
        Assert.All(Enumerable.Range(0, pms171b.CodeWords), a => Assert.Equal(ic.Memory[a], BitConverter.ToUInt16(words, 2 * a)));
        Assert.All(ic.Entries, entry => Assert.InRange(entry.Vpp, 4.9, 5.0));
        Assert.Empty(ic.Writes);
        AssertLeftSafe(session);
    }

    [Fact]
    public void One_write_puts_a_program_in_a_PMS171B_two_words_a_frame_8_PA4_pulses_of_30_us_and_verify_agrees()
    {
        var pms171b = IcData.Pms171b;
        var session = WithPms171b(out var ic);
        var image = pms171b.Image(40, seed: 14);
        Load(session, image);

        session.Command('W', pms171b.Write(count: 40));
        session.Command('V', pms171b.Verify(count: 40));

        Assert.All(session.Answers(), answer => Assert.Equal(pms171b.Id, Result(answer)));
        Assert.All(Enumerable.Range(0, 40), a => Assert.Equal(BitConverter.ToUInt16(image, 2 * a) & 0x3FFF, ic.Memory[a]));
        Assert.Equal(20, ic.Writes.Count);
        Assert.All(ic.Writes, write => Assert.InRange(write.Vpp, 10.4, 10.5 + 0.005));
        Assert.All(ic.Writes, write => Assert.InRange(write.Vdd, 5.7, 5.8 + 0.005));
        Assert.All(ic.Writes, write => Assert.InRange(write.Microseconds, 480, 490));   // 8 x (30 + 30) us
        Assert.Empty(ic.Problems);
        Assert.Equal([7, 7, 7, 6], ic.Commands);   // the write's id check, the write; the verify's id check, the read
        AssertLeftSafe(session);
    }

    [Fact]
    public void E_on_a_PMS171B_is_refused_with_nothing_powered()
    {
        var session = WithPms171b(out var ic);

        session.Command('E', IcData.Pms171b.Erase());

        Assert.Equal(Protocol.ErrorUnknown, Result(session.Answer()));
        Assert.Empty(ic.Entries);
        Assert.Empty(session.Board.Events);
    }

    // ---- OTP2_1's read: the PMS133 ----

    [Fact]
    public void R_reads_a_PMS133_one_word_a_frame_its_15_bit_words()
    {
        var pms133 = IcData.Pms133;
        var ic = new FakeOtp(0xC19, 0x1000, 15, 12, kind: 0x21);
        var session = new Session(ic: ic);
        ic.Memory[0x123] = 0x4ABC;
        ic.Memory[0xF00] = 0x0001;

        session.Command('R', pms133.Read());

        Assert.Equal(pms133.Id, Result(session.Answer()));
        Assert.Equal([7, 6], ic.Commands);   // the id: 0x5A5A5A57, then 15 + 12 bits; then the read
        var words = Engine.Buffer.Slice(0, 2 * pms133.CodeWords).ToArray();
        Assert.All(Enumerable.Range(0, pms133.CodeWords), a => Assert.Equal(ic.Memory[a], BitConverter.ToUInt16(words, 2 * a)));
        Assert.Equal(0x7FFF, BitConverter.ToUInt16(words, 0));
        AssertLeftSafe(session);
    }

    [Fact]
    public void Another_IC_where_a_PMS133_should_be_is_the_error_wrong_IC()
    {
        var session = new Session(ic: new FakeOtp(0xC19, 0x1000, 15, 12, kind: 0x21));

        session.Command('R', IcData.Pms133.Read(id: 0xD36));

        Assert.Equal(Protocol.ErrorWrongIc, Result(session.Answer()));
        AssertLeftSafe(session);
    }
}
