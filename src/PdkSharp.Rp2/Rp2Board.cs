// PdkSharp. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.
//
// The board layer the RP2040 (Pico) and RP2350 (RP2350-Zero) programmers share; each board project has its Pins.cs.

using System;
using ChipSharp.Hardware;
using PdkSharp;
#if ADS1115
using ChipSharp.Components;
#endif

namespace PdkSharp.Rp2;

/// <summary>
/// An RP2040 or RP2350 board for the engine: its LEDs and button; its two supplies, each PWM (30 kHz, 4096 steps)
/// through a two-pole RC filter (4.7k / 100 nF twice) into an LM358 stage, measured through a 100k / 20k divider on the
/// chip's ADC (or, built with -p:Sense=ads1115, on an ADS1115); the switch of the stages' +15 V on GPIO7; the target's
/// lines; the pulse counter on PA3 with PA4 as its gate's output; and the target's serial port on UART1. The README has
/// the circuit and the pin maps.
/// </summary>
internal struct Rp2Board : IBoard
{
    // the supplies' PWM: 125 MHz (RP2040) or 150 MHz (RP2350) / 30 kHz gives 4167 or 5000 counts a period, of which
    // 4096 steps are used; both supplies on one slice (GPIO2 and GPIO3: slice 1, one frequency)
    private const int PwmHertz = 30000;
    private const int Steps = 4096;

    // the PWM's high level and the ADC's reference: the board's 3.3 V
    private const int ReferenceMillivoltsValue = 3300;

    // the RC filter's DC loss into the stage's 220k pull-down: 220k / (220k + 4.7k + 4.7k), times 1000
    private const int FilterThousandths = 959;

    // the stages' gains, times 1000: 1 + 20k / 20k, and 1 + 20k / 6.8k (the ESP32's stages)
    private const int VddGainThousandths = 2000;
    private const int VppGainThousandths = 3941;

    // the dividers in front of the ADC (or the ADS1115): (100k + 20k) / 20k
    private const int DividerRatio = 6;

    // readings of the chip's ADC averaged for one measurement
    private const int Samples = 16;

    // the ADS1115's data rate: a reading in about 1.3 ms (Ads1115.ConversionMicroseconds(860): 1280 us)
    private const int Ads1115SamplesPerSecond = 860;

    // the +15 V switch's PWM (held at 0 or 100 % duty: a level, so that ChipSharp's failure stop drives it low): a
    // period of 100 us, so a new level takes the pin within about 0.1 ms (the RP2's PWM takes a level at the end of a
    // period: ChipSharp's rp2040_pwm.c and rp2350_pwm.c, CC double-buffered). GPIO7 is slice 3's B output; GPIO6, the
    // button, is its A output but stays a plain input
    private const int BoostPwmHertz = 10000;

    // how long the +15 V takes to come up once switched on: an MT3608 module behind the switch charging its own output
    // capacitor and the 47 uF at the LM358 from the board's 5 V (VBUS) to 15 V, estimated at about 5 ms (as on the
    // ESP32; not measured yet: the meter checks); the regulation's own settle check (two readings that agree) covers a
    // slower one
    private const int BoostStartMilliseconds = 10;

    // run mode: UART1, TX on PA0 (GPIO8), RX on PA7 (GPIO9)
    private const int TargetUartPort = 1;

#if ADS1115
    private static Ads1115 _adc;
#endif

    public readonly int HardwareMinor => Pins.HardwareMinor;

    /// <summary>
    /// Sets the pins up: both supplies' PWM outputs at 0 first (the 220k pull-downs held the op-amps' inputs at 0 V until
    /// now), the +15 V switch a PWM output, low (its 10k pull-down held it off until now), the sense inputs (or the
    /// ADS1115), the LEDs (off), the button (pull-up), every target line an input; then all LEDs on for 100 ms (a
    /// restart shows).
    /// </summary>
    public static void Start()
    {
        Pwm.Output(Pins.VppControl, PwmHertz);
        Pwm.Output(Pins.VddControl, PwmHertz);
        Pwm.Output(Pins.BoostSwitch, BoostPwmHertz);
#if ADS1115
        I2c.Open(Pins.I2cBus, Pins.I2cSda, Pins.I2cScl, 400000);
        // +-2.048 V: the /6 dividers give 1.83 V at the boards' 11 V limit (10.5 V, the most the table asks: 1.75 V).
        // An ADS1115 that does not answer reads int.MinValue, taken as 0 V: every supply then fails its first check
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

    // the PWM's 3.3 V through the filter's divider, times the stage's gain: VDD 6.33 V, VPP 12.47 V at the top step
    public readonly int FullScaleMillivolts(Supply supply) =>
        ReferenceMillivoltsValue * FilterThousandths / 1000 * (supply == Supply.Vdd ? VddGainThousandths : VppGainThousandths) / 1000;

    // easypdkprog 1.3's table needs at most VDD 5.8 V and VPP 11.0 V; a request above is refused, never clamped (as on
    // the ESP32). A PMS150G's write may ask up to 6.6 V (the engine's Padauk.Pms150gVddMillivolts); a request above this
    // stage's 6.33 V top (ChipSharp asks 6.5 V) stops at the top step short of it, and the write fails before its first
    // pulse, nothing written
    public readonly int LimitMillivolts(Supply supply) => supply == Supply.Vdd ? 6000 : 11000;

    public readonly void SetControl(Supply supply, int step) =>
        Pwm.Duty(supply == Supply.Vdd ? Pins.VddControl : Pins.VppControl, step / (double)(Steps - 1));

    public readonly int MeasureMillivolts(Supply supply)
    {
#if ADS1115
        // channel 0: VDD / 6, channel 1: VPP / 6; one conversion at 860 samples a second, scaled from the raw reading
        // (32768 = the range, 2048 mV) so that a step is 0.375 mV after the divider's 6, not the 6 mV whole millivolts
        // would give (at most 32767 x 2048 x 6: well inside an int)
        var raw = _adc.Read(supply == Supply.Vdd ? 0 : 1, Ads1115SamplesPerSecond);
        return raw == int.MinValue ? 0 : raw * _adc.Range * DividerRatio / 32768;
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

    // GPIO7 drives the +15 V switch (the ESP32's circuit): a PWM output held at 100 % duty while on, so that ChipSharp's
    // failure stop drives it low (rp2040_pwm.c and rp2350_pwm.c, chipsharp_outputs_off: every PWM output low), 0 % while
    // off; at reset it is an input and the switch's 10k pull-down keeps the +15 V off. On, it waits for the +15 V to come
    // up. The switch is optional on either board, as on the ESP32: without it wired (a +15 V that is always on) GPIO7
    // drives nothing, and only the wait remains
    public readonly void BoostSwitch(bool on)
    {
        Pwm.Duty(Pins.BoostSwitch, on ? 1.0 : 0.0);
        if (on)
        {
            Timing.DelayMilliseconds(BoostStartMilliseconds);
        }
    }

    // two RC poles of 0.47 ms: about 3 ms to 1 %, 5 ms to 0.1 %; the regulation confirms it by measuring
    public readonly int SettleMicroseconds => 5000;

#if ADS1115
    // one ADS1115 reading at +-2.048 V (62.5 uV a step, a few steps of noise at 860 a second), times the divider's 6:
    // 0.375 mV a step, well inside 5 mV
    public readonly int SenseToleranceMillivolts => 5;
#else
    // the RP2's 12-bit ADC (0.8 mV a step), 16 readings averaged, times the divider's 6
    public readonly int SenseToleranceMillivolts => 15;
#endif

    // a Pin.Write is about 0.15 us on the RP2040 (rp2040js, the hosts study's probe): nothing to take off the pulses
    public readonly int LineWriteMicroseconds => 0;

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

    // the level first, then the direction: the line never shows a high on the way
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

    // PA0 and PA7 as outputs only in an OTP3_1 IC's probe (TargetLinesIdle makes them inputs again; run mode is
    // stopped before any IC command, so UART1 does not hold them then)
    public readonly void Pa0Output()
    {
        Pin.Write(Pins.TargetPa0, false);
        Pin.Output(Pins.TargetPa0);
    }

    public readonly void Pa0Write(bool high) => Pin.Write(Pins.TargetPa0, high);

    public readonly void Pa7Output()
    {
        Pin.Write(Pins.TargetPa7, false);
        Pin.Output(Pins.TargetPa7);
    }

    public readonly int InterruptsOff() => Interrupts.Off();

    public readonly void InterruptsRestore(int state) => Interrupts.Restore(state);

    // ---- calibration: ChipSharp's PulseCounter on PA3 (a PIO state machine counts: PIO1 on the RP2040, PIO2 on the
    // RP2350), PA4 gated with it ----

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

    // ---- run mode: UART1 on GPIO8 (TX, to the IC's PA0) and GPIO9 (RX, from its PA7); the IC's speed from
    // Uart.DetectBaud (the runtime times the character's edges on SysTick: rp2040_uart.c, rp2350_uart.c), Uart.Close at
    // the end ----

    public readonly void TargetUartOpen(int baud) => Uart.Open(TargetUartPort, Pins.TargetPa0, Pins.TargetPa7, baud);

    public readonly int TargetDetectBaud(int timeoutMicroseconds) => Uart.DetectBaud(TargetUartPort, timeoutMicroseconds);

    public readonly void TargetUartClose() => Uart.Close(TargetUartPort);

    public readonly int TargetUartRead(Span<byte> buffer) => Uart.Read(TargetUartPort, buffer);

    public readonly void TargetUartWrite(ReadOnlySpan<byte> bytes) => Uart.Write(TargetUartPort, bytes);
}
