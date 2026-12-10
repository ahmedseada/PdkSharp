// Padauk programmer. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see Protocol.cs and LICENSE.

namespace PadaukProgrammer;

/// <summary>
/// What a programmer board has around its microcontroller, as the engine uses it. Step 1: the LEDs, the button and a
/// millisecond count; later steps add the control voltages (VDD, VPP), their measurement, the target's lines and the
/// pulse counter. A board implements it with a struct; the engine calls it through a generic constraint.
/// </summary>
public interface IBoard
{
    /// <summary>The minor part of the hardware number 'I' reports (9.n): which board this is.</summary>
    int HardwareMinor { get; }

    /// <summary>Lights the LEDs whose bits are set in <paramref name="mask"/> (bit 0 LED 1, bit 1 LED 2, bit 2 LED 3).</summary>
    void SetLeds(int mask);

    /// <summary>True while the button is pressed.</summary>
    bool ButtonPressed();

    /// <summary>A count of milliseconds that goes up by one each millisecond (it may wrap around).</summary>
    int Milliseconds { get; }
}
