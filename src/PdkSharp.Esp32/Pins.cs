// PdkSharp. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.

namespace PdkSharp.Esp32;

/// <summary>
/// The classic ESP32 programmer's pins (ESP32-DevKitC and its 30/38-pin clones, ChipSharp target esp32-devkitc), by
/// GPIO number. Kept off the strapping pins (0, 2, 5, 12, 15), the flash pins (6-11) and UART0 (1, 3: the link to the
/// PC through the board's USB bridge). README.md has the wiring.
/// </summary>
internal static class Pins
{
    // ---- the link to the PC: UART0, which the board's USB-to-UART bridge (CP2102 / CH9102 / CH340) puts on USB ----
    public const int HostTx = 1;
    public const int HostRx = 3;
    public const int HostBaud = 115200;

    // ---- LEDs and button (step 1; optional: the firmware runs without them) ----
    public const int Led1 = 4;      // through 330 ohm to an LED's anode, cathode to GND: lit when high
    public const int Led2 = 16;
    public const int Led3 = 17;
    public const int Button = 13;   // a push button to GND; the internal pull-up holds it high when not pressed

    // ---- the analog stage (step 2): README.md has the circuit ----
    public const int VppControl = 25;   // DAC 1 (8 bits) -> the VPP op-amp stage, gain 1 + 20k / 6.8k = 3.94
    public const int VddControl = 26;   // DAC 2 (8 bits) -> the VDD op-amp stage, gain 1 + 20k / 20k = 2
    public const int VddSense = 34;     // ADC1 channel 6 <- VDD / 6 (100k over 20k); input-only pin
    public const int VppSense = 35;     // ADC1 channel 7 <- VPP / 6; input-only pin
    public const int BoostSwitch = 27;  // high = the +15 V on (the switch's NPN through 10k, 10k pull-down at its base)

    // ---- the target's lines (step 3 on), each through 1 kohm with Schottky clamps to 3.3 V and GND ----
    public const int TargetClock = 18;  // PA3 = ICPCK; also the pulse counter's input in calibration
    public const int TargetData = 19;   // PA6 = ICPDA
    public const int TargetPa4 = 21;    // PA4: data to OTP ICs; the calibration step line
    public const int TargetPa0 = 22;    // PA0: run mode, to the target's RX (UART2 TX); an OTP3_1 IC's second clock in 'P'
    public const int TargetPa7 = 23;    // PA7: run mode, from the target's TX (UART2 RX); held low in an OTP3_1 IC's 'P'
}
