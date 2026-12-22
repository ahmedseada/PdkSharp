// PdkSharp. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.

using System;
using ChipSharp.Hardware;
using PdkSharp;

namespace PdkSharp.Esp32;

/// <summary>
/// The classic ESP32 board for the engine: its LEDs and button (step 1), and its two supplies (step 2): each an 8-bit
/// DAC into an LM358 stage (VDD x 2 from GPIO26, VPP x 3.94 from GPIO25), measured through a 100k / 20k divider on an
/// ADC1 input (GPIO34, GPIO35), the stages' +15 V behind a switch on GPIO27; and the target's lines (step 3 on: GPIO18
/// to PA3, GPIO19 to PA6, GPIO21 to PA4, GPIO22 to PA0, GPIO23 to PA7, each through 1 kohm with Schottky clamps).
/// README.md has the circuit.
/// </summary>
internal struct Esp32Board : IBoard
{
    // the DACs' reference: the ESP32's 3.3 V (a step is 3.3 V / 255)
    private const int DacMillivolts = 3300;

    // the stages' gains, times 1000: 1 + 20k / 20k, and 1 + 20k / 6.8k
    private const int VddGainThousandths = 2000;
    private const int VppGainThousandths = 3941;

    // the dividers in front of the ADC: (100k + 20k) / 20k
    private const double DividerRatio = 6.0;

    // ESP-IDF's line for ADC1 at 12 dB on the ESP32 (adc_cali_line_fitting): the volts ChipSharp's Adc.Volts gives
    // (raw x 3.0 x Vref / 4096) plus this offset; a reading of 0 means anything below it
    private const double AdcOffsetVolts = 0.142;

    // readings averaged for one measurement
    private const int Samples = 16;

    // the boost switch's PWM (held at 0 or 100 % duty: a level; README "The +15 V switch"): a period of 100 us, so a new
    // level takes the pin within about 0.1 ms (ChipSharp's ESP32 PWM takes a duty at the next period)
    private const int BoostPwmHertz = 10000;

    // how long the +15 V takes to come up once switched on: an MT3608 module behind the switch charging its own output
    // capacitor and the 47 uF at the LM358 from 5 V to 15 V, estimated at about 5 ms from a USB port's 0.5 A (not
    // measured yet: step 2's meter checks); the regulation's own settle check (two readings that agree) covers a slower one
    private const int BoostStartMilliseconds = 10;

    /// <summary>9.1: the classic ESP32 (see Protocol.HardwareMajor).</summary>
    public readonly int HardwareMinor => 1;

    /// <summary>
    /// Sets the pins up: the DACs at 0 V first (the 220k pull-downs held the op-amp inputs at 0 V until now), the boost
    /// switch a PWM output, low (the +15 V off; its 10k pull-down held it off until now), the sense pins as analog
    /// inputs, the LEDs as outputs (off), the button as an input with its pull-up, and every pin of the target as an
    /// input, so that nothing drives the socket (the clock and data lines pulled down, as the Easy PDK keeps them). Then
    /// all LEDs light for 100 ms: a sign the firmware (re)started, which also shows whether opening the serial port
    /// resets the board.
    /// </summary>
    public static void Start()
    {
        Dac.Output(Pins.VppControl);
        Dac.Output(Pins.VddControl);
        Pwm.Output(Pins.BoostSwitch, BoostPwmHertz);
        Adc.Input(Pins.VddSense);
        Adc.Input(Pins.VppSense);

        Pin.Output(Pins.Led1);
        Pin.Output(Pins.Led2);
        Pin.Output(Pins.Led3);
        Pin.Input(Pins.Button, Pull.Up);

        var board = default(Esp32Board);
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

    public readonly int ControlSteps => 256;

    public readonly int FullScaleMillivolts(Supply supply) =>
        DacMillivolts * (supply == Supply.Vdd ? VddGainThousandths : VppGainThousandths) / 1000;

    // easypdkprog 1.3's table needs at most VDD 5.8 V and VPP 11.0 V (the PMS154C's; PFS154/PFS173 9.0 V, PMS150C and
    // PMS171B 10.5 V); an LM358 on 15 V gives about 13 V at most. A request above is refused, never clamped. The one
    // exception is the engine's, not the board's: a PMS150G's write may have VDD up to 6.6 V (Padauk.Pms150gVddMillivolts,
    // this stage's top: the DAC's 3.3 V times 2)
    public readonly int LimitMillivolts(Supply supply) => supply == Supply.Vdd ? 6000 : 11000;

    public readonly void SetControl(Supply supply, int step) =>
        Dac.Write(supply == Supply.Vdd ? Pins.VddControl : Pins.VppControl, step);

    public readonly int MeasureMillivolts(Supply supply)
    {
        var pin = supply == Supply.Vdd ? Pins.VddSense : Pins.VppSense;
        var sum = 0.0;
        for (var i = 0; i < Samples; i++)
        {
            sum += Adc.Volts(pin);
        }

        var volts = sum / Samples;
        return volts <= 0.001 ? 0 : (int)((volts + AdcOffsetVolts) * DividerRatio * 1000 + 0.5);
    }

    public readonly int ReferenceMillivolts => DacMillivolts;

    // GPIO27 drives the +15 V switch: a PWM output held at 100 % duty while on, so that ChipSharp's failure stop drives it
    // low (ChipSharp docs/hardware/pwm.md, "At a fatal stop": every PWM output low), 0 % while off; at reset it is an
    // input and the switch's 10k pull-down keeps the +15 V off. On, it waits for the +15 V to come up. Without a switch
    // wired (a +15 V that is always on) nothing changes but the wait.
    public readonly void BoostSwitch(bool on)
    {
        Pwm.Duty(Pins.BoostSwitch, on ? 1.0 : 0.0);
        if (on)
        {
            Timing.DelayMilliseconds(BoostStartMilliseconds);
        }
    }

    // the DAC, the LM358 (0.3 V/us) with 100 nF on its output, and the divider into the ADC's sampling: 2 ms is ample
    public readonly int SettleMicroseconds => 2000;

    // ADC1 at 12 dB, 16 readings averaged, times the divider's 6: about 10 mV apart for a settled supply
    public readonly int SenseToleranceMillivolts => 10;

    // ChipSharp's Pin.Write at 40 MHz and the delay's own start: 3-4 us in chipsim. With 3, tools\bench.ps1 measures
    // the write pulses at 16-17 and 31-32 us (fpdk.c's loop delays on the Easy PDK's 48 MHz STM32: about 15.6 and 31);
    // 18-19 and 33-35 us without
    public readonly int LineWriteMicroseconds => 3;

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
    // stopped before any IC command, so UART2 does not hold them then)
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

    // ---- calibration: ChipSharp's PulseCounter on PA3 (GPIO18, the ESP32's PCNT), PA4 (GPIO21) gated with it ----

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

    // ---- run mode: UART2 on GPIO22 (TX, to the IC's PA0) and GPIO23 (RX, from its PA7); the IC's speed from
    // Uart.DetectBaud (the ESP32 UART's autobaud hardware times the character), Uart.Close at the end ----

    private const int TargetUartPort = 2;

    public readonly void TargetUartOpen(int baud) => Uart.Open(TargetUartPort, Pins.TargetPa0, Pins.TargetPa7, baud);

    public readonly int TargetDetectBaud(int timeoutMicroseconds) => Uart.DetectBaud(TargetUartPort, timeoutMicroseconds);

    public readonly void TargetUartClose() => Uart.Close(TargetUartPort);

    public readonly int TargetUartRead(Span<byte> buffer) => Uart.Read(TargetUartPort, buffer);

    public readonly void TargetUartWrite(ReadOnlySpan<byte> bytes) => Uart.Write(TargetUartPort, bytes);
}
