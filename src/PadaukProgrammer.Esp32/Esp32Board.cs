// Padauk programmer. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.

using System;
using ChipSharp.Hardware;

namespace PadaukProgrammer.Esp32;

/// <summary>The classic ESP32 board's LEDs, button and clock, for the engine (step 1).</summary>
internal struct Esp32Board : IBoard
{
    /// <summary>9.1: the classic ESP32 (see Protocol.HardwareMajor).</summary>
    public readonly int HardwareMinor => 1;

    /// <summary>
    /// Sets the pins up: the LEDs as outputs (off), the button as an input with its pull-up, and every pin of the
    /// target and of the analog stage as an input, so that nothing drives the socket or the op-amps (the clock and data
    /// lines pulled down, as the Easy PDK keeps them). Then all LEDs light for 100 ms: a sign the firmware (re)started,
    /// which also shows whether opening the serial port resets the board.
    /// </summary>
    public static void Start()
    {
        Pin.Output(Pins.Led1);
        Pin.Output(Pins.Led2);
        Pin.Output(Pins.Led3);
        Pin.Input(Pins.Button, Pull.Up);

        Pin.Input(Pins.TargetClock, Pull.Down);
        Pin.Input(Pins.TargetData, Pull.Down);
        Pin.Input(Pins.TargetPa4);
        Pin.Input(Pins.TargetPa0);
        Pin.Input(Pins.TargetPa7);
        Pin.Input(Pins.VppControl);
        Pin.Input(Pins.VddControl);

        var board = default(Esp32Board);
        board.SetLeds(0b111);
        Timing.DelayMilliseconds(100);
        board.SetLeds(0);
    }

    public readonly void SetLeds(int mask)
    {
        Pin.Write(Pins.Led1, (mask & 1) != 0);
        Pin.Write(Pins.Led2, (mask & 2) != 0);
        Pin.Write(Pins.Led3, (mask & 4) != 0);
    }

    public readonly bool ButtonPressed() => !Pin.Read(Pins.Button);

    public readonly int Milliseconds => Environment.TickCount;
}
