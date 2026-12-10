// Padauk programmer. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see Protocol.cs and LICENSE.

using System;

namespace PadaukProgrammer;

/// <summary>The two supplies a programmer makes for the target: its VDD, and VPP on its PA5.</summary>
public enum Supply
{
    Vdd,
    Vpp,
}

/// <summary>
/// What a programmer board has around its microcontroller, as the engine uses it: the LEDs, the button, a millisecond
/// count, and (step 2) the two supplies, each a control output (a DAC, or PWM through a filter) into an op-amp stage
/// whose output the board measures; (step 3) the target's clock and data lines. Later steps add PA4, PA0, PA7 and the
/// pulse counter. A board implements it
/// with a struct; the engine calls it through a generic constraint.
/// </summary>
/// <remarks>
/// The engine regulates each supply itself (<see cref="Supplies"/>): it starts from the board's model (the step for a
/// voltage, from <see cref="FullScaleMillivolts"/>), then corrects with what <see cref="MeasureMillivolts"/> reads. So
/// the board only drives and measures; it never decides a voltage.
/// </remarks>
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

    // ---- the supplies (step 2) ----

    /// <summary>How many steps a control output has: 256 for an 8-bit DAC (steps 0 to 255).</summary>
    int ControlSteps { get; }

    /// <summary>The stage's output at the highest step, as the board's design says (the model the regulation starts from).</summary>
    int FullScaleMillivolts(Supply supply);

    /// <summary>The most this board lets the engine set (a request above is refused).</summary>
    int LimitMillivolts(Supply supply);

    /// <summary>Sets the control output of <paramref name="supply"/> to <paramref name="step"/> (0 to ControlSteps - 1).</summary>
    void SetControl(Supply supply, int step);

    /// <summary>The stage's output, measured (through the board's divider and ADC), in millivolts.</summary>
    int MeasureMillivolts(Supply supply);

    /// <summary>What 'U' reports as the reference: the board's measurement reference, in millivolts (3300 on the ESP32).</summary>
    int ReferenceMillivolts { get; }

    /// <summary>
    /// How long a stage takes to settle after its control output changes, in microseconds (a DAC: under a millisecond; PWM
    /// through an RC filter: milliseconds). The regulation also confirms it by measuring (see <see cref="Supplies"/>).
    /// </summary>
    int SettleMicroseconds { get; }

    /// <summary>
    /// How far apart two measurements of a settled supply can be (the measurement's step and noise), in millivolts: the
    /// regulation's closeness when the control's steps are finer than that (a 12-bit PWM's).
    /// </summary>
    int SenseToleranceMillivolts { get; }

    /// <summary>
    /// What one write of a target line (<see cref="ClockWrite"/>, <see cref="Pa4Write"/>) costs on this board, in
    /// microseconds: the timed write pulses wait that much less, so that they last what fpdk.c's do (15 us a flash
    /// write pulse, 30 us an OTP one). 0 when it is well under a microsecond.
    /// </summary>
    int LineWriteMicroseconds { get; }

    /// <summary>Waits <paramref name="microseconds"/>.</summary>
    void DelayMicroseconds(int microseconds);

    // ---- the target's lines (step 3): ICPCK (PA3, the clock) and ICPDA (PA6, the data) ----

    /// <summary>Every target line an input, the clock and data lines pulled down: nothing drives the socket.</summary>
    void TargetLinesIdle();

    /// <summary>The clock line an output, low.</summary>
    void ClockOutput();

    /// <summary>Drives the clock line high or low (it is an output).</summary>
    void ClockWrite(bool high);

    /// <summary>The data line an output, low.</summary>
    void DataOutput();

    /// <summary>The data line an input, pulled down (the IC drives it).</summary>
    void DataInput();

    /// <summary>Drives the data line high or low (it is an output).</summary>
    void DataWrite(bool high);

    /// <summary>The data line's level (it is an input).</summary>
    bool DataRead();

    /// <summary>Turns the interrupts off; returns what <see cref="InterruptsRestore"/> needs.</summary>
    int InterruptsOff();

    /// <summary>Turns them back as they were before <see cref="InterruptsOff"/>.</summary>
    void InterruptsRestore(int state);

    // ---- PA4 as an OTP IC's data input (step 6) ----

    /// <summary>PA4 an output, low.</summary>
    void Pa4Output();

    /// <summary>Drives PA4 high or low (it is an output).</summary>
    void Pa4Write(bool high);

    // ---- calibration (step 4): PA3 counted, PA4 gated in step with it, PA0 read ----

    /// <summary>PA3 an input whose rising edges the board counts (the IC drives it in its calibration loop).</summary>
    void CounterOpen();

    /// <summary>Waits <paramref name="microseconds"/> and returns PA3's rising edges in exactly that time.</summary>
    int CounterMeasure(int microseconds);

    /// <summary>
    /// From a falling edge of PA3, holds PA4 high until <paramref name="periods"/> more falling edges have passed, so that
    /// the IC's loop sees it high in exactly that many passes; PA4 an output, low, before and after. False when PA3 had
    /// no edge for <paramref name="timeoutMicroseconds"/>.
    /// </summary>
    bool CounterGate(int periods, int timeoutMicroseconds);

    /// <summary>PA3 no longer counted (an input still).</summary>
    void CounterClose();

    /// <summary>PA0's level (an input: the bandgap calibration's comparator output).</summary>
    bool Pa0Read();

    // ---- run mode (step 5): the IC's serial port, its PA7 sending (the board's RX), its PA0 receiving (the board's TX) ----

    /// <summary>The board's UART on PA7 (RX) and PA0 (TX) at <paramref name="baud"/>, 8N1.</summary>
    void TargetUartOpen(int baud);

    /// <summary>
    /// Waits up to <paramref name="timeoutMicroseconds"/> for the IC's next character on the open UART, finds the IC's
    /// speed from it and runs the UART at that speed (ChipSharp's <c>Uart.DetectBaud</c>: the standard speed within 3 %
    /// of the one measured, else that one); the character itself is dropped. 0 when none came: the speed stays.
    /// </summary>
    int TargetDetectBaud(int timeoutMicroseconds);

    /// <summary>Stops the UART and releases its pins (inputs, no pull); nothing when it is not open.</summary>
    void TargetUartClose();

    /// <summary>The bytes the IC sent, as many as fit; 0 when none. Never waits.</summary>
    int TargetUartRead(Span<byte> buffer);

    /// <summary>Sends <paramref name="bytes"/> to the IC.</summary>
    void TargetUartWrite(ReadOnlySpan<byte> bytes);
}
