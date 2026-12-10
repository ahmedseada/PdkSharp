// Padauk programmer. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.
//
// The board layer the RP2040 (Pico) and RP2350 (RP2350-Zero) programmers share; each board project has its Pins.cs.

using System;
using ChipSharp.Hardware;
using PadaukProgrammer;
#if ADS1115
using ChipSharp.Components;
#endif

namespace PadaukProgrammer.Rp2;

/// <summary>
/// An RP2040 or RP2350 board for the engine: its LEDs and button; its two supplies, each PWM (30 kHz, 4096 steps)
/// through a two-pole RC filter (4.7k / 100 nF twice) into an LM358 stage, measured through a 100k / 20k divider on the
/// chip's ADC (or, built with -p:Sense=ads1115, on an ADS1115); the target's lines; the pulse counter on PA3 with PA4
/// as its gate's output; and the target's serial port on UART1. README.md has the circuit and the pin maps.
/// </summary>
internal struct Rp2Board : IBoard
{
    // the PWM's frequency: 125 MHz (RP2040) or 150 MHz (RP2350) / 30 kHz gives 4166 or 5000 counts, 4096 steps used
    private const int PwmHertz = 30000;
    private const int Steps = 4096;

    private const int ReferenceMillivoltsValue = 3300;
    private const int VddGainThousandths = 2000;   // 1 + 20k / 20k
    private const int VppGainThousandths = 3941;   // 1 + 20k / 6.8k
    private const double DividerRatio = 6.0;       // (100k + 20k) / 20k
    private const int Samples = 16;

    private const int TargetUartPort = 1;

#if ADS1115
    private static Ads1115 _adc;
#endif

    public readonly int HardwareMinor => Pins.HardwareMinor;

    /// <summary>
    /// Sets the pins up: both PWM outputs at 0 (the 220k pull-downs held the op-amps' inputs at 0 V until now), the sense
    /// inputs, the LEDs (off), the button (pull-up), every target line an input; then all LEDs on for 100 ms (a restart
    /// shows).
    /// </summary>
    public static void Start()
    {
        Pwm.Output(Pins.VppControl, PwmHertz);
        Pwm.Output(Pins.VddControl, PwmHertz);
        Pwm.Duty(Pins.VppControl, 0);
        Pwm.Duty(Pins.VddControl, 0);
#if ADS1115
        I2c.Open(Pins.I2cBus, Pins.I2cSda, Pins.I2cScl, 400000);
        // +-2.048 V: the /6 dividers give 1.83 V at the boards' 11 V limit (10.5 V, the most the table asks: 1.75 V)
        _adc = new Ads1115(Pins.I2cBus, range: 2048);
        _adc.Open();
#else
        Adc.Input(Pins.VddSense);
        Adc.Input(Pins.VppSense);
#endif
        Pin.Output(Pins.Led1);
        Pin.Output(Pins.Led2);
        Pin.Output(Pins.Led3);
        Pin.Input(Pins.Button, Pull.Up);

        var board = default(Rp2Board);
        board.TargetLinesIdle();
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

    // ---- the supplies ----

    public readonly int ControlSteps => Steps;

    public readonly int FullScaleMillivolts(Supply supply) =>
        ReferenceMillivoltsValue * (supply == Supply.Vdd ? VddGainThousandths : VppGainThousandths) / 1000;

    public readonly int LimitMillivolts(Supply supply) => supply == Supply.Vdd ? 6000 : 11000;

    public readonly void SetControl(Supply supply, int step) =>
        Pwm.Duty(supply == Supply.Vdd ? Pins.VddControl : Pins.VppControl, step / (double)(Steps - 1));

    public readonly int MeasureMillivolts(Supply supply)
    {
#if ADS1115
        // channel 0: VDD / 6, channel 1: VPP / 6; one conversion (about 8 ms at the driver's 128 samples a second)
        var millivolts = _adc.Millivolts(supply == Supply.Vdd ? 0 : 1);
        return millivolts == int.MinValue ? 0 : (int)(millivolts * DividerRatio);
#else
        var pin = supply == Supply.Vdd ? Pins.VddSense : Pins.VppSense;
        var sum = 0.0;
        for (var i = 0; i < Samples; i++)
        {
            sum += Adc.Volts(pin);
        }

        return (int)(sum / Samples * DividerRatio * 1000 + 0.5);
#endif
    }

    public readonly int ReferenceMillivolts => ReferenceMillivoltsValue;

    // two RC poles of 0.47 ms: about 3 ms to 1 %, 5 ms to 0.1 %; the regulation confirms it by measuring
    public readonly int SettleMicroseconds => 5000;

#if ADS1115
    public readonly int SenseToleranceMillivolts => 5;
#else
    // the RP2's 12-bit ADC, 16 readings averaged, times the divider's 6
    public readonly int SenseToleranceMillivolts => 15;
#endif

    public readonly void DelayMicroseconds(int microseconds) => Timing.DelayMicroseconds(microseconds);

    // ---- the target's lines ----

    public readonly void TargetLinesIdle()
    {
        Pin.Input(Pins.TargetClock, Pull.Down);
        Pin.Input(Pins.TargetData, Pull.Down);
        Pin.Input(Pins.TargetPa4);
        Pin.Input(Pins.TargetPa0);
        Pin.Input(Pins.TargetPa7);
    }

    public readonly void ClockOutput()
    {
        Pin.Write(Pins.TargetClock, false);
        Pin.Output(Pins.TargetClock);
    }

    public readonly void ClockWrite(bool high) => Pin.Write(Pins.TargetClock, high);

    public readonly void DataOutput()
    {
        Pin.Write(Pins.TargetData, false);
        Pin.Output(Pins.TargetData);
    }

    public readonly void DataInput() => Pin.Input(Pins.TargetData, Pull.Down);

    public readonly void DataWrite(bool high) => Pin.Write(Pins.TargetData, high);

    public readonly bool DataRead() => Pin.Read(Pins.TargetData);

    public readonly void Pa4Output()
    {
        Pin.Write(Pins.TargetPa4, false);
        Pin.Output(Pins.TargetPa4);
    }

    public readonly void Pa4Write(bool high) => Pin.Write(Pins.TargetPa4, high);

    public readonly int InterruptsOff() => Interrupts.Off();

    public readonly void InterruptsRestore(int state) => Interrupts.Restore(state);

    // ---- calibration: ChipSharp's PulseCounter on PA3, PA4 as the gate's output ----

    public readonly void CounterOpen()
    {
        Pin.Input(Pins.TargetClock, Pull.Down);
        PulseCounter.Open(Pins.TargetClock);
    }

    public readonly int CounterMeasure(int microseconds) => PulseCounter.Measure(Pins.TargetClock, microseconds);

    public readonly bool CounterGate(int periods, int timeoutMicroseconds) =>
        PulseCounter.Gate(Pins.TargetClock, Pins.TargetPa4, periods, timeoutMicroseconds);

    public readonly void CounterClose() => PulseCounter.Close(Pins.TargetClock);

    public readonly bool Pa0Read() => Pin.Read(Pins.TargetPa0);

    // ---- run mode: UART1 (TX to the IC's PA0, RX from its PA7); the speed from Pin.PulseIn (ChipSharp's Uart has no
    // autobaud), the pins taken back by TargetLinesIdle's Pin.Input (it has no close) ----

    public readonly int TargetLowPulse(int timeoutMicroseconds) => Pin.PulseIn(Pins.TargetPa7, false, timeoutMicroseconds);

    public readonly void TargetUartOpen(int baud) => Uart.Open(TargetUartPort, Pins.TargetPa0, Pins.TargetPa7, baud);

    public readonly int TargetUartRead(Span<byte> buffer) => Uart.Read(TargetUartPort, buffer);

    public readonly void TargetUartWrite(ReadOnlySpan<byte> bytes) => Uart.Write(TargetUartPort, bytes);
}
