// Padauk programmer for the classic ESP32 (ESP32-DevKitC and clones; ChipSharp target esp32-devkitc).
// Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE. The protocol follows free-pdk's Easy PDK programmer.
//
// Step 1: easypdkprog finds this programmer and talks to it ('I' the version, 'L' the LEDs, 'B' the button, 'S'/'G'
// the IC buffer); the IC commands answer that they are not supported yet. README.md: wiring, build, the checks.

using PadaukProgrammer;
using PadaukProgrammer.Esp32;

Engine.Reset();
Esp32Board.Start();
UartLink.Open();

var link = new UartLink();
var board = new Esp32Board();
while (true)
{
    Engine.Poll(ref link, ref board);
}
