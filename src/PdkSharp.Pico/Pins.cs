// PdkSharp. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.

namespace PdkSharp.Rp2;

/// <summary>
/// The Raspberry Pi Pico programmer's pins (RP2040; a Type-C clone the same), by GPIO number. The README has the wiring.
/// RP2040 pins are not 5 V tolerant: every target line goes through 1 kohm with Schottky clamps.
/// </summary>
internal static class Pins
{
    /// <summary>9.2: the RP2040 Pico (see Protocol.HardwareMajor).</summary>
    public const int HardwareMinor = 2;

    // ---- the link to the PC: the chip's own USB, or UART0 through a USB-UART adapter (-p:Link=uart) ----
    public const int HostTx = 0;
    public const int HostRx = 1;

    // ---- the supplies: PWM slice 1 (A and B, one frequency) into the RC filters; the dividers into the ADC ----
    public const int VppControl = 2;    // PWM 1A -> RC -> the VPP stage (x 3.94)
    public const int VddControl = 3;    // PWM 1B -> RC -> the VDD stage (x 2)
    public const int VddSense = 26;     // ADC0 <- VDD / 6
    public const int VppSense = 27;     // ADC1 <- VPP / 6
    public const int I2cBus = 0;        // the ADS1115 instead (-p:Sense=ads1115): its A0 <- VDD / 6, A1 <- VPP / 6
    public const int I2cSda = 4;
    public const int I2cScl = 5;
    public const int BoostSwitch = 7;   // PWM 3B: high = the +15 V on (the switch's NPN through 10k, 10k pull-down at its base)

    // ---- LEDs and button ----
    public const int Led1 = 25;         // the Pico's own LED
    public const int Led2 = 14;         // through 330 ohm to an LED, to GND
    public const int Led3 = 15;
    public const int Button = 6;        // to GND; the internal pull-up

    // ---- the target's lines, each through 1 kohm with Schottky clamps to 3.3 V and GND ----
    public const int TargetPa0 = 8;     // UART1 TX -> the IC's PA0 (run mode); an OTP3_1 IC's second clock in 'P'
    public const int TargetPa7 = 9;     // UART1 RX <- the IC's PA7 (run mode); held low in an OTP3_1 IC's 'P'
    public const int TargetClock = 10;  // PA3 = ICPCK; the pulse counter's input in calibration
    public const int TargetData = 11;   // PA6 = ICPDA
    public const int TargetPa4 = 12;    // PA4: an OTP IC's data input; the calibration gate's output
}
