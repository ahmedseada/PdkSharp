// Padauk programmer. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.

using PadaukProgrammer;
using Xunit.Abstractions;

namespace PadaukProgrammer.Tests;

/// <summary>
/// Step 6: the OTP ICs, a PMS150C (<see cref="FakeOtp"/>, truly write-once) with easypdkprog's payloads: probe, read,
/// blank check, one write, verify, a second write that cannot undo the first, and that nothing could waste a chip the
/// PC did not ask to write (no erase, no retry, the id checked before every write, nothing written by a probe).
/// </summary>
public sealed class OtpTests(ITestOutputHelper output)
{
    // the PMS150C (easypdkprog's fpdkicdata.c)
    private const ushort Id = 0xA16;
    private const byte Type = 0x12;          // OTP1_2
    private const int AddressBits = 12;
    private const int CodeBits = 13;
    private const int CodeWords = 0x400;
    private const int ExcludeStart = 0x3F6;
    private const int ExcludeEnd = 0x400;

    private static byte[] Voltages(double vddCommand, double vppCommand, double vdd, double vpp)
    {
        uint vc = Mv(vddCommand), pc = Mv(vppCommand), v = Mv(vdd), p = Mv(vpp);
        return [.. BitConverter.GetBytes(vc), .. BitConverter.GetBytes(pc), .. BitConverter.GetBytes(v), .. BitConverter.GetBytes(p)];
    }

    private static uint Mv(double volts) => (uint)Math.Round(volts * 1000);

    private static byte[] Head(ushort icId, byte type) => [(byte)icId, (byte)(icId >> 8), type];

    private static byte[] Read(int count = CodeWords, ushort icId = Id) =>
        [.. Head(icId, Type), .. Voltages(3.0, 5.0, 3.0, 5.0), 0, 0, AddressBits, 0, 0, CodeBits, (byte)count, (byte)(count >> 8)];

    private static byte[] BlankCheck(ushort icId = Id) =>
        [.. Head(icId, Type), .. Voltages(3.0, 5.0, 3.0, 5.0), AddressBits, CodeBits, unchecked((byte)CodeWords), CodeWords >> 8,
            0, unchecked((byte)ExcludeStart), ExcludeStart >> 8, unchecked((byte)ExcludeEnd), ExcludeEnd >> 8];

    private static byte[] Write(int count, int address = 0, int offset = 0, ushort icId = Id, double vpp = 10.5) =>
        [.. Head(icId, Type), .. Voltages(4.3, 8.0, 5.8, vpp), (byte)address, (byte)(address >> 8), AddressBits,
            (byte)offset, (byte)(offset >> 8), CodeBits, (byte)count, (byte)(count >> 8), 2, 1, 8];

    private static byte[] Verify(int count, ushort icId = Id) =>
        [.. Head(icId, Type), .. Voltages(3.0, 5.0, 3.0, 5.0), 0, 0, AddressBits, 0, 0, CodeBits, (byte)count, (byte)(count >> 8),
            0, unchecked((byte)ExcludeStart), ExcludeStart >> 8, unchecked((byte)ExcludeEnd), ExcludeEnd >> 8];

    private static byte[] Erase() => [.. Head(Id, Type), .. Voltages(4.3, 8.0, 5.8, 10.5), 2];

    private static Session WithPms150c(out FakeOtp ic, Action<AnalogStage>? analog = null, int id = Id)
    {
        ic = new FakeOtp(id);
        return new Session(analog, ic);
    }

    private static ushort Result((char Type, byte[] Payload) answer)
    {
        Assert.Equal('A', answer.Type);
        return BitConverter.ToUInt16(answer.Payload);
    }

    private static byte[] Program(int words, int seed)
    {
        var random = new Random(seed);
        var image = new byte[2 * words];
        for (var w = 0; w < words; w++)
        {
            var value = (ushort)random.Next(0, 0x2000);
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

    private static void AssertLeftSafe(Session session)
    {
        Assert.False(Supplies.On);
        Assert.True(session.Board.Lines.Idle, "a target line is still an output");
        Assert.Equal(0, session.Board.InterruptsOffDepth);
        Assert.Empty(session.Board.Lines.Contentions);   // PA6 is the IC's: the programmer never drives it
    }

    [Fact]
    public void P_finds_a_PMS150C_as_OTP1_2_without_writing_anything()
    {
        var session = WithPms150c(out var ic);

        session.Command('P');

        var payload = session.Answer().Payload;
        var response = BitConverter.ToUInt32(payload, 0);
        Assert.Equal(0x12u, BitConverter.ToUInt32(payload, 12));
        // read as 2 x 16 + 12 bits: easypdkprog finds the id 6 bits up for 13-bit words
        Assert.Equal(Id, (int)((response >> 6) & 0xFFF));
        Assert.Empty(ic.Writes);
        Assert.Empty(ic.Problems);
        Assert.All(ic.Entries, entry => Assert.InRange(entry.Vpp, 4.3, 4.5));
        AssertLeftSafe(session);
    }

    [Fact]
    public void R_reads_a_blank_PMS150C_after_checking_its_id()
    {
        var session = WithPms150c(out var ic);

        session.Command('R', Read());

        Assert.Equal(Id, Result(session.Answer()));
        var words = Engine.Buffer.Slice(0, 2 * CodeWords).ToArray();
        for (var a = 0; a < CodeWords; a++)
        {
            Assert.Equal(ic.Memory[a], BitConverter.ToUInt16(words, 2 * a));
        }

        Assert.Equal([7, 6], ic.Commands);   // the id from an unexecuted write frame, then the read
        Assert.Empty(ic.Writes);
        AssertLeftSafe(session);
    }

    [Fact]
    public void Z_says_blank_for_a_new_chip_with_its_factory_words_excluded()
    {
        var session = WithPms150c(out _);

        session.Command('Z', BlankCheck());

        Assert.Equal(Id, Result(session.Answer()));
    }

    [Fact]
    public void One_write_puts_a_small_program_in_and_verify_agrees()
    {
        var session = WithPms150c(out var ic);
        var image = Program(40, seed: 1);
        Load(session, image);

        session.Command('W', Write(count: 40));
        session.Command('V', Verify(count: 40));

        var answers = session.Answers();
        Assert.Equal(Id, Result(answers[0]));
        Assert.Equal(Id, Result(answers[1]));
        for (var a = 0; a < 40; a++)
        {
            Assert.Equal(BitConverter.ToUInt16(image, 2 * a) & 0x1FFF, ic.Memory[a]);
        }

        Assert.All(ic.Memory[40..0x3F6], word => Assert.Equal(0x1FFF, word));
        Assert.Equal(20, ic.Writes.Count);   // 2 words a block, each written once
        Assert.All(ic.Writes, write => Assert.InRange(write.Vpp, 10.4, 10.5 + 0.005));   // never above 10.5 V
        Assert.All(ic.Writes, write => Assert.InRange(write.Vdd, 5.7, 5.8 + 0.005));
        Assert.All(ic.Writes, write => Assert.InRange(write.Microseconds, 480, 490));   // 8 x (30 + 30) us
        Assert.Empty(ic.Problems);
        AssertLeftSafe(session);
    }

    [Fact]
    public void A_second_write_of_other_data_cannot_undo_the_first_and_verify_says_so()
    {
        var session = WithPms150c(out var ic);
        var first = Program(8, seed: 2);
        Load(session, first);
        session.Command('W', Write(count: 8));
        session.Output();
        var second = Program(8, seed: 3);
        Load(session, second);

        session.Command('W', Write(count: 8));
        session.Command('V', Verify(count: 8));

        var answers = session.Answers();
        Assert.Equal(Id, Result(answers[0]));                     // the write ran once more, as asked
        Assert.Equal(Protocol.ErrorVerify, Result(answers[1]));   // but the chip holds both ANDed: not the second program
        for (var a = 0; a < 8; a++)
        {
            Assert.Equal(BitConverter.ToUInt16(first, 2 * a) & BitConverter.ToUInt16(second, 2 * a) & 0x1FFF, ic.Memory[a]);
        }
    }

    [Fact]
    public void The_same_program_written_again_still_verifies()
    {
        // easypdkprog writes the program again after calibrating it: the same words, and the calibration loop's NOPs
        var session = WithPms150c(out _);
        var image = Program(16, seed: 4);
        Load(session, image);
        session.Command('W', Write(count: 16));
        session.Command('W', Write(count: 16));
        session.Command('V', Verify(count: 16));

        Assert.All(session.Answers(), answer => Assert.Equal(Id, Result(answer)));
    }

    [Fact]
    public void Z_says_not_blank_once_written()
    {
        var session = WithPms150c(out _);
        Load(session, Program(2, seed: 5));
        session.Command('W', Write(count: 2));
        session.Output();

        session.Command('Z', BlankCheck());

        Assert.Equal(Protocol.ErrorNotBlank, Result(session.Answer()));
    }

    [Fact]
    public void Erase_is_refused_without_powering_the_chip()
    {
        var session = WithPms150c(out var ic);

        session.Command('E', Erase());

        Assert.Equal(Protocol.ErrorUnknown, Result(session.Answer()));
        Assert.Empty(ic.Entries);
        Assert.InRange(session.Board.Analog.Highest[(int)Supply.Vpp], 0, 0.01);
    }

    [Fact]
    public void Another_chip_is_refused_before_anything_is_written()
    {
        var session = WithPms150c(out var ic, id: 0xA27);   // a PMS152 where the PC expects a PMS150C
        Load(session, Program(8, seed: 6));

        session.Command('W', Write(count: 8));

        Assert.Equal(Protocol.ErrorWrongIc, Result(session.Answer()));
        Assert.Empty(ic.Writes);
        Assert.Single(ic.Entries);   // only the id check's, at the write's entry voltages
        Assert.InRange(session.Board.Analog.Highest[(int)Supply.Vpp], 0, 8.0 + 0.005);
        AssertLeftSafe(session);
    }

    [Fact]
    public void An_empty_socket_is_refused_before_anything_is_written()
    {
        var session = new Session();
        Load(session, Program(8, seed: 7));

        session.Command('W', Write(count: 8));

        Assert.Equal(Protocol.ErrorWrongIc, Result(session.Answer()));
        Assert.InRange(session.Board.Analog.Highest[(int)Supply.Vpp], 0, 8.0 + 0.005);
    }

    [Fact]
    public void A_write_voltage_that_cannot_be_reached_writes_nothing()
    {
        // a 12 V supply: VPP tops out near 10 V, below the 10.5 V asked for
        var session = WithPms150c(out var ic, analog => analog.SupplyVolts = 12.0);
        Load(session, Program(8, seed: 8));

        session.Command('W', Write(count: 8));

        Assert.Equal(Protocol.ErrorOperationVoltages, Result(session.Answer()));
        Assert.Empty(ic.Writes);
        Assert.Empty(ic.Problems);   // no write was even tried at a low VPP
        AssertLeftSafe(session);
    }

    [Fact]
    public void The_fuse_word_is_written_once_at_the_last_address()
    {
        var session = WithPms150c(out var ic);
        const int fuse = CodeWords - 1;

        session.Command('S', unchecked((byte)(fuse * 2)), (fuse * 2) >> 8, 0xFD, 0x11);
        session.Command('W', Write(count: 1, address: fuse, offset: fuse));

        Assert.Equal(Id, Result(session.Answers()[1]));
        Assert.Equal(0x11FD, ic.Memory[fuse]);
        Assert.Equal(0x1FFF, ic.Memory[fuse - 1]);
        Assert.Single(ic.Writes);
    }

    [Fact]
    public void OTP3_1_is_not_supported_and_nothing_is_powered()
    {
        var session = WithPms150c(out var ic);

        session.Command('R', [.. Head(Id, 0x31), .. Voltages(3.0, 5.0, 3.0, 5.0), 0, 0, AddressBits, 0, 0, CodeBits, 0, 4]);

        Assert.Equal(Protocol.ErrorUnknown, Result(session.Answer()));
        Assert.Empty(ic.Entries);
    }

    [Fact]
    public void P_in_an_empty_socket_finds_nothing_after_trying_every_kind()
    {
        var session = new Session();

        session.Command('P');

        Assert.Equal(0u, BitConverter.ToUInt32(session.Answer().Payload, 0));
        AssertLeftSafe(session);
    }

    [Fact]
    public void A_whole_PMS150C_write_and_verify_fit_easypdkprogs_1_s()
    {
        var session = WithPms150c(out _);
        session.Board.LineCallNanoseconds = 2200;   // the ESP32 at 40 MHz in chipsim (tools\bench.ps1)
        Load(session, Program(ExcludeStart, seed: 9));

        var before = session.Board.Nanoseconds;
        session.Command('W', Write(count: ExcludeStart));
        var write = (session.Board.Nanoseconds - before) / 1e6;
        before = session.Board.Nanoseconds;
        session.Command('V', Verify(count: ExcludeStart));
        var verify = (session.Board.Nanoseconds - before) / 1e6;

        Assert.All(session.Answers(), answer => Assert.Equal(Id, Result(answer)));
        output.WriteLine($"a whole PMS150C at 2.2 us a line call: write {write:0} ms, verify {verify:0} ms");
        Assert.True(write < 1000 && verify < 1000, $"write {write:0} ms, verify {verify:0} ms");
    }
}
