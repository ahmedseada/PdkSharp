// Padauk programmer. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.

using PadaukProgrammer;
using Xunit.Abstractions;

namespace PadaukProgrammer.Tests;

/// <summary>
/// Step 3: 'P', 'R', 'Z', 'E', 'W', 'V' on a PFS154 in the socket (<see cref="FakePadauk"/>), with the payloads
/// easypdkprog sends (<see cref="EasyPdkProg"/>): the IC's answers, its memory after each command, the error codes,
/// the timings, and that the programmer never drives the data line while the IC does and leaves everything off.
/// </summary>
public sealed class PadaukTests(ITestOutputHelper output)
{
    private static Session WithPfs154(out FakePadauk ic, Action<AnalogStage>? analog = null, int id = EasyPdkProg.Pfs154Id)
    {
        ic = new FakePadauk(id);
        return new Session(analog, ic);
    }

    private static ushort Result((char Type, byte[] Payload) answer)
    {
        Assert.Equal('A', answer.Type);
        Assert.Equal(2, answer.Payload.Length);
        return BitConverter.ToUInt16(answer.Payload);
    }

    // after every IC command: the supplies off, every line released, the interrupts back on, the LEDs off, no contention
    private static void AssertLeftSafe(Session session)
    {
        Assert.False(Supplies.On);
        Assert.Equal([0, 0], session.Board.Analog.Step);
        Assert.True(session.Board.Lines.Idle, "a target line is still an output");
        Assert.Equal(0, session.Board.InterruptsOffDepth);
        Assert.Equal(0, session.Board.Leds);
        Assert.Empty(session.Board.Lines.Contentions);
    }

    private static byte[] Image(int words, int seed)
    {
        // a program of `words` 14-bit words, then blank
        var random = new Random(seed);
        var image = new byte[2 * words];
        for (var w = 0; w < words; w++)
        {
            var value = (ushort)random.Next(0, 0x4000);
            image[2 * w] = (byte)value;
            image[2 * w + 1] = (byte)(value >> 8);
        }

        return image;
    }

    private static void Load(Session session, byte[] image)
    {
        foreach (var frame in EasyPdkProg.SetBuffer(image))
        {
            session.Command('S', frame);
        }

        Assert.All(session.Answers(), answer => Assert.Equal('A', answer.Type));
    }

    [Fact]
    public void P_with_an_empty_socket_finds_nothing()
    {
        var session = new Session();

        session.Command('P');

        var payload = session.Answer().Payload;
        Assert.Equal(16, payload.Length);
        Assert.Equal(0u, BitConverter.ToUInt32(payload, 0));   // easypdkprog: "Nothing found."
        Assert.Equal(4500u, BitConverter.ToUInt32(payload, 4));
        Assert.Equal(2000u, BitConverter.ToUInt32(payload, 8));
        Assert.Equal(0u, BitConverter.ToUInt32(payload, 12));
        AssertLeftSafe(session);
    }

    [Fact]
    public void P_finds_a_PFS154_by_its_id_at_the_probe_voltages()
    {
        var session = WithPfs154(out var ic);

        session.Command('P');

        var payload = session.Answer().Payload;
        var response = BitConverter.ToUInt32(payload, 0);
        Assert.Equal(0x1AA1u, response);                 // 3 bits not driven, a 1, then the 12-bit id
        Assert.Equal(0xAA1u, response & 0xFFF);          // what easypdkprog looks the IC up by
        Assert.Equal(0xF0u, BitConverter.ToUInt32(payload, 12));
        var (vdd, vpp) = Assert.Single(ic.Entries);
        Assert.InRange(vdd, 1.5, 2.0);
        Assert.InRange(vpp, 4.3, 4.5);
        Assert.Equal([6], ic.Commands);
        AssertLeftSafe(session);
    }

    [Fact]
    public void R_reads_a_blank_PFS154_word_for_word_and_G_gives_it_back()
    {
        var session = WithPfs154(out var ic);

        session.Command('R', EasyPdkProg.Read());

        Assert.Equal(EasyPdkProg.Pfs154Id, Result(session.Answer()));
        AssertLeftSafe(session);
        var words = Engine.Buffer.Slice(0, 2 * EasyPdkProg.CodeWords).ToArray();
        for (var a = 0; a < EasyPdkProg.CodeWords; a++)
        {
            Assert.Equal(ic.Memory[a], BitConverter.ToUInt16(words, 2 * a));
        }

        Assert.Equal(0x0200, BitConverter.ToUInt16(words, 2 * 0x7E0));   // the factory area as the IC holds it
    }

    [Fact]
    public void Z_says_blank_for_a_blank_PFS154_and_not_blank_once_a_word_is_written()
    {
        var session = WithPfs154(out var ic);

        session.Command('Z', EasyPdkProg.BlankCheck());
        Assert.Equal(EasyPdkProg.Pfs154Id, Result(session.Answer()));

        ic.Memory[0x123] = 0x2A55;
        session.Command('Z', EasyPdkProg.BlankCheck());

        Assert.Equal(Protocol.ErrorNotBlank, Result(session.Answer()));
        AssertLeftSafe(session);
    }

    [Fact]
    public void E_erases_with_two_long_clocks_at_the_erase_voltages_and_keeps_the_factory_area()
    {
        var session = WithPfs154(out var ic);
        ic.Memory[0] = 0x0000;
        ic.Memory[0x700] = 0x1234;

        session.Command('E', EasyPdkProg.Erase());

        Assert.Equal(EasyPdkProg.Pfs154Id, Result(session.Answer()));
        Assert.Equal(1, ic.Erasures);
        Assert.Equal(0x3FFF, ic.Memory[0]);
        Assert.Equal(0x3FFF, ic.Memory[0x700]);
        Assert.Equal(0x0200, ic.Memory[0x7E0]);
        Assert.Equal(2, ic.ErasePulses.Count);
        Assert.All(ic.ErasePulses, pulse => Assert.InRange(pulse, 5000, 5100));
        Assert.Equal([3], ic.Commands);
        Assert.Empty(ic.Problems);
        Assert.InRange(session.Board.Analog.Highest[(int)Supply.Vpp], 8.9, 9.0 + 0.005);   // never above 9.0 V
        AssertLeftSafe(session);
    }

    [Fact]
    public void A_whole_write_as_easypdkprog_does_it_puts_the_image_in_the_IC()
    {
        var session = WithPfs154(out var ic);
        ic.Memory[5] = 0x0000;   // an old program in the way
        var image = Image(300, seed: 1);

        session.Command('E', EasyPdkProg.Erase());
        session.Command('Z', EasyPdkProg.BlankCheck());
        Assert.All(session.Answers(), answer => Assert.Equal(EasyPdkProg.Pfs154Id, Result(answer)));
        Load(session, image);
        session.Command('W', EasyPdkProg.Write(count: 300));
        Assert.Equal(EasyPdkProg.Pfs154Id, Result(session.Answer()));
        session.Command('V', EasyPdkProg.Verify(count: 300));
        Assert.Equal(EasyPdkProg.Pfs154Id, Result(session.Answer()));

        for (var a = 0; a < 300; a++)
        {
            Assert.Equal(BitConverter.ToUInt16(image, 2 * a) & 0x3FFF, ic.Memory[a]);
        }

        Assert.All(ic.Memory[300..0x7E0], word => Assert.Equal(0x3FFF, word));
        Assert.Equal(75, ic.BlocksWritten);   // 300 words in blocks of 4; the blank blocks after them not written
        Assert.Empty(ic.Problems);
        Assert.All(ic.WritePulses, pulse => Assert.InRange(pulse, 15, 16));
        Assert.Equal([3, 6, 7, 6], ic.Commands);
        AssertLeftSafe(session);
    }

    [Fact]
    public void W_skips_the_blocks_that_are_all_blank()
    {
        var session = WithPfs154(out var ic);
        var image = new byte[2 * 64];
        Array.Fill(image, (byte)0xFF);
        image[2 * 9] = 0x34;        // word 9: block 8-11
        image[2 * 9 + 1] = 0x12;
        image[2 * 40] = 0x00;       // word 40: block 40-43
        image[2 * 40 + 1] = 0x00;
        Load(session, image);

        session.Command('W', EasyPdkProg.Write(count: 64));

        Assert.Equal(EasyPdkProg.Pfs154Id, Result(session.Answer()));
        Assert.True(ic.BlocksWritten == 2, $"blocks {ic.BlocksWritten}, problems: {string.Join("; ", ic.Problems)}, commands {string.Join(",", ic.Commands)}, write clocks {string.Join(" ", ic.WritePulses)}, entries {ic.Entries.Count}");
        Assert.Equal(0x1234, ic.Memory[9]);
        Assert.Equal(0x0000, ic.Memory[40]);
        Assert.Equal(0x3FFF, ic.Memory[8]);
    }

    [Fact]
    public void The_fuse_word_is_written_alone_at_the_last_address()
    {
        var session = WithPfs154(out var ic);
        const int fuseAddress = EasyPdkProg.CodeWords - 1;

        // easypdkprog: 'S' of the two bytes at the word's place, 'W' of one word at the address, the buffer offset the same
        session.Command('S', unchecked((byte)(fuseAddress * 2)), (fuseAddress * 2) >> 8, 0xFD, 0x31);
        session.Command('W', EasyPdkProg.Write(count: 1, address: fuseAddress, offset: fuseAddress));

        var answers = session.Answers();
        Assert.Equal(EasyPdkProg.Pfs154Id, Result(answers[1]));
        Assert.Equal(0x31FD & 0x3FFF, ic.Memory[fuseAddress]);
        Assert.Equal(0x3FFF, ic.Memory[fuseAddress - 1]);
        Assert.Empty(ic.Problems);
    }

    [Fact]
    public void V_finds_a_word_that_differs()
    {
        var session = WithPfs154(out var ic);
        var image = Image(40, seed: 2);
        Load(session, image);
        session.Command('W', EasyPdkProg.Write(count: 40));
        session.Output();

        ic.Memory[17] ^= 0x0004;
        session.Command('V', EasyPdkProg.Verify(count: 40));

        Assert.Equal(Protocol.ErrorVerify, Result(session.Answer()));
        AssertLeftSafe(session);
    }

    [Fact]
    public void V_does_not_compare_the_words_the_buffer_holds_as_blank()
    {
        var session = WithPfs154(out var ic);
        var image = new byte[2 * 8];
        Array.Fill(image, (byte)0xFF);
        Load(session, image);
        ic.Memory[3] = 0x0123;   // something the host does not care about

        session.Command('V', EasyPdkProg.Verify(count: 8));

        Assert.Equal(EasyPdkProg.Pfs154Id, Result(session.Answer()));
    }

    [Theory]
    [InlineData('R')]
    [InlineData('Z')]
    [InlineData('E')]
    [InlineData('W')]
    [InlineData('V')]
    public void Another_IC_in_the_socket_is_the_error_wrong_IC_and_is_left_untouched(char command)
    {
        var session = WithPfs154(out var ic, id: 0xEA2);   // a PFS173 where the host expects a PFS154
        ic.Memory[0] = 0x0000;
        Load(session, Image(8, seed: 3));

        session.Command(command, command switch
        {
            'R' => EasyPdkProg.Read(),
            'Z' => EasyPdkProg.BlankCheck(),
            'E' => EasyPdkProg.Erase(),
            'W' => EasyPdkProg.Write(count: 8),
            _ => EasyPdkProg.Verify(count: 8),
        });

        Assert.Equal(Protocol.ErrorWrongIc, Result(session.Answer()));
        Assert.Equal(0x0000, ic.Memory[0]);
        Assert.Equal(0, ic.BlocksWritten);
        Assert.Equal(0, ic.Erasures);
        AssertLeftSafe(session);
    }

    [Fact]
    public void An_empty_socket_is_the_error_wrong_IC()
    {
        var session = new Session();

        session.Command('R', EasyPdkProg.Read());

        Assert.Equal(Protocol.ErrorWrongIc, Result(session.Answer()));
        AssertLeftSafe(session);
    }

    [Fact]
    public void Without_the_15_V_supply_a_command_is_the_error_VPP_VDD()
    {
        var session = WithPfs154(out var ic, analog => analog.SupplyVolts = 0);

        session.Command('R', EasyPdkProg.Read());

        Assert.Equal(Protocol.ErrorVoltages, Result(session.Answer()));
        Assert.Empty(ic.Entries);
        AssertLeftSafe(session);
    }

    [Fact]
    public void A_write_voltage_above_the_limit_is_the_error_operation_voltages_and_nothing_is_written()
    {
        var session = WithPfs154(out var ic);
        Load(session, Image(8, seed: 4));

        session.Command('W', EasyPdkProg.Write(count: 8, vppWrite: 12.0));

        Assert.Equal(Protocol.ErrorOperationVoltages, Result(session.Answer()));
        Assert.Equal(0, ic.BlocksWritten);
        Assert.InRange(session.Board.Analog.Highest[(int)Supply.Vpp], 0, 5.5 + 0.01);   // never past the entry's VPP
        AssertLeftSafe(session);
    }

    [Fact]
    public void An_OTP_type_with_a_flash_IC_in_the_socket_is_another_IC()
    {
        var session = WithPfs154(out var ic);

        session.Command('R', EasyPdkProg.Read(type: 0x12));   // OTP1_2, a PMS150C

        Assert.Equal(Protocol.ErrorWrongIc, Result(session.Answer()));
        Assert.Empty(ic.Commands);   // the OTP key goes on PA4: the PFS154 never sees a key
        AssertLeftSafe(session);
    }

    [Theory]
    [InlineData('Z', 27)]
    [InlineData('E', 19)]
    [InlineData('R', 26)]
    [InlineData('W', 29)]
    [InlineData('V', 31)]
    public void A_payload_too_short_is_an_error_frame(char command, int length)
    {
        var session = WithPfs154(out var ic);

        session.Command(command, new byte[length]);

        Assert.Equal(new byte[] { (byte)'E', 0, 0 }, session.Output());
        Assert.Empty(ic.Entries);
    }

    [Fact]
    public void A_buffer_range_outside_the_buffer_is_an_error_frame()
    {
        var session = WithPfs154(out var ic);

        session.Command('R', EasyPdkProg.Read(offset: 0x0F00, count: 0x200));

        Assert.Equal(new byte[] { (byte)'E', 0, 0 }, session.Output());
        Assert.Empty(ic.Entries);
    }

    [Fact]
    public void Each_command_enters_with_VPP_first_well_above_VDD()
    {
        var session = WithPfs154(out var ic);

        session.Command('R', EasyPdkProg.Read(count: 16));
        session.Command('E', EasyPdkProg.Erase());
        Load(session, Image(4, seed: 5));
        session.Command('W', EasyPdkProg.Write(count: 4));

        Assert.Equal(3, ic.Entries.Count);
        Assert.All(ic.Entries, entry => Assert.True(entry.Vpp >= entry.Vdd + 2.0, $"entered at VDD {entry.Vdd} V, VPP {entry.Vpp} V"));
    }

    [Fact]
    public void Leaving_after_a_write_waits_the_Easy_PDK_s_110_ms()
    {
        var session = WithPfs154(out _);
        Load(session, Image(4, seed: 6));
        var before = session.Board.Nanoseconds;

        session.Command('W', EasyPdkProg.Write(count: 4));

        Assert.InRange((session.Board.Nanoseconds - before) / 1e6, 110, 1000);
    }

    [Fact]
    public void Write_pulses_keep_their_15_us_on_a_board_whose_line_writes_take_3_us()
    {
        // a board whose line writes take 3 us, and says so (the ESP32 in chipsim: about 4, Esp32Board.LineWriteMicroseconds)
        var session = WithPfs154(out var ic);
        session.Board.LineCallNanoseconds = 3000;
        session.Board.LineWriteMicroseconds = 3;
        Load(session, Image(8, seed: 3));

        session.Command('W', EasyPdkProg.Write(count: 8));

        Assert.Equal(EasyPdkProg.Pfs154Id, Result(session.Answer()));
        Assert.NotEmpty(ic.WritePulses);
        Assert.All(ic.WritePulses, pulse => Assert.InRange(pulse, 15, 16));
    }

    [Theory]
    [InlineData(0)]      // the bit sequences' own delays only
    [InlineData(2200)]   // and 2.2 us a line call: the ESP32 at 40 MHz in chipsim (tools\bench.ps1: 7.4 us a clock)
    public void A_full_read_and_a_full_write_fit_easypdkprogs_1_s_per_command(int nanosecondsPerLineCall)
    {
        var session = WithPfs154(out _);
        session.Board.LineCallNanoseconds = nanosecondsPerLineCall;
        Load(session, Image(EasyPdkProg.CodeWords - 32, seed: 7));   // a full image, up to the factory area

        var before = session.Board.Nanoseconds;
        session.Command('W', EasyPdkProg.Write(count: EasyPdkProg.CodeWords - 32));
        var write = (session.Board.Nanoseconds - before) / 1e6;
        before = session.Board.Nanoseconds;
        session.Command('R', EasyPdkProg.Read());
        var read = (session.Board.Nanoseconds - before) / 1e6;
        before = session.Board.Nanoseconds;
        session.Command('V', EasyPdkProg.Verify(count: EasyPdkProg.CodeWords - 32));
        var verify = (session.Board.Nanoseconds - before) / 1e6;

        Assert.All(session.Answers(), answer => Assert.Equal(EasyPdkProg.Pfs154Id, Result(answer)));
        output.WriteLine($"{nanosecondsPerLineCall} ns a line call: write {write:0} ms, read {read:0} ms, verify {verify:0} ms");
        Assert.True(write < 1000 && read < 1000 && verify < 1000, $"write {write:0} ms, read {read:0} ms, verify {verify:0} ms");
    }
}
