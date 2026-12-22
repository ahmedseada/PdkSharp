// PdkSharp for the RP2040 (Raspberry Pi Pico and its Type-C clones) and the RP2350 (Waveshare RP2350-Zero).
// Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE. The protocol follows free-pdk's Easy PDK programmer.
//
// The same engine as the ESP32's, on this board layer: PWM + RC for VDD and VPP, the chip's ADC (or an ADS1115) to
// measure them, the +15 V switch on GPIO7, the pulse counter for calibration, UART1 for run mode; the PC on the chip's
// own USB port (ConsolePort), or on UART0 through an adapter. The README: wiring, build, the checks.

using PdkSharp;
using PdkSharp.Rp2;

Rp2Board.Start();
HostLink.Open();

var link = new HostLink();
var board = new Rp2Board();
Engine.Start(ref board);
while (true)
{
    Engine.Poll(ref link, ref board);
}
