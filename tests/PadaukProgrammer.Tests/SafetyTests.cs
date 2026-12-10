// Padauk programmer. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.

using PadaukProgrammer;

namespace PadaukProgrammer.Tests;

/// <summary>
/// A failure (the board throwing, as ChipSharp throws for a wrong pin or bus) in the middle of a command never leaves
/// the supplies up nor a target line driven: the engine switches everything off, then answers an error frame, and goes on
/// answering.
/// </summary>
public sealed class SafetyTests
{
    private static void AssertSafe(Session session)
    {
        Assert.False(Supplies.On);
        Assert.Equal([0, 0], session.Board.Analog.Step);
        Assert.True(session.Board.Lines.Idle, "a target line is still an output");
        Assert.Equal(0, session.Board.Leds);
    }

    private static void AssertStillAnswers(Session session)
    {
        session.Command('I');
        Assert.Equal('A', session.Answer().Type);
    }

    [Theory]
    [InlineData(0)]       // at the first word
    [InlineData(500)]     // in the middle of the read
    public void A_failure_while_reading_switches_everything_off_and_answers_an_error(int after)
    {
        var session = new Session(ic: new FakePadauk());
        session.Board.FailOn = "DataRead";
        session.Board.FailAfter = after;

        session.Command('R', EasyPdkProg.Read());

        Assert.Equal(new byte[] { (byte)'E', 0, 0 }, session.Output());
        AssertSafe(session);
        AssertStillAnswers(session);
    }

    [Fact]
    public void A_failure_while_writing_at_write_voltages_switches_them_off()
    {
        var session = new Session(ic: new FakePadauk());
        var image = new byte[2 * 64];
        foreach (var frame in EasyPdkProg.SetBuffer(image))
        {
            session.Command('S', frame);
        }

        session.Output();
        session.Board.FailOn = "MeasureMillivolts";
        session.Board.FailAfter = 12;   // while the write voltages are being set

        session.Command('W', EasyPdkProg.Write(count: 64));

        Assert.Equal(new byte[] { (byte)'E', 0, 0 }, session.Output());
        AssertSafe(session);
    }

    [Fact]
    public void A_failure_in_O_leaves_nothing_up()
    {
        var session = new Session();
        session.Board.FailOn = "MeasureMillivolts";
        session.Board.FailAfter = 3;

        session.SetVoltages(5000, 9000);

        Assert.Equal(new byte[] { (byte)'E', 0, 0 }, session.Output());
        AssertSafe(session);
        AssertStillAnswers(session);
    }
}
