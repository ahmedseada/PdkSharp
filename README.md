# Padauk programmer (built with ChipSharp)

A programmer for Padauk microcontrollers (the PFS154 first) whose firmware is written in C# and compiled with
[ChipSharp](../ChipSharp) for ordinary microcontroller boards. It speaks the protocol of free-pdk's **Easy PDK
programmer**, so free-pdk's own host tool, `easypdkprog`, and `chipsharp flash -t pfs154-bare` drive it as they drive
an Easy PDK.

**Status: all 6 steps written.** The link works: easypdkprog finds the programmer and reads its version; the LEDs, the button
and the IC buffer answer. Step 2 adds the supplies: 'O' sets VDD and VPP, regulated against their measurement, and
'U' reads them back (`tools\meter.ps1`). Step 3 programs flash ICs (the PFS154, the PFS173, the PFS172): 'P' probe,
'R' read, 'Z' blank check, 'E' erase, 'W' write, 'V' verify; step 4 calibrates their oscillator ('C'); step 5 runs
them with their serial port forwarded ('X', 'Q', 'D': easypdkprog's `start`); step 6 programs the one-time
programmable ICs (the PMS150C and its kin). The engine is tested on the PC against models of the PFS154 (its
programming interface, its calibration loop, its serial port) and of a write-once PMS150C; the ESP32 firmware of steps
1-6 is built with ChipSharp's `Dac` and `PulseCounter` (ChipSharp b1a8bfc) and checked in ChipSharp's simulator;
**nothing has run on a real board yet.** Never put a chip in the socket before step 2's meter checks have passed
with an empty socket.

| Step | What | State |
|---|---|---|
| 1 | Repository, architecture, the link: 'I' version, 'L' LEDs, 'B' button, 'S'/'G' buffer, on the classic ESP32 | done (simulator) |
| 2 | Control voltages ('O'/'U' and the closed loop): DACs, the op-amp stage, voltage sense; meter checks, no chip | done (simulator) |
| 3 | 'P' probe, 'R' read, 'Z' blank check, 'E' erase, 'W' write, 'V' verify on a PFS154 | done (simulator) |
| 4 | 'C' calibration (ChipSharp's `PulseCounter`) | done (simulator; 8 MHz: see "Calibration") |
| 5 | 'X'/'Q'/'D' run mode: the target's serial port to the PC | done (simulator) |
| 6 | OTP chips (PMS150C) | done (simulator: the probe's sequences; no OTP chip model in chipsim) |
| 7 | The second host: the RP2040 Pico (and its Type-C clones) and the RP2350-Zero: PWM + RC, the chip's ADC or an ADS1115, USB | board layer written; builds wait for ChipSharp's `PulseCounter` and `ConsolePort` |
Later boards: the ESP32-S3/C6/C5.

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
src/PadaukProgrammer.Engine   the engine, the same on every board: frames, commands, the IC buffer, the supplies'
                              regulation (Supplies.cs), the Padauk sequences (Padauk.cs), calibration (Calibration.cs)
                              and run mode (RunMode.cs). Plain C#, no reference to ChipSharp: the tests run it on the PC.
src/PadaukProgrammer.Esp32    the classic ESP32's firmware: its board layer (Pins.cs, Esp32Board.cs, UartLink.cs) and
                              Program.cs, the main loop. References the engine and ChipSharp.Hardware.
src/PadaukProgrammer.Rp2      the board layer the RP2040 and RP2350 share (Rp2Board.cs, Rp2Link.cs, Program.cs,
                              Rp2Board.props); src/PadaukProgrammer.Pico and src/PadaukProgrammer.Rp2350Zero: each board's
                              Pins.cs and project.
tests/PadaukProgrammer.Tests  the engine on the PC with a fake link, a fake board (its analog stage modelled) and a
                              fake PFS154 in the socket (xUnit)
tools/                        setup-chipsharp.ps1, build.ps1, emulator-check.ps1, link-test.ps1, meter.ps1,
                              bench.ps1 (the bit sequences timed on the ESP32 in ChipSharp's simulator)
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

### When something fails
ChipSharp's DACs (and PWM outputs) keep their last value when a program stops, so a failure must never stop the
program with VPP or VDD up. Every command runs inside try/catch (ChipSharp catches .NET's exceptions on the chips with
a heap, the ESP32 among them, including its own checks of pins, buses and indexes): on any exception the supplies go
off, the target's lines are released, and the PC gets an error frame; the firmware goes on answering. A catch cannot
cover a stack overflow, a CPU fault or a hang (ChipSharp stops the watchdogs): then the DACs keep driving, and the 220k
pull-downs cannot pull against them (they hold the op-amps' inputs at 0 V only while the DACs are off: at power-up and
reset). The LEDs are lit while a supply is on: if they stay lit and the programmer no longer answers, unplug the 15 V
source, then the board.

### Programming flash ICs (step 3)
`Padauk.cs` follows free-pdk's fpdk.c: enter with the command's entry pair (VPP, 100 us, VDD, 500 us: the IC resets into
programming mode as VDD comes up with VPP at least 2 V above it), the key 0xA5A5A5A0 + command (read 6, write 7, erase 3;
the PFS172's read 0xC and erase 5), the IC's 16-bit answer (its id in the low 12 bits) read with the data line turned
round, one more clock, then the operation's voltages (VDD then VPP; 1 ms each for a read, 10 ms for a write or an
erase) and the operation: words read as 13 address bits out, 14 data bits in (the first on a clock held 5 us), one
turn-round clock; blocks of 4 words written as 4 x 14 data bits and 13 address bits, then 8 clocks of 15 + 15 us and
one more (blank blocks skipped); an erase as 2 clocks held 5 ms. Leaving: the lines released, VDD and VPP off, 10 ms
(110 ms after a write or an erase). The voltages and sizes come in each command from easypdkprog; the error codes are
the Easy PDK's: 0xFFFE the entry voltages, 0xFFFD the operation's, 0xFFFC another IC (or none), 0xFFFB verify, 0xFFFA
not blank, 0xFFFF an IC type without support yet (the OTP ICs). Every bit sequence runs with the interrupts off; the
long waits sleep.

Timing on the classic ESP32 (40 MHz under ChipSharp), measured in ChipSharp's simulator (`tools\bench.ps1`): about
7.4 us a clock (135 kHz, close to the original Padauk writer's speed), 208 us a word read, 830 us a block written. A
whole PFS154 (2048 words) is about 0.45 s to read or verify and 0.6 s to write with the entry and leave waits: inside
the 1 s easypdkprog gives each command (a PFS173's 3072 words: about 0.7 s).

### One-time programmable ICs (step 6)
The PMS150C (OTP1_2) and its kin (OTP2_2: PMS152, PMS171B, PMS131, PMS132; OTP2_1: PMS133/134; OTP1_2 also PMS154B/C,
MCU390) follow fpdk.c's OTP path: the data to the IC on PA4, the IC's data back on PA6 (the programmer's PA6 an input
throughout); the key 0xA5A5A5A + command (OTP2: 0x5A5A5A5 + command) with no answer; the id read from a write frame of
blank words that is left before the clocks that execute it, at the command's entry voltages, before every command;
reads as the address on PA4 and the 13-bit word on PA6; writes in blocks of 2 words: the words and the address on PA4,
one clock, the clock held high about 480 us while PA4 toggles 8 times (the programming pulse), one more clock; the
write voltages the command's high-voltage pair (PMS150C: VDD 5.8 V, VPP 10.5 V, never above). A PMS150C's whole 1014
words take about 0.65 s to write and 0.23 s to verify on the ESP32. OTP3_1 (PMC251, PMS271: their write is not in the
Easy PDK either) answers "not supported".

What could waste a chip, and what the firmware does about it: an OTP bit goes from 1 to 0 once, for good. The firmware
never erases one ('E' is refused without powering the chip), never writes on its own (each 'W' writes each block once,
as the PC asked; nothing is retried), checks the chip's id before every write (another chip, or none, is refused before
a single pulse), refuses a write whose voltages it cannot reach before the first block, and probes at 4.5 / 2.0 V,
where no write can execute. easypdkprog itself blank-checks an OTP chip before writing it and verifies after.

### Calibration (step 4)
easypdkprog replaces the program's calibration marker with a loop (`Calibration.cs` has it in words) that toggles PA3
once every 7 cycles and moves the trim register one step in each pass that sees PA4 high. `Calibration.cs` follows
fpdk.c: the IC powered at the voltage asked for (VPP off), then for each trim (IHRC 1 to 0x9F; ILRC 0 to 0xF0 by 0x10)
one step, through the board's pulse counter (`PulseCounter.Gate`: PA4 high from a falling edge of PA3 for exactly one
pass), and PA3's frequency measured (`PulseCounter.Measure`) over about 4000 of its periods (10 to 250 ms: 14 ms for
ChipSharp's 2 MHz PFS154 clock, 0.03 %); times 7 that is the system clock; the trim nearest the clock asked for is
answered with its clock. The bandgap: PA0 read after each step. A sweep whose clock never moved fails ("Calibration
failed") instead of answering an untrimmed value. A whole IHRC sweep takes about 2.3 s (easypdkprog allows 10 s).

**Known issue, 8 MHz on the ESP32.** In chipsim (ChipSharp b1a8bfc), the ESP32's `PulseCounter.Gate` of 1 period holds
PA4 high in 2 of the part's passes, not 1, once the part runs at 8 MHz (PA3 at 1.14 MHz: 625 ns to act in after a
falling edge); 1 period is exact up to 4 MHz, and 2 periods or more are exact at 8 MHz. The ESP32-S3 and ESP32-C6
do the same; the RP2040 and RP2350 (PIO) are exact at 8 MHz. So an IHRC calibration at an 8 MHz system clock (free-pdk's
examples) would step the trim by 2 per value and answer a wrong one; ChipSharp's PFS154 programs calibrate at 2 MHz,
which is exact. Reported to ChipSharp (the fix is in its ESP32 Gate); until then, calibrate at 4 MHz or below on the
ESP32.

A note on levels: the PFS154 is guaranteed to read a high only from 0.7 x VDD (its datasheet's DC characteristics: VIH 0.7 x VDD on the IO pins but PA5): 3.5 V at the 5.0 V
ChipSharp's PFS154 programs calibrate at, more than the ESP32's (and the Easy PDK's STM32's) 3.3 V on PA4. Its real
threshold is well below that, so it should work; if a calibration fails with a PA3 that runs but never changes speed
(the capture below shows it), the IC is not seeing PA4: calibrating at 4.0 V (free-pdk's own examples do:
`EASY_PDK_CALIBRATE_IHRC(8000000, 4000)`) is the fix, a change on ChipSharp's side (Pfs154Runtime's calibration voltage).

### Run mode (step 5)
'X' powers the IC at the VDD easypdkprog's `start` asks for (`-r`, 5.0 V by default) and waits for its program's first
character, which must be 'U' (0x55, as for the Easy PDK): its low pulses on PA7 give the bit time (two in a row that
agree; the speed snapped to a standard one within 6 %), the board's UART2 opens at that speed (GPIO23 RX from PA7,
GPIO22 TX to PA0), easypdkprog shows "Connected @115200 baud", then everything the IC sends; what is typed goes to the
IC. 'Q' (Esc in easypdkprog) stops it. ChipSharp's `Uart` has no automatic speed detection (the ESP32's UART has one in
hardware) and no close: the board measures with `Pin.PulseIn`, and `Pin.Input` takes the UART's pins back. The ESP32
sends to PA0 at 3.3 V: a program reading it at VDD 5 V has the same 0.7 x VDD question as PA4 above; `easypdkprog -r
3.3 start` avoids it.

### Versions ('I')
`FREE-PDK EASY PROG - HW:9.1 SW:0.7 PROTO:1.3`. easypdkprog accepts a programmer only with **PROTO 1.3** exactly; HW
and SW it only prints. **HW 9.n** marks this repository's programmers, far from the Easy PDK boards' 1.x, with n the
board (1 = the classic ESP32; the next boards 2, 3, ...); **SW 0.n** is this firmware at step n (0.7 now), going up with the steps.

### Talking to easypdkprog
- easypdkprog opens the port at 115200, raises DTR, empties its input and sends 'I', then waits **50 ms** for the
  answer. The ESP32 answers within a fraction of a millisecond (the 48-byte answer then takes 4.2 ms on the wire).
- The Easy PDK (a USB device) forgets a half-received frame when the PC opens the port; behind a USB-UART bridge the
  ESP32 cannot see that, so a frame left unfinished for 25 ms is dropped instead (easypdkprog never pauses inside a
  frame).
- DTR coming on does not reset an ESP32-DevKitC: its auto-reset circuit resets the chip only while RTS is on and DTR
  off. Whether a given PC leaves RTS on when easypdkprog opens the port is what the board check below finds out: the
  LEDs flash for 100 ms whenever the firmware starts.
- An OTP3_1 IC's 'R', 'Z', 'W', 'V' answer 0xFFFF ("FPDK_ERROR: unknown"), as does an OTP IC's 'E'; a failed 'C' or
  'X' an error frame ("Calibration failed", "Could not start IC"); 'D' gets no answer, as on the Easy PDK.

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
Steps 2 and 3 (with ChipSharp 51dfa44, its `Dac`): 40 KB (iram 33.3 KB, dram 15.9 KB and the 128 KB heap the
failure handling's try/catch needs). `tools\emulator-check.ps1` runs it in chipsim with fixed sense voltages: the
step-1 frames, 'U', an 'O' above the limit refused with no DAC moved, and 'P' with an empty socket (VPP's DAC then
VDD's, the 49 clocks of the key and its answer, VDD's DAC off then VPP's, "nothing found").
Steps 4 and 5 (with ChipSharp b1a8bfc, its `PulseCounter`): 50 KB (iram 41.6 KB, dram 17.1 KB and the 128 KB heap).
The check's second run has chipsim's `--loop` (a part in the calibration loop, on PA3 and PA4) and the IC's serial port:
'C' IHRC at 4 MHz with the part's clock climbing from 3.6 to 4.4 MHz finds 4 MHz within 1 kHz, each of the 159 gates
exactly 1 pass; 'C' bandgap answers the first value at which PA0 reads low; 'X' finds 9600 baud from the IC's 'U'
pulses, forwards its "hello", sends the PC's "hi" to it; 'Q' switches VDD off.
Step 6 (ChipSharp b1a8bfc): 52 KB (iram 43.0 KB, dram 17.1 KB and the heap). In the check, 'P' with an empty socket
now also tries the three OTP kinds after the flash one, each with VPP up before VDD and VDD off before VPP: 261 clocks.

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
3. With the port: `easypdkprog -p COM6 -v probe`. Expected: `FREE-PDK EASY PROG - Hardware:9.1 Firmware:0.1 Protocol:1.3` (0.2, 0.3 with the later steps'
   firmware), then `Probing IC... ERROR: unknown` with step 1's firmware (`Nothing found.` from step 3 on). Watch the LEDs: if they flash as easypdkprog starts,
   opening the port reset the board (report it; easypdkprog then says it found no programmer).
4. Without the port: `easypdkprog -v probe`. Expected: `Searching programmer... found: COM6` and the same lines. (The
   search opens every lower-numbered COM port with DTR on: unplug other boards, an Uno would reset.)
5. 'L' and 'B': `powershell -ExecutionPolicy Bypass -File tools\link-test.ps1 -Port COM6`: the version, then LED 1, 2,
   3, all, none (0.7 s each), then 10 s of button presses shown as pressed/released.
6. ChipSharp's port detection: `.tools\chipsharp\chipsharp.exe flash ..\ChipSharp\examples\pfs154-blink\bin\Release\net10.0\Pfs154Blink.dll -t pfs154-bare`
   (build that example first with `dotnet build -c Release` in its folder) without `--port`: the flash should say it
   found the programmer on COM6 by its version answer, then fail at easypdkprog's erase with `FPDK_ERROR: unknown`
   (expected in step 1: nothing is written, the socket stays unpowered; from step 3 on, with an empty socket:
   `FPDK_ERROR: command ack failed / wrong icid`).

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

## Step 3 wiring: the target socket and its lines
On top of step 2's analog stage, with the board and the 15 V source unplugged while wiring:

| ESP32 | through | to the DIP-16 socket (pins 5-12 only) | target pin |
|---|---|---|---|
| analog stage's VDD output | (direct) | pin 5 | VDD |
| GPIO23 | 1 kohm | pin 6 | PA7 (run mode, step 5) |
| GPIO19 | 1 kohm | pin 7 | PA6 = ICPDA |
| analog stage's VPP output | (direct) | pin 8 | PA5 = VPP |
| GPIO18 | 1 kohm | pin 9 | PA3 = ICPCK |
| GPIO21 | 1 kohm | pin 10 | PA4 |
| GPIO22 | 1 kohm | pin 11 | PA0 (run mode, step 5) |
| GND | (direct) | pin 12 | GND |

On each of the five 1 kohm lines, at the socket side: a Schottky diode (BAT43 / BAT85, or one half of a BAT54S) from
the line to the ESP32's 3.3 V (cathode at 3.3 V), and one from GND to the line (anode at GND). They keep the target's
up-to-5.8 V off the ESP32's pins (no ESP32 pin takes more than 3.6 V). Check every diode's direction with the LCR-T4
first. A PFS154-S08 (in an SOP8-to-DIP8 socket) or a PMS150C-D08 goes in with its pin 1 at the socket's pin 5; a
PFS154-S16/D16 fills the socket (its pins 5-12 are the same lines).

The ESP32 reads the IC's data line at the read voltages (VDD 2.0-2.5 V); its guaranteed input-high level is 0.75 x
3.3 V = 2.475 V, its real threshold near half of that: it should read correctly, and a capture (below) shows it if not.

## Step 3: programming a PFS154 (only after step 2's meter checks passed)
Unplug the USB cable and the 15 V source, put a **PFS154** (a flash chip: rewritable) in the socket, pin 1 at the
socket's pin 5, plug both back in. `COM6` is your board's port; easypdkprog from `chipsharp setup -t pfs154-bare`.
1. `easypdkprog -p COM6 -v probe`: `Probing IC... found.`, `TYPE:FLASH RSP:0x1AA1 VPP=4.50 VDD=2.00`, `IC is supported:
   PFS154 ... ICID:0xAA1`. "Nothing found." means no answer: check the chip's orientation and the clock and data wiring.
2. `easypdkprog -p COM6 -n PFS154 read blank.hex`: `Reading IC (2048 words)...done.` A new chip reads 0x3FFF in every
   word but 0x7E0-0x7EF (its factory values).
3. Build ChipSharp's blink for the PFS154 (`dotnet build -c Release` in `..\ChipSharp\examples\pfs154-blink`, then
   `.tools\chipsharp\chipsharp.exe build ..\ChipSharp\examples\pfs154-blink\bin\Release\net10.0\Pfs154Blink.dll -t pfs154-bare -o artifacts\pfs154-blink`)
   and write it: `easypdkprog -p COM6 -n PFS154 --nocalibrate write artifacts\pfs154-blink\Pfs154Blink.hex`:
   `Erasing IC... done.`, `Writing IC (N words)... done.` (easypdkprog verifies after writing; `-v` shows it).
   `--nocalibrate` is needed until step 4: ChipSharp's PFS154 programs ask for the IHRC calibration, which this
   firmware does not do yet; without it the oscillator runs untrimmed (a few percent off), which a blink does not mind.
4. Read it back: `easypdkprog -p COM6 -n PFS154 read back.hex`, and compare with the .hex you wrote (the same words where
   the program is, 0x3FFF after it).
5. `chipsharp flash` until step 4: `.tools\chipsharp\chipsharp.exe flash ..\ChipSharp\examples\pfs154-blink\bin\Release\net10.0\Pfs154Blink.dll -t pfs154-bare`
   finds the programmer, erases, writes and verifies, then **fails at calibration** (`Calibration failed`): easypdkprog
   has already written its calibration loop into the chip by then, so the chip does not run the blink. Write it again
   with item 3's command (`--nocalibrate`) afterwards. From step 4 on, this command works as it is.
6. Erase: `easypdkprog -p COM6 -n PFS154 erase`: `Erasing IC... done.`; then item 2's read shows it blank again.
7. Another chip's name: `easypdkprog -p COM6 -n PFS173 read x.hex` with the PFS154 in: `FPDK_ERROR: command ack failed
   / wrong icid`.
8. Run it: take the chip out (power off first) and wire it as the pfs154-blink README says (5 V, an LED on PA4); it
   blinks.

When something fails, capture it with the logic analyzer (PulseView, 8 MHz or more, 1 s, trigger on ICPCK rising):
- CH0 on ICPCK (socket pin 9), CH1 on ICPDA (pin 7), CH2 on VDD (pin 5), GND to GND. **Not VPP directly** (up to 10.5
  V): through a 10k / 4.7k divider, if at all.
- Add PulseView's SPI decoder: CLK = CH0, MOSI = CH1, CPOL 0, CPHA 0, MSB first. Expect, after VDD comes up: the key
  `A5 A5 A5 A6` (read; `A7` write, `A3` erase), then 16 clocks where the IC answers `1AA1` (3 zeros, a 1, then AA1),
  then per word 13 address bits, 14 data bits, 1 more; a write's blocks end with 8 slow clocks (15 us high). The
  "PDK programming sequence v0.4" captures (free-pdk) show the same.
- Send the .sr file, the command and easypdkprog's `-v` output.

## Step 4: calibration (after step 3's checklist passed)
The same PFS154 in the socket.
1. `.tools\chipsharp\chipsharp.exe flash ..\ChipSharp\examples\pfs154-blink\bin\Release\net10.0\Pfs154Blink.dll -t pfs154-bare`
   now completes: it erases, writes, verifies, then shows `IHRC calibrated: about 2000000 Hz for 2000000 Hz at 5.00 V
   (IHRCR 0x..)` and writes the result in. (easypdkprog alone: `easypdkprog -p COM6 -n PFS154 write
   artifacts\pfs154-blink\Pfs154Blink.hex`, without `--nocalibrate`: `* IHRC SYSCLK=2000000Hz @ 5.00V ... calibration
   result: 1999...Hz (0x..)  done.`) The calibration takes 2-3 s.
2. The clock, while it calibrates: run item 1 again with the logic analyzer on PA3 (socket pin 9, CH0) and PA4 (pin 10,
   CH1), 8 MHz, 5 s. PA3 is a square wave at the system clock / 7 (about 286 kHz for 2 MHz) whose frequency steps up
   (159 steps) after each short high pulse on PA4, one PA3 period long, with about 14 ms between them. A PA3 that never
   changes speed while PA4 pulses: the IC does not see PA4 high (see "A note on levels" above): send the capture.
3. The clock, running: take the chip to its blink circuit (5 V, LED on PA4): the logic analyzer on PA4 shows 500 ms
   high, 500 ms low; within 1 % (an untrimmed chip, written with `--nocalibrate`, is several percent off).
4. free-pdk's `helloworld_pfs154.ihx` (easy-pdk-programmer-software, Examples) calibrates to 8 MHz at 4.0 V:
   `easypdkprog -p COM6 -n PFS154 write helloworld_pfs154.ihx` shows `* IHRC SYSCLK=8000000Hz @ 4.00V ... done.` (PA3
   at 1.14 MHz during it: the pulse counter's gate has 625 ns per pass to act in). Not before ChipSharp's fix of the
   known issue in "Calibration" above: until then the result is wrong on the ESP32.

## Step 5: run mode (after step 4)
1. With `helloworld_pfs154.ihx` written (step 4, item 4): `easypdkprog -p COM6 -n PFS154 start`: `Running IC (5.00V)...
   IC started, press [Esc] to stop.`, then `Connected @115200 baud` and `Hello World!` lines. Esc: `IC stopped`, VDD
   off (meter on socket pin 5: below 0.05 V).
2. `easypdkprog -p COM6 -n PFS154 -r 3.3 start`: the same at 3.3 V.
3. If nothing comes: the logic analyzer on PA7 (socket pin 6): the program's 'U' first (5 low pulses of one bit, 8.7
   us at 115200), then its text. No 'U' means no connection: the firmware waits for it, as the Easy PDK does.

## Step 6: OTP chips (only after steps 3 and 4 passed on flash chips)
**Each try costs a chip.** An OTP chip is written once: it cannot be erased, and a second write can only clear more
bits, never undo the first. Use only free-pdk's ready-made programs here (ChipSharp has no PMS150C target: its core is
13-bit, the PFS154's 14-bit). Never pass `--noblankcheck`, `--noverify` or `--nocalibrate` for an OTP chip.

With the board and the 15 V source unplugged, put a **PMS150C** in the socket (a PMS150C-S08 in the SOP8 clamshell or a
PMS150C-D08), pin 1 at the socket's pin 5; plug both back in.
1. `easypdkprog -p COM6 -v probe`: `Probing IC... found.`, `TYPE:OTP RSP:0x...`, `IC is supported: PMS150C / PMS15A ...
   ICID:0xA16`. (The probe writes nothing: its voltages are too low for that.)
2. `easypdkprog -p COM6 -n PMS150C read blank150.hex`: `Reading IC (1024 words)...done.`; a new chip reads 0x1FFF
   everywhere but its factory words at 0x3F6-0x3FD.
3. Write it once: `easypdkprog -p COM6 -n PMS150C write helloworld_pms150c.ihx` (easy-pdk-programmer-software,
   Examples). Expect: `Writing IC (N words)... done.`, then `Calibrating IC`, `* IHRC SYSCLK=8000000Hz @ 4.00V ...
   calibration result: ...Hz (0x..)  done.` No "Erasing" line: an OTP chip is not erased.
4. `easypdkprog -p COM6 -n PMS150C read back150.hex`: the program's words where it is, 0x1FFF after it.
5. `easypdkprog -p COM6 -n PMS150C start`: `Connected @115200 baud`, `Hello World!` lines (step 5).

What a failure looks like:
- `ERROR: Blank check failed.` (or `FPDK_ERROR: chip is not blank`): the chip was written before; it is used up, take a
  new one. Nothing was written this time.
- `FPDK_ERROR: command ack failed / wrong icid`: not a PMS150C, or not seated, or a line not connected; nothing was
  written.
- `FPDK_ERROR: setup high vpp/high vdd failed`: VPP 10.5 V not reached (a 15 V source that gave 12 V cannot); nothing
  was written.
- `ERROR: Verify failed.` (or `FPDK_ERROR: verify failed`) after the write: the chip holds something other than the
  program and is wasted. Before using another chip, capture a write on a flash chip (step 3) and send it.
- `Calibration failed`: the program is written but its calibration loop is still in place of the trimmed value: the
  chip is wasted too.

A capture of an OTP write (if something goes wrong): CH0 ICPCK (pin 9), CH1 PA4 (pin 10, the data to the chip), CH2
PA6 (pin 7, the chip's data), CH3 VDD (pin 5); SPI decoder with MOSI on PA4: the key `A5 A5 A5 A7`, then blocks of
2 x 13 + 12 bits, each followed by a clock held about 480 us high while PA4 toggles 8 times.

## Step 7: the RP2040 Pico and the RP2350-Zero
The same engine on a second kind of board: the owner's "RP2040 PICO TYPE-C" (a Raspberry Pi Pico clone; ChipSharp
target `pico-usb`) and the Waveshare RP2350-Zero (`rp2350-zero-usb`). They have no DAC, so each supply's control is
PWM through a two-pole RC filter; they measure with their own ADC (or an ADS1115); the PC talks to them on their own
USB port (ChipSharp's `ConsolePort`), or on UART0 through a USB-UART adapter. Version numbers: HW 9.2 the Pico, 9.3
the RP2350-Zero (9.1 the classic ESP32).

Build (once ChipSharp has `PulseCounter` and `ConsolePort`): `tools\build.ps1 -Board pico` or `-Board rp2350-zero`
(`-Link uart` for the UART0 build, `-Sense ads1115` for the ADS1115 one); flash the `.uf2` with `chipsharp flash` (the
board in BOOTSEL, or its 1200-baud touch on the -usb builds).

### What changes against the ESP32
- **Control**: PWM at 30 kHz, 4096 steps (0.8 mV at the filter, 3.2 mV on VPP), both supplies on one PWM slice (one
  frequency), each through 4.7k / 100 nF / 4.7k / 100 nF into its LM358 stage's input (the 220k pull-down there too).
  The ripple left is under 1 mV; a change settles to 0.1 % in about 5 ms: the board says 5 ms, and the regulation
  confirms it by measuring (two measurements half a settle time apart must agree; a stage slower than the board says is
  waited for, and from then on every move waits that long). One `Set` of a supply takes about 30-60 ms; a command
  sets two to four of them, inside easypdkprog's 1 s.
- **Sense**: the RP2's 12-bit ADC on GPIO26 / GPIO27 (16 readings averaged; about 15 mV apart on VPP, the regulation's
  closeness), or an ADS1115 on I2C0 (GPIO4 SDA, GPIO5 SCL; its A0 / A1 on the dividers; about 5 mV, but ChipSharp's
  driver reads at 128 samples a second, 8 ms a reading: slower regulation).
- **Pulse counter**: ChipSharp's PulseCounter on PA3 (GPIO10; on the RP2s a PIO state machine counts, any pin), PA4
  (GPIO12) as the gate's output.
- **Run mode**: UART1 (GPIO8 TX to the IC's PA0, GPIO9 RX from its PA7).
- **Levels**: the RP2040's pins are not 5 V tolerant; the RP2350's take 5 V only while the board is powered, and not
  GPIO26-29: 1 kohm and Schottky clamps on every target line on both. The RP2350's erratum E9 (its A2 stepping: an input
  with its pull-down on floats near 2.2 V) needs **4.7k pull-downs to GND at the socket on PA3, PA6 and PA7** (the lines
  it reads); the RP2040 does not. Their guaranteed input-high level (2.0 V) covers the target's 2.0-2.5 V reads.
- A failure stops the PWM where it was, as a DAC (see "When something fails").

### Pin maps
| GPIO | Pico (RP2040) | RP2350-Zero |
|---|---|---|
| 0, 1 | UART0 to the PC (UART build only) | the same |
| 2 | PWM 1A -> RC -> VPP stage | the same |
| 3 | PWM 1B -> RC -> VDD stage | the same |
| 4, 5 | I2C0 SDA, SCL to the ADS1115 (ADS1115 build only) | the same |
| 6 | button to GND | the same |
| 8 | PA0 (UART1 TX, run mode) | the same |
| 9 | PA7 (UART1 RX, run mode) | the same |
| 10 | PA3 = ICPCK, the pulse counter | the same |
| 11 | PA6 = ICPDA | the same |
| 12 | PA4 (OTP data, calibration gate) | the same |
| 13 | - | LED 1 |
| 14, 15 | LED 2, LED 3 | the same |
| 25 | LED 1 (the Pico's own) | - |
| 26 | ADC0 <- VDD / 6 | the same |
| 27 | ADC1 <- VPP / 6 | the same |
The socket, the LM358 stages, the dividers and the +15 V are step 2's and step 3's; only the control side changes:
```
 RP2 GPIO2 (PWM) --[4.7k]--+--[4.7k]--+--- LM358 VPP stage's input (+)   (GPIO3: the same into the VDD stage)
                         [100nF]     [100nF]  +--[220k]-- GND
                           GND         GND
```

### Parts for these hosts (besides step 2's and 3's)
| Part | Have? |
|---|---|
| 4.7k resistors x4 (the RC filters) and x3 more for the RP2350-Zero's E9 pull-downs | owned (1 % kit) |
| 100 nF ceramics x4 for the filters | **buy** (step 2's 100 nF order: get 10 more) |
| A USB-UART adapter, only for the UART build | not needed for the USB build; an Uno or Nano can serve (hold its ATmega in reset) |
| The ADS1115, only for the ADS1115 build | owned |

### Checklist (after the board is built; the same steps as the ESP32's, with this board's port)
1. Flash it; the LEDs flash 100 ms at start. `easypdkprog -p COMx -v probe`: `Hardware:9.2` (Pico) or `9.3`
   (RP2350-Zero); the port is the board's own USB serial port (1209:0001); ChipSharp's flash finds it by its answer.
2. Step 2's meter checks with `tools\meter.ps1 -Port COMx -Sweep`: the same ranges; with an oscilloscope (if any) or the
   meter's AC range, VPP's ripple under 10 mV.
3. Steps 3-6's checklists as for the ESP32.

