// Padauk programmer for the classic ESP32 (ESP32-DevKitC and clones; ChipSharp target esp32-devkitc).
// Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE. The protocol follows free-pdk's Easy PDK programmer.
//
// Steps 1-6: easypdkprog finds this programmer and talks to it ('I' the version, 'L' the LEDs, 'B' the button,
// 'S'/'G' the IC buffer), 'O'/'U' set and measure VDD and VPP (tools\meter.ps1), 'P', 'R', 'Z', 'E', 'W', 'V'
// program flash and OTP ICs (the PFS154, the PMS150C), 'C' calibrates them, 'X'/'Q'/'D' run them with their serial
// port forwarded.
// README.md: wiring, build, the checks.

using PadaukProgrammer;
using PadaukProgrammer.Esp32;

Esp32Board.Start();
UartLink.Open();

var link = new UartLink();
var board = new Esp32Board();
Engine.Start(ref board);
while (true)
{
    Engine.Poll(ref link, ref board);
}
