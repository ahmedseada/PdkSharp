# Padauk programmer (built with ChipSharp)

A programmer for Padauk microcontrollers (the PFS154 first) whose firmware is written in C# and compiled with
[ChipSharp](../ChipSharp) for ordinary microcontroller boards. It speaks the protocol of free-pdk's **Easy PDK
programmer**, so free-pdk's own host tool, `easypdkprog`, and `chipsharp flash -t pfs154-bare` drive it as they drive
an Easy PDK.

**Status: step 2 of 6.** The link works: easypdkprog finds the programmer and reads its version; the LEDs, the button
and the IC buffer answer. Step 2 adds the supplies: 'O' sets VDD and VPP, regulated against their measurement, and
'U' reads them back (`tools\meter.ps1`). It does not touch a Padauk chip yet: every IC command answers "not
supported". The engine is tested on the PC; the ESP32 firmware of step 2 needs ChipSharp's `Dac` (being added to
ChipSharp), step 1's was checked in ChipSharp's simulator; **nothing has run on a real board yet.** Never put a chip
in the socket before step 2's meter checks have passed with an empty socket.

| Step | What | State |
|---|---|---|
| 1 | Repository, architecture, the link: 'I' version, 'L' LEDs, 'B' button, 'S'/'G' buffer, on the classic ESP32 | done (simulator) |
| 2 | Control voltages ('O'/'U' and the closed loop): DACs, the op-amp stage, voltage sense; meter checks, no chip | engine and tests done; the ESP32 build waits for ChipSharp's `Dac` |
| 3 | 'P' probe, 'R' read, 'Z' blank check, 'E' erase, 'W' write, 'V' verify on a PFS154 | |
| 4 | 'C' calibration (needs ChipSharp's `PulseCounter`) | |
| 5 | 'X'/'Q'/'D' run mode: the target's serial port to the PC | |
| 6 | OTP chips (PMS150C) | |
Later boards: the RP2350-Zero and RP2040 Pico (USB, needs ChipSharp's `ConsolePort`), the ESP32-S3/C6/C5.

## Credits and licence

This firmware follows free-pdk's work closely, and is therefore GPL-3.0 like it:

- **free-pdk/easy-pdk-programmer-software** (https://github.com/free-pdk/easy-pdk-programmer-software): the Easy PDK
  firmware (Firmware/source/Src: fpdkusb.c, fpdk.c, fpdkproto.h) and the host tool easypdkprog, Copyright (C)
  2019-2020 freepdk (https://free-pdk.github.io), GPL-3.0. The protocol's framing, commands, error codes and IC buffer
  (src/PadaukProgrammer.Engine) follow it; the Padauk sequences of later steps will follow fpdk.c.
- **free-pdk/easy-pdk-programmer-hardware** (Rev 1.2 schematic): the analog stage below copies its design.
- **"Clean room analysis of the PMS150C/PFS154 programming sequence" v0.4** (cpldcpu, free-pdk/fppa-pdk-documentation),
  and everyone on the EEVblog and mikrocontroller.net threads who reverse-engineered the Padauk programming protocol.

Copyright (C) 2026 Ahmed Seada. This program is free software: you can redistribute it and/or modify it under the
terms of the GNU General Public License as published by the Free Software Foundation, either version 3 of the License,
or (at your option) any later version. See [LICENSE](LICENSE). ChipSharp itself (referenced, not included) is
Apache-2.0, which GPL-3.0 code may use.

## How it is built

```
src/PadaukProgrammer.Engine   the engine, the same on every board: frames, commands, the IC buffer (later the Padauk
                              sequences). Plain C#, no reference to ChipSharp: the tests run it on the PC.
src/PadaukProgrammer.Esp32    the classic ESP32's firmware: its board layer (Pins.cs, Esp32Board.cs, UartLink.cs) and
                              Program.cs, the main loop. References the engine and ChipSharp.Hardware.
tests/PadaukProgrammer.Tests  the engine on the PC with a fake link and a fake board (xUnit)
tools/                        setup-chipsharp.ps1, build.ps1, emulator-check.ps1, link-test.ps1
```

- A board gives the engine two structs: an `IHostLink` (bytes to and from the PC, as they are) and an `IBoard` (LEDs,
  button, milliseconds; the two supplies' control outputs, their model and limits, their measurement and settle time;
  later the target's lines and the pulse counter). The engine's
  `Engine.Poll<TLink, TBoard>(ref link, ref board)` is generic over them with `struct` constraints, so ChipSharp
  compiles one copy per board with direct calls (no interfaces at run time, no heap), and the tests pass fakes.
- The engine keeps its state in static fields (one programmer per firmware; the 8 KB IC buffer is a static array in
  RAM). `Engine.Reset()` starts it afresh (the tests run one at a time).
- A board's main loop is `Engine.Start(ref board);` then `while (true) Engine.Poll(ref link, ref board);`.

### The supplies (step 2)
- `Supplies.Set` regulates a supply against its measurement: it starts at the board model's step for 90 % of the
  voltage, then moves up by 80 % of the distance left (with the volts per step it has seen) until it is within one step
  **below** the request, so it is never left above it as the board measures it. It never goes past the model's step
  for 108 % of the request, and a first measurement under half of what the model expects stops it at once: a missing
  +15 V, a broken stage or a divider that reads low cannot push the output far above the request.
- A request above the board's limits (the ESP32: VDD 6.0 V, VPP 11.0 V; easypdkprog's table needs at most 5.8 V and
  10.5 V), or one not reached that way, switches both supplies off and answers 'E'.
- The supplies are off at start (`Engine.Start`), after any failure, and when the PC has sent nothing for 5 s (the Easy
  PDK keeps an 'O''s voltages after its port closes; a board behind a UART bridge cannot see the close). All LEDs are
  lit while a supply is on.
- The ESP32 measures through its ADC1 with ESP-IDF's line for 12 dB (ChipSharp's `Adc.Volts` plus 142 mV), 16
  readings averaged, and waits 2 ms after each change. The ESP32's ADC is accurate to a few percent only: the meter
  checks below find out how far; the ADS1115 is the fix if it is too far.

### Versions ('I')
`FREE-PDK EASY PROG - HW:9.1 SW:0.2 PROTO:1.3`. easypdkprog accepts a programmer only with **PROTO 1.3** exactly; HW
and SW it only prints. **HW 9.n** marks this repository's programmers, far from the Easy PDK boards' 1.x, with n the
board (1 = the classic ESP32; the next boards 2, 3, ...); **SW 0.n** is this firmware at step n (0.2 now), going up with the steps.

### Talking to easypdkprog
- easypdkprog opens the port at 115200, raises DTR, empties its input and sends 'I', then waits **50 ms** for the
  answer. The ESP32 answers within a fraction of a millisecond (the 48-byte answer then takes 4.2 ms on the wire).
- The Easy PDK (a USB device) forgets a half-received frame when the PC opens the port; behind a USB-UART bridge the
  ESP32 cannot see that, so a frame left unfinished for 25 ms is dropped instead (easypdkprog never pauses inside a
  frame).
- DTR coming on does not reset an ESP32-DevKitC: its auto-reset circuit resets the chip only while RTS is on and DTR
  off. Whether a given PC leaves RTS on when easypdkprog opens the port is what the board check below finds out: the
  LEDs flash for 100 ms whenever the firmware starts.
- Commands of later steps answer so that easypdkprog stops cleanly: 'P', 'Z', 'E', 'R', 'W', 'V' with the result
  0xFFFF ("ERROR: unknown" / "FPDK_ERROR: unknown"), 'C', 'X' with an error frame ("Calibration failed", "Could not
  start IC"), 'Q' with an ack; 'D' gets no answer, as on the Easy PDK.

## Build, test, check in the simulator

Needs the .NET 10 SDK, the ChipSharp checkout next to this folder (`..\ChipSharp`, or `-p:ChipSharpRoot=<folder>\`)
and its ESP32 toolchain (`chipsharp setup -t esp32-devkitc`).

```
powershell -ExecutionPolicy Bypass -File tools\setup-chipsharp.ps1     # chipsharp + chipsim from ..\ChipSharp into .tools\
dotnet test tests\PadaukProgrammer.Tests                               # the engine on the PC
powershell -ExecutionPolicy Bypass -File tools\build.ps1               # the ESP32 firmware
powershell -ExecutionPolicy Bypass -File tools\emulator-check.ps1      # the firmware in chipsim esp32, byte for byte
```

`setup-chipsharp.ps1` installs the tool into `.tools\chipsharp` (a local .NET tool, not the global one) and records the
ChipSharp commit in `.tools\chipsharp-commit.txt`: the tool must come from the same ChipSharp commit as the
ChipSharp.Hardware the projects reference (step 1 was built with ChipSharp 539fd36). Once ChipSharp's new APIs are
released, the projects switch to `<PackageReference Include="ChipSharp.Hardware" Version="0.3.0" />` and the released
tool.

Step 1's numbers: the ESP32 image is 12 KB (iram 9.9 KB of 128 KB, dram 10.8 KB of 192 KB with the 8 KB IC buffer).
Step 2's ESP32 firmware uses ChipSharp's `Dac`, which is being added to ChipSharp: it builds once that is in the
ChipSharp checkout (and the tool rebuilt with `tools\setup-chipsharp.ps1`).

## The classic ESP32 board (ESP32-DevKitC and its 30/38-pin clones, ChipSharp target `esp32-devkitc`)

### Step 1 wiring
Nothing but the USB cable: the link is UART0 through the board's USB-UART bridge. Optional, to see 'L' and 'B' work:

| ESP32 | to |
|---|---|
| GPIO4, GPIO16, GPIO17 | each through 330 ohm to an LED's anode (LED 1, 2, 3), cathodes to GND |
| GPIO13 | a push button to GND (the internal pull-up holds it high) |

Do not use the BOOT button (GPIO0) as the button: with DTR on and RTS off the board's auto-reset circuit holds GPIO0
low.

### Pin map (all steps)
| GPIO | Use | Step |
|---|---|---|
| 1, 3 | UART0 TX/RX: the link to the PC through the USB bridge | 1 |
| 4, 16, 17 | LED 1, 2, 3 (high = lit) | 1 |
| 13 | button (to GND, pull-up) | 1 |
| 25 | DAC 1 -> VPP op-amp stage | 2 |
| 26 | DAC 2 -> VDD op-amp stage | 2 |
| 34 | ADC1 ch 6 <- VDD / 6 (input-only pin) | 2 |
| 35 | ADC1 ch 7 <- VPP / 6 (input-only pin) | 2 |
| 18 | target PA3 = ICPCK (clock; the pulse counter's input in calibration) | 3 |
| 19 | target PA6 = ICPDA (data) | 3 |
| 21 | target PA4 (data to OTP chips; calibration steps) | 3 |
| 22 | target PA0 (run mode: to the target's RX, UART2 TX) | 5 |
| 23 | target PA7 (run mode: from the target's TX, UART2 RX) | 5 |
Avoided: 0, 2, 5, 12, 15 (strapping), 6-11 (flash). Until their steps, the firmware keeps 18, 19 (pulled down), 21,
22, 23, 25 and 26 as inputs. Optional: GPIO15 to GND through 1 kohm silences the ESP32 ROM's boot messages on UART0.

### Step 2 wiring: the analog stage
Free-pdk's Easy PDK design (Rev 1.2) with the parts at hand: an LM358 on +15 V, the VDD stage x2 (0-6.6 V), the VPP
stage x3.94 (0-13 V; the programmer needs at most 10.5 V), outputs read back through /6 dividers into GPIO34 and
GPIO35. Build it on the breadboard with NO chip in the socket. Check the +15 V source with the meter before connecting
it (14.5-15.5 V), and connect its ground to the ESP32's GND. The target-line resistors and Schottky clamps are for step
3 (a chip in the socket): step 2 can leave them out.

```
 +15 V supply (PD trigger board at 15 V, or an MT3608 boost set to 15 V): 100 nF + 47 uF to GND at the LM358's pin 8.
 LM358 pin 4 = GND (no negative rail in this build).

 VDD channel (LM358 A: pins 1 out, 2 -, 3 +):
   ESP32 GPIO26 (DAC) ---+--- pin 3 (+)
                       [220k]               pull-down: 0 V while the ESP32 boots
                         GND
   pin 2 (-) ---+---[20k]--- pin 1 (out)    gain 1 + 20k/20k = 2
              [20k]
               GND
   pin 1 (out) ---+--- target VDD (socket)
                  +---[100 nF]--- GND
                  +---[2.2k]---- GND        bleeder: a path to 0 V the LM358 cannot sink itself
                  +---[100k]---+--- ESP32 GPIO34 (reads VDD / 6)
                             [20k]
                              GND

 VPP channel (LM358 B: pins 7 out, 6 -, 5 +): the same, with GPIO25 at pin 5, 6.8k (not 20k) from pin 6 to GND
   (gain 1 + 20k/6.8k = 3.94), no bleeder, the output to the target's PA5 (socket) and its /6 divider to GPIO35.

 Each target line (PA3, PA4, PA6, PA0, PA7) between the ESP32 and the socket:
   ESP32 pin ---[1k]---+--- socket pin
                       +--- Schottky (BAT43 / BAT85 / BAT54S) to +3.3 V, cathode at +3.3 V
                       +--- Schottky to GND, anode at GND

 Socket: a DIP-16 socket wired on its pins 5-12 only: 5 VDD, 6 PA7, 7 PA6, 8 PA5 (VPP), 9 PA3, 10 PA4, 11 PA0, 12 GND.
   A PFS154-S16/D16 sits in it directly; an 8-pin chip (PFS154-S08 or PMS150C-S08 in an SOP8-to-DIP8 socket, PMS150C-D08)
   goes in with its pin 1 at the socket's pin 5.
```

### Parts (owned = in the orders; buy = not)
| Part | For | Have? |
|---|---|---|
| ESP32 DevKit (classic) + USB cable | the programmer | owned |
| 3 LEDs + 3 x 330 ohm, 1 push button | step 1 (optional) | owned (kit) |
| LM358 (DIP-8) + DIP-8 socket | the op-amp stage | owned (IC kit, sockets) |
| Resistors 20k x3, 6.8k, 220k x2, 100k x2, 20k x2 (dividers), 2.2k; 1k x5 (step 3) | the stage, the dividers, the bleeder, the line resistors | owned (1 % kit; 6.8k/220k stand in for Easy PDK's 6.2k/240k) |
| Electrolytic 47 uF (25 V+) | the +15 V rail | owned (kit) |
| **100 nF ceramic capacitors** | step 2: rail decoupling, op-amp outputs | **buy** (none in the orders; not in hand yet) |
| +15 V: USB-C PD trigger board set to 15 V | step 2: the op-amp supply | owned; **needs a PD charger that offers 15 V, or buy MT3608 modules** (not in hand yet) |
| **A digital multimeter** | step 2: the meter checks | **check**: not in the orders nor the buy list |
| **Schottky diodes: BAT43 or BAT85 (DO-35), or BAT54S (SOT-23) + adapter** | step 3: 10 clamps on the target lines | **buy** (not in hand yet; only 1N4148 owned: they clamp too high; 1N5817/1N5819 are too slow) |
| ADS1115 module | optional precise voltage sense (I2C) | owned |
| DIP-16 socket | the target socket | owned |
| **SOP8 150 mil to DIP8 clamshell socket** | SOP-8 Padauk chips | **buy** (with the chips) |
| Breadboard / proto board, LCR-T4 tester | building, checking parts | owned |
| BSS138 level-shifter modules | NOT for the target lines (target VDD sweeps 2-5.8 V) | owned, unused |
| Padauk chips: PFS154-S08 x10, PFS154-S16/D16 x5, PMS150C-S08/D08 x10 | the targets | **buy after step 2** |

## Real-board checklist for step 1 (no chip in any socket; nothing wired but optional LEDs/button)
1. Build as above, then flash: `.tools\chipsharp\chipsharp.exe flash src\PadaukProgrammer.Esp32\bin\Release\net10.0\PadaukProgrammer.Esp32.dll -t esp32-devkitc --port COM6`
   (your board's port). With LEDs wired, all three flash for 100 ms when it starts.
2. Install easypdkprog: `.tools\chipsharp\chipsharp.exe setup -t pfs154-bare`.
3. With the port: `easypdkprog -p COM6 -v probe`. Expected: `FREE-PDK EASY PROG - Hardware:9.1 Firmware:0.2 Protocol:1.3` (0.1 with step 1's firmware),
   then `Probing IC... ERROR: unknown` (no IC commands in step 1). Watch the LEDs: if they flash as easypdkprog starts,
   opening the port reset the board (report it; easypdkprog then says it found no programmer).
4. Without the port: `easypdkprog -v probe`. Expected: `Searching programmer... found: COM6` and the same lines. (The
   search opens every lower-numbered COM port with DTR on: unplug other boards, an Uno would reset.)
5. 'L' and 'B': `powershell -ExecutionPolicy Bypass -File tools\link-test.ps1 -Port COM6`: the version, then LED 1, 2,
   3, all, none (0.7 s each), then 10 s of button presses shown as pressed/released.
6. ChipSharp's port detection: `.tools\chipsharp\chipsharp.exe flash ..\ChipSharp\examples\pfs154-blink\bin\Release\net10.0\Pfs154Blink.dll -t pfs154-bare`
   (build that example first with `dotnet build -c Release` in its folder) without `--port`: the flash should say it
   found the programmer on COM6 by its version answer, then fail at easypdkprog's erase with `FPDK_ERROR: unknown`
   (expected in step 1: nothing is written, the socket stays unpowered).

## Step 2: meter checks (NO chip in any socket)
Wire the analog stage above (no target-line parts needed), flash the step-2 firmware as in step 1's item 1, and keep
the meter's black lead on GND (socket pin 12). VDD is socket pin 5, VPP socket pin 8.
1. Before connecting the +15 V source to the LM358: the source reads 14.5-15.5 V; the ESP32's 3V3 pin 3.2-3.4 V.
2. Connected, firmware running, nothing set: VDD and VPP read below 0.05 V; the LEDs are off.
3. `powershell -ExecutionPolicy Bypass -File tools\meter.ps1 -Port COM6 -Sweep`: each step is set and its readback
   shown live; read the meter, compare, press Enter for the next (Esc stops; both supplies go off at the end). While a
   supply is on, all LEDs are lit. The readback should sit at most one step below the target (VDD 26 mV, VPP 54 mV);
   the meter within about 3 % of the target (the ESP32's ADC is not more accurate than that):

   | Step | Set (V) | Meter on VDD (pin 5) | Meter on VPP (pin 8) |
   |---|---|---|---|
   | 1-6 | VDD 2.0 / 2.5 / 3.0 / 4.3 / 5.0 / 5.8, VPP 0 | 1.94-2.06 / 2.43-2.58 / 2.91-3.09 / 4.17-4.43 / 4.85-5.15 / 5.63-5.97 | below 0.05 |
   | 7-13 | VPP 4.5 / 5.5 / 6.5 / 8.0 / 8.5 / 9.0 / 10.5, VDD 0 | below 0.05 | 4.37-4.64 / 5.34-5.67 / 6.31-6.70 / 7.76-8.24 / 8.25-8.76 / 8.73-9.27 / 10.19-10.82 |
   | 14 | VDD 2.5, VPP 5.5 | 2.43-2.58 | 5.34-5.67 |
   | 15 | VDD 5.8, VPP 8.5 | 5.63-5.97 | 8.25-8.76 |
   Write down, for each step, the meter and the readback: if they differ by more than 3 %, the sense needs a
   correction (or the ADS1115) before step 3.
4. Limits: `tools\meter.ps1 -Port COM6 -Vdd 6.5 -Once` and `-Vpp 11.5 -Once` both say REFUSED, and the meter stays
   below 0.05 V.
5. The PC going quiet: `tools\meter.ps1 -Port COM6 -Vdd 5.0 -Vpp 8.5`, then close the PowerShell window (do not press
   Enter): within about 5 s both supplies fall below 0.05 V and the LEDs go out.
6. A missing +15 V: unplug the 15 V source, then `tools\meter.ps1 -Port COM6 -Vpp 8.5 -Once`: REFUSED, VPP stays
   below 0.05 V. Plug it back in.
