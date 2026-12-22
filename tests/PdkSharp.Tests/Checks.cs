// PdkSharp. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.

using PdkSharp;

namespace PdkSharp.Tests;

/// <summary>What the IC commands' tests check of every answer and of the board after it.</summary>
internal static class Checks
{
    /// <summary>An IC command's answer: 'A' and a u16, the IC's id or an error code.</summary>
    public static ushort Result((char Type, byte[] Payload) answer)
    {
        Assert.Equal('A', answer.Type);
        Assert.Equal(2, answer.Payload.Length);
        return BitConverter.ToUInt16(answer.Payload);
    }

    /// <summary>Puts <paramref name="image"/> in the IC buffer with 'S' frames as easypdkprog does.</summary>
    public static void Load(Session session, byte[] image)
    {
        foreach (var frame in EasyPdkProg.SetBuffer(image))
        {
            session.Command('S', frame);
        }

        Assert.All(session.Answers(), answer => Assert.Equal('A', answer.Type));
    }

    /// <summary>
    /// After every IC command: the supplies and the +15 V off, every line released (PA0 and PA7 too), the interrupts
    /// back on, no contention.
    /// </summary>
    public static void AssertLeftSafe(Session session)
    {
        Assert.False(Supplies.On);
        Assert.False(Supplies.BoostOn);
        Assert.False(session.Board.BoostOn);
        Assert.Equal([0, 0], session.Board.Analog.Step);
        Assert.True(session.Board.Lines.Idle, "a target line is still an output");
        Assert.Equal(0, session.Board.InterruptsOffDepth);
        Assert.Empty(session.Board.Lines.Contentions);
    }

    /// <summary>
    /// The board's supply events with each run of moves of one supply as one: "on", "VDD", "VPP" (a step above 0),
    /// "VDD 0", "VPP 0", "off".
    /// </summary>
    public static List<string> Collapsed(IEnumerable<string> events)
    {
        var kinds = new List<string>();
        foreach (var kind in events.Select(Kind))
        {
            if (kinds.Count == 0 || kinds[^1] != kind)
            {
                kinds.Add(kind);
            }
        }

        return kinds;
    }

    private static string Kind(string text) => text switch
    {
        "boost on" => "on",
        "boost off" => "off",
        "VDD 0" or "VPP 0" => text,
        _ => text[..3],
    };
}
