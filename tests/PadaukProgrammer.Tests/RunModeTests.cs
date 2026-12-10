// Padauk programmer. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.

using System.Text;
using PadaukProgrammer;

namespace PadaukProgrammer.Tests;

/// <summary>
/// Step 5: 'X' runs the IC at a VDD, its serial port's speed found from its first 'U' and forwarded in 'D' frames; 'D'
/// from the PC goes to it; 'Q' stops it (as easypdkprog's <c>start</c> does it).
/// </summary>
public sealed class RunModeTests
{
    private string _early = "";   // 'D' text that came with 'X''s answer (the IC's speed found at once)

    private Session Running(int baud, string sends, out FakeSerial serial, int vddMillivolts = 5000, int looksBeforeFirstByte = 0)
    {
        serial = new FakeSerial(baud, Encoding.ASCII.GetBytes(sends)) { LooksBeforeFirstByte = looksBeforeFirstByte };
        var session = new Session(ic: new FakePadauk { Serial = serial });
        session.Command('X', BitConverter.GetBytes((uint)vddMillivolts));
        var answers = session.Answers();
        Assert.Equal(('A', 0), (answers[0].Type, answers[0].Payload.Length));
        _early = Text(answers.Skip(1));
        return session;
    }

    // the 'D' frames' text since the last call
    private string Debug(Session session)
    {
        var text = _early + Text(session.Answers());
        _early = "";
        return text;
    }

    private static string Text(IEnumerable<(char Type, byte[] Payload)> answers)
    {
        var text = new StringBuilder();
        foreach (var (type, payload) in answers)
        {
            Assert.Equal('D', type);
            text.Append(Encoding.ASCII.GetString(payload));
        }

        return text.ToString();
    }

    [Theory]
    [InlineData(9600)]
    [InlineData(19200)]
    [InlineData(57600)]
    [InlineData(115200)]
    public void X_finds_the_ICs_speed_from_its_U_and_forwards_what_it_sends(int baud)
    {
        var session = Running(baud, "Uhello\n", out var serial);

        session.Idle(10);

        Assert.Equal($"Connected @{baud} baud\nhello\n", Debug(session));
        Assert.Equal(baud, serial.OpenedAt);
        Assert.InRange(session.Board.Analog.TrueVolts(Supply.Vdd), 4.9, 5.0);
        Assert.InRange(session.Board.Analog.TrueVolts(Supply.Vpp), 0, 0.01);
        Assert.Equal(0b100, session.Board.Leds);
    }

    [Fact]
    public void A_speed_off_the_standard_ones_is_taken_as_measured()
    {
        var session = Running(31250, "Uok", out _);   // MIDI's: 32 us a bit

        session.Idle(10);

        Assert.Equal("Connected @31250 baud\nok", Debug(session));
    }

    [Fact]
    public void D_from_the_PC_goes_to_the_IC_once_connected_and_is_dropped_before()
    {
        var session = Running(9600, "U", out var serial, vddMillivolts: 3300, looksBeforeFirstByte: 1);

        session.Command('D', (byte)'a');   // before the speed is known: nothing can take it
        session.Idle(10);
        session.Output();
        session.Command('D', (byte)'b', (byte)'c');

        Assert.Equal("bc", Encoding.ASCII.GetString(serial.Received.ToArray()));
        Assert.Empty(session.Output());   // 'D' is never answered
    }

    [Fact]
    public void Q_stops_the_IC_and_releases_everything()
    {
        var session = Running(9600, "Uhi", out _);
        session.Idle(10);
        session.Output();

        session.Command('Q');

        Assert.Equal(new byte[] { (byte)'A', 0, 0 }, session.Output());
        Assert.False(RunMode.Running);
        Assert.False(Supplies.On);
        Assert.False(session.Board.UartOpen);
        Assert.True(session.Board.Lines.Idle);
        Assert.Equal(0, session.Board.Leds);
    }

    [Fact]
    public void The_IC_keeps_running_while_the_PC_says_nothing()
    {
        var session = Running(9600, "U", out _);

        session.Idle(Engine.QuietMilliseconds * 2);

        Assert.True(RunMode.Running);
        Assert.True(Supplies.On);
    }

    [Fact]
    public void An_IC_command_stops_the_running_IC_first()
    {
        var session = Running(9600, "U", out _);
        session.Idle(10);
        session.Output();

        session.Command('P');

        Assert.False(RunMode.Running);
        Assert.False(session.Board.UartOpen);
        Assert.False(Supplies.On);
    }

    [Fact]
    public void A_VDD_above_the_limit_is_an_error_and_nothing_runs()
    {
        var session = new Session(ic: new FakePadauk { Serial = new FakeSerial(9600, "U"u8.ToArray()) });

        session.Command('X', BitConverter.GetBytes(6500u));

        Assert.Equal(new byte[] { (byte)'E', 0, 0 }, session.Output());
        Assert.False(RunMode.Running);
        Assert.False(Supplies.On);
    }

    [Fact]
    public void An_IC_that_sends_nothing_never_connects_and_the_PC_is_still_served()
    {
        var session = Running(9600, "", out _);

        session.Idle(50);
        session.Command('I');

        var answers = session.Answers();
        Assert.Single(answers);
        Assert.Equal('A', answers[0].Type);   // the version: the PC's frames go on being answered
        Assert.Equal(0, RunMode.Baud);
    }

    [Fact]
    public void A_speed_within_3_percent_of_a_standard_one_is_taken_as_that_one()
    {
        var session = Running(117000, "Uok", out _);   // 1.6 % above 115200

        session.Idle(10);

        Assert.Equal("Connected @115200 baud\nok", Debug(session));
    }

    [Fact]
    public void The_UART_opens_only_once_VDD_is_up()
    {
        // before, its TX would drive an unpowered IC's PA0 through the line resistor
        var session = Running(9600, "U", out _);

        Assert.True(session.Board.UartOpen);
        Assert.InRange(session.Board.UartOpenedAtVdd, 4.9, 5.0);
    }
}
