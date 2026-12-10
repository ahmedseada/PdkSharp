// Padauk programmer. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.

using System.Text;
using System.Text.RegularExpressions;
using PadaukProgrammer;

namespace PadaukProgrammer.Tests;

/// <summary>Step 1 of the engine: the version, the LEDs, the button, the IC buffer, and the frames themselves.</summary>
public sealed partial class EngineTests
{
    // what easypdkprog's fpdkcom.c parses the version with (sscanf from the payload's first byte), as a regex
    [GeneratedRegex(@"^FREE-PDK EASY PROG - HW:(\d+)\.(\d+) SW:(\d+)\.(\d+) PROTO:(\d+)\.(\d+)\n")]
    private static partial Regex VersionPattern();

    private const string Version = "FREE-PDK EASY PROG - HW:9.1 SW:0.1 PROTO:1.3\n";

    [Fact]
    public void I_answers_the_version_byte_for_byte()
    {
        var session = new Session();

        session.Command('I');

        var expected = new byte[] { (byte)'A', (byte)Version.Length, 0 }.Concat(Encoding.ASCII.GetBytes(Version));
        Assert.Equal(expected, session.Output());
    }

    [Fact]
    public void The_version_parses_as_easypdkprog_parses_it_with_protocol_1_3()
    {
        var session = new Session();

        session.Command('I');

        var (type, payload) = session.Answer();
        Assert.Equal('A', type);
        Assert.True(payload.Length <= 128, "easypdkprog reads at most 128 bytes of it");
        var match = VersionPattern().Match(Encoding.ASCII.GetString(payload));
        Assert.True(match.Success, Encoding.ASCII.GetString(payload));
        Assert.Equal(("9", "1"), (match.Groups[1].Value, match.Groups[2].Value));
        Assert.Equal(("0", "1"), (match.Groups[3].Value, match.Groups[4].Value));
        Assert.Equal(("1", "3"), (match.Groups[5].Value, match.Groups[6].Value));
    }

    [Fact]
    public void I_with_a_payload_still_answers_the_version()
    {
        var session = new Session();

        session.Command('I', 1, 2, 3);

        Assert.Equal(Version, Encoding.ASCII.GetString(session.Answer().Payload));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(7)]
    [InlineData(0xF)]
    public void L_sets_the_LEDs_and_acks_with_no_payload(int mask)
    {
        var session = new Session();

        session.Command('L', (byte)mask);

        Assert.Equal(new byte[] { (byte)'A', 0, 0 }, session.Output());
        Assert.Equal(mask, session.Board.Leds);
    }

    [Fact]
    public void L_without_its_byte_is_an_error_and_leaves_the_LEDs()
    {
        var session = new Session();

        session.Command('L');

        Assert.Equal(new byte[] { (byte)'E', 0, 0 }, session.Output());
        Assert.Equal(-1, session.Board.Leds);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void B_answers_the_button(bool pressed, byte answer)
    {
        var session = new Session();
        session.Board.Button = pressed;

        session.Command('B');

        Assert.Equal(new byte[] { (byte)'A', 1, 0, answer }, session.Output());
    }

    [Theory]
    [InlineData('Y')]
    [InlineData('i')]
    [InlineData((char)0)]
    [InlineData((char)0xFF)]
    public void An_unknown_command_is_an_error(char command)
    {
        var session = new Session();

        session.Command(command, 1, 2);

        Assert.Equal(new byte[] { (byte)'E', 0, 0 }, session.Output());
    }

    [Theory]
    [InlineData('C', 16)]   // calibrate: easypdkprog says "Calibration failed"
    [InlineData('X', 4)]    // run the IC: "Could not start IC"
    [InlineData('O', 8)]    // set voltages (free-pdk's test tool)
    [InlineData('U', 0)]    // measure voltages (free-pdk's test tool)
    public void A_command_of_a_later_step_without_a_result_is_an_error(char command, int payloadLength)
    {
        var session = new Session();

        session.Command(command, new byte[payloadLength]);

        Assert.Equal(new byte[] { (byte)'E', 0, 0 }, session.Output());
    }

    [Theory]
    [InlineData('Z', 28)]
    [InlineData('E', 20)]
    [InlineData('R', 27)]
    [InlineData('W', 30)]
    [InlineData('V', 32)]
    public void An_IC_command_of_a_later_step_answers_the_error_unknown(char command, int payloadLength)
    {
        var session = new Session();

        session.Command(command, new byte[payloadLength]);

        // a u16 result of 0xFFFF: easypdkprog prints "FPDK_ERROR: unknown"
        Assert.Equal(new byte[] { (byte)'A', 2, 0, 0xFF, 0xFF }, session.Output());
    }

    [Fact]
    public void P_answers_the_error_unknown_as_its_response()
    {
        var session = new Session();

        session.Command('P');

        var (type, payload) = session.Answer();
        Assert.Equal('A', type);
        Assert.Equal(16, payload.Length);
        Assert.Equal(0xFFFFu, BitConverter.ToUInt32(payload, 0));   // easypdkprog: "ERROR: unknown"
        Assert.All(payload.Skip(4), b => Assert.Equal(0, b));
    }

    [Fact]
    public void Q_acks_and_D_gets_no_answer()
    {
        var session = new Session();

        session.Command('D', (byte)'h', (byte)'i');
        session.Command('Q');

        Assert.Equal(new byte[] { (byte)'A', 0, 0 }, session.Output());
    }

    [Fact]
    public void A_frame_split_into_pieces_is_answered_once_complete()
    {
        var session = new Session();

        session.Send((byte)'L');
        session.Send(1);
        Assert.Empty(session.Output());
        session.Send(6);

        Assert.Equal(new byte[] { (byte)'A', 0, 0 }, session.Output());
        Assert.Equal(6, session.Board.Leds);
    }

    [Fact]
    public void Frames_in_one_chunk_are_answered_in_order()
    {
        var session = new Session();
        session.Board.Button = true;

        session.Send((byte)'B', 0, (byte)'L', 1, 3, (byte)'I', 0);

        var answers = session.Answers();
        Assert.Equal(3, answers.Count);
        Assert.Equal('A', answers[0].Type);
        Assert.Equal(new byte[] { 1 }, answers[0].Payload);
        Assert.Equal('A', answers[1].Type);
        Assert.Empty(answers[1].Payload);
        Assert.Equal(Version, Encoding.ASCII.GetString(answers[2].Payload));
        Assert.Equal(3, session.Board.Leds);
    }

    [Fact]
    public void A_frame_left_unfinished_is_dropped_after_a_pause_and_the_next_session_is_answered()
    {
        var session = new Session();

        // an old session's last bytes: 'L' announcing 5 bytes, only 2 of them sent
        session.Send((byte)'L', 5, 0xAA, 0xBB);
        session.Wait(Engine.ResyncMilliseconds + 1);
        // easypdkprog opens the port and asks for the version
        session.Command('I');

        Assert.Equal(Version, Encoding.ASCII.GetString(session.Answer().Payload));
        Assert.Equal(-1, session.Board.Leds);
    }

    [Fact]
    public void Without_a_pause_the_bytes_go_on_filling_the_frame_as_on_the_Easy_PDK()
    {
        var session = new Session();

        session.Send((byte)'L', 3, 0x01);
        session.Wait(Engine.ResyncMilliseconds);   // not longer than the limit
        session.Send(0x02, 0x03);

        Assert.Equal(new byte[] { (byte)'A', 0, 0 }, session.Output());
        Assert.Equal(1, session.Board.Leds);
    }

    [Fact]
    public void Garbage_with_no_pause_is_answered_frame_by_frame_and_the_link_recovers_after_a_pause()
    {
        var session = new Session();
        var random = new Random(1234);
        var garbage = new byte[300];
        random.NextBytes(garbage);

        session.Send(garbage);
        session.Output();   // whatever the garbage's frames got: each answered or still waiting, never a hang
        session.Wait(Engine.ResyncMilliseconds + 1);
        session.Command('I');

        Assert.Equal(Version, Encoding.ASCII.GetString(session.Answers()[^1].Payload));
    }

    [Fact]
    public void The_longest_frame_is_taken()
    {
        var session = new Session();
        var payload = new byte[255];
        payload[0] = 0x10;   // offset 0x0010
        payload[1] = 0x00;
        for (var i = 2; i < payload.Length; i++)
        {
            payload[i] = (byte)i;
        }

        session.Command('S', payload);

        Assert.Equal(new byte[] { (byte)'A', 0, 0 }, session.Output());
        Assert.Equal(payload.AsSpan(2).ToArray(), Engine.Buffer.Slice(0x10, 253).ToArray());
    }

    [Fact]
    public void The_buffer_starts_as_0xFF_and_S_then_G_give_back_the_bytes()
    {
        var session = new Session();
        Assert.True(Engine.Buffer.ToArray().All(b => b == 0xFF));

        session.Command('S', 0x00, 0x01, 0x11, 0x22, 0x33);   // offset 0x0100
        session.Command('G', 0xFF, 0x00, 0x05, 0x00);         // offset 0x00FF, 5 bytes

        var answers = session.Answers();
        Assert.Equal('A', answers[0].Type);
        Assert.Empty(answers[0].Payload);
        Assert.Equal('A', answers[1].Type);
        Assert.Equal(new byte[] { 0xFF, 0x11, 0x22, 0x33, 0xFF }, answers[1].Payload);
    }

    [Fact]
    public void S_and_G_as_easypdkprog_send_them_on_Windows_move_a_whole_image()
    {
        var session = new Session();
        var image = new byte[0x1000];   // a PFS154 image: 0x800 words
        new Random(7).NextBytes(image);

        // easypdkprog's SetBuffer: 252 data bytes a frame; its GetBuffer on Windows: 63 bytes a request
        for (var at = 0; at < image.Length; at += 252)
        {
            var length = Math.Min(252, image.Length - at);
            session.Command('S', [(byte)at, (byte)(at >> 8), .. image.AsSpan(at, length)]);
        }

        Assert.All(session.Answers(), answer => Assert.Equal(('A', 0), (answer.Type, answer.Payload.Length)));
        var back = new List<byte>();
        for (var at = 0; at < image.Length; at += 63)
        {
            var length = Math.Min(63, image.Length - at);
            session.Command('G', (byte)at, (byte)(at >> 8), (byte)length, 0);
            var (type, payload) = session.Answer();
            Assert.Equal('A', type);
            back.AddRange(payload);
        }

        Assert.Equal(image, back.ToArray());
    }

    [Theory]
    [InlineData(0x2000, 1)]    // starts at the end
    [InlineData(0x1FFF, 2)]    // runs past the end
    public void S_outside_the_buffer_is_an_error(int offset, int count)
    {
        var session = new Session();

        session.Command('S', [(byte)offset, (byte)(offset >> 8), .. new byte[count]]);

        Assert.Equal(new byte[] { (byte)'E', 0, 0 }, session.Output());
    }

    [Theory]
    [InlineData(0x1FFF, 2)]
    [InlineData(0x0000, 0x2001)]
    public void G_outside_the_buffer_is_an_error(int offset, int count)
    {
        var session = new Session();

        session.Command('G', (byte)offset, (byte)(offset >> 8), (byte)count, (byte)(count >> 8));

        Assert.Equal(new byte[] { (byte)'E', 0, 0 }, session.Output());
    }

    [Fact]
    public void G_of_the_whole_buffer_answers_8_KB()
    {
        var session = new Session();

        session.Command('G', 0x00, 0x00, 0x00, 0x20);

        var (type, payload) = session.Answer();
        Assert.Equal('A', type);
        Assert.Equal(0x2000, payload.Length);
    }

    [Theory]
    [InlineData('S', 1)]
    [InlineData('G', 3)]
    public void S_and_G_with_too_short_a_payload_are_errors(char command, int payloadLength)
    {
        var session = new Session();

        session.Command(command, new byte[payloadLength]);

        Assert.Equal(new byte[] { (byte)'E', 0, 0 }, session.Output());
    }

    [Fact]
    public void A_session_as_easypdkprog_probe_runs_it_ends_with_a_clean_error()
    {
        var session = new Session();

        // FPDKCOM_Open: drain, 'I'; then easypdkprog asks for the version once more; then 'P'
        session.Command('I');
        session.Command('I');
        session.Command('P');

        var answers = session.Answers();
        Assert.Equal(3, answers.Count);
        Assert.All(answers, answer => Assert.Equal('A', answer.Type));
        var response = BitConverter.ToUInt32(answers[2].Payload, 0);
        Assert.True(response >= 0xFFF0 && response <= 0xFFFF, "easypdkprog's error range");
    }
}
