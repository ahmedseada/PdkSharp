# PdkSharp: a Padauk programmer whose firmware is C#, built with ChipSharp

https://github.com/ahmedseada/PdkSharp

PdkSharp programs Padauk microcontrollers of all three cores, PDK13, PDK14 and PDK15 (flash chips such as the PFS154
and the PFS173, one-time programmable ones such as the PMS171B and the PMS150C: [the chips](#the-chips-pdk13-pdk14-pdk15))
from an ordinary microcontroller board. Its firmware is written in C# and compiled with [ChipSharp](https://github.com/ahmedseada/ChipSharp)
(the checkout next to this one: `..\ChipSharp`). It speaks the protocol of free-pdk's **Easy PDK programmer**, so
free-pdk's own host tool, `easypdkprog`, and `chipsharp flash -t pfs154-bare` drive it as they drive an Easy PDK.

**Status: all 6 steps written.** The link works: easypdkprog finds the programmer and reads its version; the LEDs, the button
and the IC buffer answer. Step 2 adds the supplies: 'O' sets VDD and VPP, regulated against their measurement, and
'U' reads them back (`tools\meter.ps1`). Step 3 programs flash ICs (the PFS154, the PFS173, the PFS172): 'P' probe,
'R' read, 'Z' blank check, 'E' erase, 'W' write, 'V' verify; step 4 calibrates their oscillator ('C'); step 5 runs
them with their serial port forwarded ('X', 'Q', 'D': easypdkprog's `start`); step 6 programs the one-time
programmable ICs (the PMS150C and its kin). The engine is tested on the PC against models of the PFS154 (its
programming interface, its calibration loop, its serial port) and of a write-once PMS150C; the ESP32 firmware of steps
1-6 is built with ChipSharp's `Dac`, `PulseCounter` and `Uart.DetectBaud` (ChipSharp ebb9d67) and checked in ChipSharp's simulator;
**nothing has run on a real board yet.** Never put a chip in the socket before step 2's meter checks have passed
with an empty socket.

| Step | What | State |
|---|---|---|
| 1 | Repository, architecture, the link: 'I' version, 'L' LEDs, 'B' button, 'S'/'G' buffer, on the classic ESP32 | done (simulator) |
| 2 | Control voltages ('O'/'U' and the closed loop): DACs, the op-amp stage, voltage sense; meter checks, no chip | done (simulator) |
| 3 | 'P' probe, 'R' read, 'Z' blank check, 'E' erase, 'W' write, 'V' verify on a PFS154 | done (simulator) |
| 4 | 'C' calibration (ChipSharp's `PulseCounter`) | done (simulator: 2, 4 and 8 MHz; 8 MHz is the first thing to watch on the board) |
| 5 | 'X'/'Q'/'D' run mode: the target's serial port to the PC | done (simulator) |
| 6 | OTP chips (PMS150C) | done (simulator: the probe's sequences and the write pulses; no OTP chip model in chipsim) |
| Cores | Every core by data (PDK13, PDK14, PDK15: [the chips](#the-chips-pdk13-pdk14-pdk15)); 'P' finds OTP3_1 chips too; the switch of the +15 V | done (simulator) |
| 7 | The second host: the RP2040 Pico and the RP2350-Zero (PWM + RC, the chip's ADC or an ADS1115, USB or UART, the +15 V switch) | done (simulator: rp2040js and rp2350js, ChipSharp eec5e88) |

Later boards: the ESP32-S3/C6/C5.

## Credits and licence

This firmware follows free-pdk's work closely, and is therefore GPL-3.0 like it:

- **free-pdk/easy-pdk-programmer-software** (https://github.com/free-pdk/easy-pdk-programmer-software): the Easy PDK
  firmware (Firmware/source/Src: fpdkusb.c, fpdk.c, fpdkproto.h) and the host tool easypdkprog, Copyright (C)
  2019-2020 freepdk (https://free-pdk.github.io), GPL-3.0. The protocol's framing, commands, error codes and IC buffer
  (src/PdkSharp.Engine) follow it; the Padauk sequences of later steps will follow fpdk.c.
- **free-pdk/easy-pdk-programmer-hardware** (Rev 1.2 schematic): the analog stage below copies its design.
- **"Clean room analysis of the PMS150C/PFS154 programming sequence" v0.4** (cpldcpu, free-pdk/fppa-pdk-documentation),
  and everyone on the EEVblog and mikrocontroller.net threads who reverse-engineered the Padauk programming protocol.

PdkSharp: Copyright (C) 2026 Ahmed Seada, GPL-3.0-or-later. This program is free software: you can redistribute it and/or modify it under the
terms of the GNU General Public License as published by the Free Software Foundation, either version 3 of the License,
or (at your option) any later version. See [LICENSE](LICENSE). ChipSharp itself (referenced, not included) is
Apache-2.0, which GPL-3.0 code may use.

## The chips (PDK13, PDK14, PDK15)

The firmware does not depend on the chip's core. easypdkprog sends everything about a chip with each command, from its
own table (easy-pdk-programmer-software 1.3, fpdkicdata.c): the programming algorithm (the "type"), the word's bits
(13, 14 or 15), the address's bits, the count, the voltages, the write block and its pulses. The engine takes them from
the command, so a PDK13, a PDK14 and a PDK15 chip are programmed by the same firmware, and no width is written into it
(a blank word is all ones in the word's bits). What differs per core lives on the PC: easypdkprog's table and its
calibration loops, and ChipSharp's targets.

The owner's chips (easypdkprog 1.3's data; the highest voltages are the most any of its commands asks for that chip):

| Chip | Core | Memory | easypdkprog | Words x bits | Highest VDD / VPP | Never written (factory words) | ICID | ChipSharp target |
|---|---|---|---|---|---|---|---|---|
| PFS154 | PDK14 | flash | `-n PFS154` (FLASH_1) | 2048 x 14 | 5.8 / 9.0 V | 0x7E0-0x7EF | 0xAA1 | `pfs154-bare`, `pfs154-bare-8mhz` |
| PFS173 | PDK15 | flash | `-n PFS173` (FLASH_1) | 3072 x 15 | 5.8 / 9.0 V | 0xBE0-0xBEF | 0xEA2 | coming with ChipSharp's PDK15 core |
| PFS122 | PDK14 | flash | `-n PFS172` (FLASH_2; 1.3 has no PFS122) | 2048 x 14 | 5.3 / 5.5 V | 0x7E0-0x7EF | 0xCA6 (assumed) | `pfs122-bare` |
| PMS171B | PDK14 | OTP | `-n PMS171B` (OTP2_2) | 1536 x 14 | 5.8 / 10.5 V | 0x5F6-0x5FF | 0xD36 | `pms171b-bare`, `pms171b-bare-8mhz` |
| PMS150C | PDK13 | OTP | `-n PMS150C` (OTP1_2) | 1024 x 13 | 5.8 / 10.5 V | 0x3F6-0x3FF | 0xA16 | coming with ChipSharp's PDK13 core |
| PMS150G | PDK13 | OTP | not in 1.3: ChipSharp's own client (`chipsharp flash -t pms150g-bare`, protocol 1.3, its words scrambled on the PC) | 1024 x 13 | 6.6 (this firmware's most for it; ChipSharp asks 6.5) / 6.5 V | 0x3F5-0x3FF | 0x639 | `pms150g-bare`, `pms150g-bare-8mhz` |

- **What is programmed.** The program memory: a flash chip is erased (the whole chip: the protocol has no page erase),
  written, verified and read; an OTP chip is written once, verified and read, never erased. The oscillator and bandgap
  trims easypdkprog writes into the program after 'C'; the fuse word (the last word), which easypdkprog writes as a
  one-word 'W'; serial numbers, which it puts into the program on the PC. The factory words above are never written and
  are left out of the blank check and the verify. RAM holds nothing to program, and these chips have no EEPROM.
- **Read-only in easypdkprog 1.3** (`(RO)` in `easypdkprog list`): PMS133/134 (OTP2_1, 15-bit words), whose reads work
  here, and the 16-bit OTP3_1 chips PMC251, PMC271 and PMS271 (PDK16, outside the three cores). 'P' finds an OTP3_1 chip
  as the Easy PDK does (`TYPE:OTP`, `IC is supported: PMC251 ...`); everything else on it answers "FPDK_ERROR: unknown",
  as the Easy PDK firmware does not program them either.
- **PMS150G: written by ChipSharp's own client, its write's VDD up to 6.6 V.** easypdkprog 1.3 does not know the chip;
  free-pdk's unreleased protocol 1.5 does, with two facts beyond the PMS150C's protocol: its words are kept scrambled in
  the chip, and its write asks VDD 7.0 V ("~6.6V works fine", free-pdk's table says). ChipSharp writes it over this
  firmware's protocol 1.3 itself, the scrambling on the PC, at VDD 6.5 V; this firmware lets a PMS150G's write alone go
  up to 6.6 V ([The PMS150G](#the-pms150g-66-v-for-its-write-alone)). Every other request keeps the 6.0 V limit.
- The voltages above stay under the boards' limits (VDD 6.0 V, VPP 11.0 V; the most any chip in easypdkprog 1.3 asks
  is VPP 11.0 V, the PMS154C's). The chips' absolute maximum ratings are in their Padauk datasheets, which were not
  re-read for this table.

## How it is built

```
src/PdkSharp.Engine   the engine, the same on every board: frames, commands, the IC buffer, the supplies'
                              regulation (Supplies.cs), the Padauk sequences (Padauk.cs), calibration (Calibration.cs)
                              and run mode (RunMode.cs). Plain C#, no reference to ChipSharp: the tests run it on the PC.
src/PdkSharp.Esp32    the classic ESP32's firmware: its board layer (Pins.cs, Esp32Board.cs, UartLink.cs) and
                              Program.cs, the main loop. References the engine and ChipSharp.Hardware.
src/PdkSharp.Rp2       the board layer the RP2040 and RP2350 share (Rp2Board.cs, Rp2Link.cs, Program.cs,
                              Rp2Board.props); src/PdkSharp.Pico and src/PdkSharp.Rp2350Zero: each board's Pins.cs and project
tests/PdkSharp.Tests  the engine on the PC with a fake link, a fake board (its analog stage modelled) and a
                              fake PFS154 in the socket (xUnit)
tools/                        setup-chipsharp.ps1, build.ps1, emulator-check.ps1, emulator-check-rp2.ps1, link-test.ps1, meter.ps1,
                              bench.ps1 (the bit sequences timed on the ESP32 in ChipSharp's simulator)
```

- A board gives the engine two structs: an `IHostLink` (bytes to and from the PC, as they are) and an `IBoard` (LEDs,
  button, milliseconds; the two supplies' control outputs, their model and limits, their measurement and settle time,
  the switch of their +15 V (`BoostSwitch`); the target's lines PA3, PA6, PA4, PA0 and PA7, the pulse counter, the
  target's UART). Nothing in either depends on the target's core: the word width comes from the PC. The engine's
  `Engine.Poll<TLink, TBoard>(ref link, ref board)` is generic over them with `struct` constraints, so ChipSharp
  compiles one copy per board with direct calls (no interfaces at run time, no heap), and the tests pass fakes.
- The engine keeps its state in static fields (one programmer per firmware; the 8 KB IC buffer is a static array in
  RAM). `Engine.Reset()` starts it afresh (the tests run one at a time).
- A board's main loop is `Engine.Start(ref board);` then `while (true) Engine.Poll(ref link, ref board);`.

### The supplies (step 2)
- `Supplies.Set` regulates a supply against its measurement: it starts at the board model's step for 90 % of the
  voltage, then moves up by 80 % of the distance left (with the volts per step it has seen) until it is within one step
  **below** the request (or within the measurement's tolerance below it, when a step is finer than that), so it is
  never left above it as the board measures it. Each move is confirmed by measuring: after the board's settle time,
  two measurements half that time apart must agree within the measurement's tolerance; a stage slower than its board
  says is waited for (up to 8 times the settle time), and every later move waits as long. It never goes past the model's step
  for 108 % of the request, and a first measurement under half of what the model expects stops it at once: a missing
  +15 V, a broken stage or a divider that reads low cannot push the output far above the request.
- A request above the board's limits (the ESP32: VDD 6.0 V, VPP 11.0 V; easypdkprog 1.3's table needs at most 5.8 V
  and 11.0 V), or one not reached that way, switches both supplies off and answers 'E'. A request above the limit is
  refused, never clamped to it. The one exception: a PMS150G's write, and an 'O' that names the PMS150G, may set VDD
  up to 6.6 V ([The PMS150G](#the-pms150g-66-v-for-its-write-alone)).
- **The +15 V switch** (`IBoard.BoostSwitch`): the op-amp stages' +15 V is on only while a supply is. The engine
  switches it on before either supply's control leaves step 0 (the board waits until it is up: 10 ms on the ESP32 and the RP2s),
  and off once both are back at 0: every time the supplies go off (leaving programming mode, 'Q', a failure, the 5 s
  quiet switch-off), after VDD and VPP. A refused request never switches it on. On the ESP32 it is GPIO27, on the RP2s GPIO7 (the circuit
  in step 2's wiring); a board without a switch does nothing there.
- The supplies are off at start (`Engine.Start`), after any failure, and when the PC has sent nothing for 5 s (the Easy
  PDK keeps an 'O''s voltages after its port closes; a board behind a UART bridge cannot see the close). All LEDs are
  lit while a supply is on.
- The ESP32 measures through its ADC1 with ESP-IDF's line for 12 dB (ChipSharp's `Adc.Volts` plus 142 mV), 16
  readings averaged (about 10 mV apart for a settled supply: the tolerance), and waits 2 ms after each change. The
  ESP32's ADC is accurate to a few percent only: the meter
  checks below find out how far; the ADS1115 is the fix if it is too far.

### When something fails
A failure must never leave VPP or VDD up. Three layers see to it:
- Every command, and run mode's polling, runs inside try/catch (ChipSharp catches .NET's exceptions on the chips with a
  heap, the ESP32 among them, including its own checks of pins, buses and indexes): on any exception run mode stops,
  the pulse counter closes, the supplies go off, the +15 V goes off, the target's lines are released, and the PC gets
  an error frame; the firmware goes on answering.
- What no catch sees (a stack overflow, a CPU fault, an exception the program does not catch) stops the program in
  ChipSharp's fatal stop, which (from ChipSharp 77d988e) sets every DAC to 0 V and off and every PWM output low.
- The +15 V switch is driven as a PWM output held at 100 %, so the fatal stop drives it low too: the stages lose their
  supply as well as their input. At reset the pin is an input and the switch's pull-down keeps the +15 V off.

Not covered: a hang (ChipSharp stops the watchdogs) and the ESP32's double and kernel exceptions, which never reach the
fatal stop: then the DACs and the switch keep driving, and the 220k pull-downs cannot pull against them (they hold the
op-amps' inputs at 0 V only while the DACs are off: at power-up and reset). The LEDs are lit while a supply is on: if
they stay lit and the programmer no longer answers, unplug the 15 V source, then the board.

**The Pico and the RP2350-Zero**: the same three layers. try/catch works, as both chips have a heap. ChipSharp's
failure stop and fault handlers drive every PWM output low, so both RC filters discharge through their GPIO and the
+15 V switch (GPIO7) goes off. At reset every pin is an input: the 220k pull-downs hold the stages' inputs at 0 V and
the switch's 10k holds the +15 V off. Not covered: a hang (no watchdog API), where the PWM keeps its duty. The LEDs
are lit while a supply is on: unplug the 15 V source, then the board.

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
7.4 us a clock (135 kHz, close to the original Padauk writer's speed), 208 us a word read, 810 us a block written. The
write pulses: 16-17 us a flash one (fpdk.c: 15) and 31-32 us an OTP one (fpdk.c: 30); a pin write costs about 3 us on
the ESP32 under ChipSharp, which the timed pulses take off their waits (`IBoard.LineWriteMicroseconds`; 18-19 and
33-35 us without). A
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
words take about 0.65 s to write and 0.23 s to verify on the ESP32. OTP3_1 (PMC251, PMS271: 16-bit words; their write
is not in the Easy PDK either): 'P' finds one as fpdk.c does (the key 0x5A5A5A5A and 27 zero bits on PA4, then the
16 + 1 + 12 bits of its id on PA6, clocked by PA0, with PA7 held low), so easypdkprog names it; anything else on it
answers "not supported".

What could waste a chip, and what the firmware does about it: an OTP bit goes from 1 to 0 once, for good. The firmware
never erases one ('E' is refused without powering the chip), never writes on its own (each 'W' writes each block once,
as the PC asked; nothing is retried), checks the chip's id before every write (another chip, or none, is refused before
a single pulse), refuses a write whose voltages it cannot reach before the first block, and probes at 4.5 / 2.0 V,
where no write can execute. easypdkprog itself blank-checks an OTP chip before writing it and verifies after.

### The PMS150G (6.6 V for its write alone)
The PMS150G is the PMS150C's successor (PDK13, OTP1_2, 1024 x 13, id 0x639), of which the owner has a lot. easypdkprog
1.3 cannot write it; ChipSharp's own client of this protocol does (`chipsharp flash -t pms150g-bare`, ChipSharp's
docs/targets/pms150g.md): it scrambles the words on the PC (the first 32 words of every 64, bits 0/11, 2/6 and 4/9
swapped, as free-pdk's development table says), so to this firmware it is a PMS150C with its own voltages: read at
2.5/5.5 V then 2.0/2.0 V, written at 3.5/6.5 V then 6.5/6.5 V, blocks of 2 words with 8 pulses of 30 us.

- **The write's VDD.** free-pdk's table asks 7.0 V and notes the Easy PDK's ~6.6 V works; the PMS150G datasheet (V0.12,
  9.1.8) says Padauk's own writer may put more than 7.8 V on VDD. This firmware refuses VDD above 6.0 V for every request
  but one: a 'W' whose payload names the PMS150G (id 0x639, OTP1_2, 13-bit words) may set the write's VDD up to 6.6 V
  (`Padauk.Pms150gVddMillivolts`), and only after the chip in the socket has answered with that id at the command's own
  voltages (3.5 V VDD), so another chip, or none, never sees it. The command pair, reads, verifies, blank checks,
  calibration ('C') and run mode ('X') keep 6.0 V. The regulation is the same as for every supply: from below, never left
  above the request, never past 108 % of it.
- **The meter check.** 'O' takes an optional third u32, an IC's id: the PMS150G's lets VDD go up to 6.6 V; without it,
  or with any other, 'O' is as before. `tools\meter.ps1 -Port COM6 -Vdd 6.5 -Vpp 6.5 -Pms150g -Once` sends it.
- **Which board.** The ESP32's VDD stage tops out at 6.6 V (its DAC's 3.3 V times 2) and reaches the 6.5 V ChipSharp
  asks. The Pico's and the RP2350-Zero's top out at 6.33 V (their PWM filters' loss): a PMS150G's write fails there
  before its first pulse (`FPDK_ERROR: setup high vpp/high vdd failed`, ChipSharp says so), the chip still blank. Use the
  ESP32 board for the PMS150G.
- **Unchanged:** VPP before VDD into programming mode, VDD off before VPP out, the +15 V on only while a supply is,
  everything off on a failure, the 5 s quiet switch-off.

Checked in ChipSharp's simulators (ChipSharp branch w3/pms150g): the ESP32 firmware with a simulated PMS150G in chipsim's
socket, written by ChipSharp's client at VDD 6.50 V, verified, its IHRC calibrated (2 MHz and 8 MHz) and read back; the
same client against the firmware before this change stops at the write's voltages, the chip blank; the Pico in
rp2040-sim writes PMS150G words at 6.3 V and refuses 6.5 V. Not yet on a real board.

**Real-board steps for the PMS150G** (after step 6's PMS150C has passed on the ESP32 board):
1. Flash this firmware (with the PMS150G's change) to the ESP32 board: the LEDs flash 100 ms;
   `easypdkprog -p COM6 -v probe` still says `Hardware:9.1`, "Nothing found." with the socket empty.
2. Meter, socket empty: `tools\meter.ps1 -Port COM6 -Vdd 6.5 -Vpp 6.5 -Pms150g -Once`: VDD (socket pin 5 to 12) 6.4 to
   6.5 V, VPP (pin 8 to 12) 6.4 to 6.5 V, never above 6.6 V. The same without `-Pms150g`: "REFUSED", both off. Below
   6.4 V for VDD: stop and report the reading.
3. A PMS150G-S08 in the SOP8 clamshell (pin 1 at the socket's pin 5), LEDs dark: `easypdkprog -p COM6 -v probe` says
   `found.`, `TYPE:OTP` and `Unsupported IC` (easypdkprog 1.3 does not know it).
4. One chip: `.tools\chipsharp\chipsharp.exe flash ..\ChipSharp\examples\padauk-blink\bin\Release\net10.0\PadaukBlink.dll
   -t pms150g-bare --port COM6`: "the socket holds a PMS150G", "blank: writing it", "written and verified", "IHRC
   calibrated: about 2000000 Hz", "written, verified and read back". On a breadboard (3.3-5 V, an LED on PA4) it blinks.
   The same command again: "already holds this program", nothing written.
5. A second chip with `padauk-hello` on `pms150g-bare-8mhz`, then `easypdkprog -p COM6 start`: `Connected @115200 baud`,
   `Hello World!` lines.

### Calibration (step 4)
easypdkprog replaces the program's calibration marker with a loop (`Calibration.cs` has it in words) that toggles PA3
once every 7 cycles and moves the trim register one step in each pass that sees PA4 high. `Calibration.cs` follows
fpdk.c: the IC powered at the voltage asked for (VPP off), then for each trim (IHRC 1 to 0x9F; ILRC 0 to 0xF0 by 0x10)
one step, through the board's pulse counter (`PulseCounter.Gate`: PA4 high from a falling edge of PA3 for exactly one
pass), and PA3's frequency measured (`PulseCounter.Measure`) over about 4000 of its periods (10 to 250 ms: 14 ms for
ChipSharp's 2 MHz PFS154 clock, 0.03 %); times 7 that is the system clock; the trim nearest the clock asked for is
answered with its clock. The bandgap: PA0 read after each step. A sweep whose clock never moved fails ("Calibration
failed") instead of answering an untrimmed value. A whole IHRC sweep takes about 2.3 s (easypdkprog allows 10 s).

**8 MHz: the first thing to watch on the real ESP32.** At an 8 MHz system clock (ChipSharp's `pfs154-bare-8mhz` builds
calibrate there, `padauk-hello` among them; `pfs154-bare` at 2 MHz) PA3 runs at 1.14 MHz, and each step's gate must drop PA4 within 625 ns of a falling
edge of PA3, or the IC sees it high in 2 passes and the trim moves 2 steps: a wrong answer. ChipSharp's ESP32 `Gate`
did that in chipsim until ChipSharp ebb9d67; since then a 1-period gate is exact at 8 MHz in chipsim, with 125 ns to
spare. chipsim does not model the GPIO matrix's input synchronisation (about 50 ns on the chip), so the real board is
the test: step 4's item 4 below, with the logic analyzer. `tools\emulator-check.ps1` calibrates at 2, 4 and 8 MHz.

A note on levels: the PFS154 is guaranteed to read a high only from 0.7 x VDD (its datasheet's DC characteristics: VIH 0.7 x VDD on the IO pins but PA5): 3.5 V at the 5.0 V
ChipSharp's PFS154 programs calibrate at, more than the ESP32's (and the Easy PDK's STM32's) 3.3 V on PA4. Its real
threshold is well below that, so it should work; if a calibration fails with a PA3 that runs but never changes speed
(the capture below shows it), the IC is not seeing PA4: calibrating at 4.0 V (free-pdk's own examples do:
`EASY_PDK_CALIBRATE_IHRC(8000000, 4000)`) is the fix, a change on ChipSharp's side (PadaukRuntime's `CalibrationMillivolts`).

### Run mode (step 5)
'X' powers the IC at the VDD easypdkprog's `start` asks for (`-r`, 5.0 V by default), then opens the board's UART2
(GPIO23 RX from PA7, GPIO22 TX to PA0; only once VDD is up, so it never drives an unpowered IC) and waits for its
program's first character, which should be 'U' (0x55, as for the Easy PDK): ChipSharp's `Uart.DetectBaud` times it with
the ESP32 UART's own speed detection and runs the UART at its speed (the standard one within 3 %). easypdkprog shows
"Connected @115200 baud", then everything the IC sends after that character; what is typed goes to the IC. 'Q' (Esc in
easypdkprog) stops it: `Uart.Close`, the pins released, VDD off. (Before ChipSharp ebb9d67 the board timed the 'U''s
low pulses with `Pin.PulseIn`, which on the ESP32 read 8.7 us pulses as 8: 115200 baud came out as 125000.) The ESP32
sends to PA0 at 3.3 V: a program reading it at VDD 5 V has the same 0.7 x VDD question as PA4 above; `easypdkprog -r
3.3 start` avoids it. On the Pico and the RP2350-Zero: UART1 (GPIO9 RX from PA7, GPIO8 TX to PA0); `Uart.DetectBaud`
times the 'U' on SysTick, with the interrupts off for that character.

### Versions ('I')
`FREE-PDK EASY PROG - HW:9.1 SW:0.8 PROTO:1.3`. easypdkprog accepts a programmer only with **PROTO 1.3** exactly; HW
and SW it only prints. **HW 9.n** marks this repository's programmers, far from the Easy PDK boards' 1.x, with n the
board (1 = the classic ESP32, 2 = the RP2040 Pico, 3 = the RP2350-Zero); **SW 0.n** is this firmware at step n (0.8 now: the PMS150G's write VDD), going up with the steps.

### Talking to easypdkprog
- easypdkprog opens the port at 115200, raises DTR, empties its input and sends 'I', then waits **50 ms** for the
  answer. The ESP32 answers within a fraction of a millisecond (the 48-byte answer then takes 4.2 ms on the wire).
- The Easy PDK (a USB device) forgets a half-received frame when the PC opens the port; behind a USB-UART bridge the
  ESP32 cannot see that, so a frame left unfinished for 25 ms is dropped instead (easypdkprog never pauses inside a
  frame).
- DTR coming on does not reset an ESP32-DevKitC: its auto-reset circuit resets the chip only while RTS is on and DTR
  off. Whether a given PC leaves RTS on when easypdkprog opens the port is what the board check below finds out: the
  LEDs flash for 100 ms whenever the firmware starts.
- The RP2s' USB builds answer only while a program on the PC holds the port open with DTR or RTS on (ChipSharp's
  ConsolePort on a CDC serial port): easypdkprog raises DTR, and tools\meter.ps1 and tools\link-test.ps1 do too.
  Opening the port never resets an RP2.
- 'P' tries a flash IC, then OTP1_2, OTP2_2, OTP2_1 and OTP3_1, as the Easy PDK does. An OTP3_1 IC's 'R', 'Z', 'W',
  'V' answer 0xFFFF ("FPDK_ERROR: unknown"), as does an OTP IC's 'E'; a failed 'C' or
  'X' an error frame ("Calibration failed", "Could not start IC"); 'D' gets no answer, as on the Easy PDK.

## Build, test, check in the simulator

Needs the .NET 10 SDK, the ChipSharp checkout next to this folder (`..\ChipSharp`, or `-p:ChipSharpRoot=<folder>\`)
and its ESP32 toolchain (`chipsharp setup -t esp32-devkitc`).

```
powershell -ExecutionPolicy Bypass -File tools\setup-chipsharp.ps1     # chipsharp + chipsim from ..\ChipSharp into .tools\
dotnet test tests\PdkSharp.Tests                               # the engine on the PC
powershell -ExecutionPolicy Bypass -File tools\build.ps1               # the ESP32 firmware
powershell -ExecutionPolicy Bypass -File tools\emulator-check.ps1      # the firmware in chipsim esp32, byte for byte
powershell -ExecutionPolicy Bypass -File tools\build.ps1 -Board pico                # or -Board rp2350-zero; -Link uart; -Sense ads1115
powershell -ExecutionPolicy Bypass -File tools\emulator-check-rp2.ps1 -Board pico   # rp2040js / rp2350js, the same options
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
Step 6, the complete ESP32 programmer (ChipSharp 77d988e): 51 KB (52,176 bytes; iram 43.6 KB, dram 17.2 KB and the
128 KB heap; with ChipSharp ebb9d67 and `Uart.DetectBaud`: 53,008 bytes, iram 44.5 KB, dram 17.1 KB and the 256 KB
heap). In the check, 'P' with an empty socket now also tries the three OTP kinds after the flash one, each with
VPP up before VDD and VDD off before VPP: 261 clocks. `tools\bench.ps1` times the bit sequences and checks the write
pulses on the same build: 512 flash write pulses of 16-17 us, 256 OTP ones of 31-32 us on PA4, each while the clock is
held high. The check also calibrates at 2 and 8 MHz (159 gates of exactly 1 pass each) and runs run mode at 57600 and
115200 baud (ChipSharp's Padauk console at 2 and 8 MHz).
The cores and the +15 V switch (ChipSharp 2fda028): 63,376 bytes (iram 53.7 KB, dram 18.6 KB and the 256 KB heap;
57,728 bytes before, the switch's PWM driver most of the difference). 'P' now tries OTP3_1 too: 5 tries, 320 rising
edges on GPIO18 (OTP3_1's key: 59) and 29 on GPIO22 (PA0, its id's clock), and each try switches the +15 V (GPIO27)
on 10 ms before VPP's DAC moves and off after VDD's and VPP's DACs are at 0; the refused 'O' never switches it on.
The check's stimuli after a supply comes on (PA0 low for the bandgap, the IC's 'U' in run mode) are 10 ms later than
before, for the +15 V's start. `tools\bench.ps1` builds the same image as before, byte for byte.
With ChipSharp's simulated socket and ADS1115 (ChipSharp 3881621), the checks run 'P' with each of nine chips and an
empty socket, easypdkprog's flows on a PFS154 and a PMS150C, and the RP2 ADS1115 builds on a real ADS1115 ('U' 3300 /
1999 / 4498 mV).
The RP2s need `chipsharp setup -t pico-usb` (or `-t rp2350-zero-usb`: LLVM, plus Node.js with `--with-emulators`) and,
for the check, `npm ci` once in `..\ChipSharp\tools\rp2040-sim` and `..\ChipSharp\tools\rp2350-sim`. The second host
(ChipSharp eec5e88): pico-usb 44.3 KB flash (RAM 10.9 KB and the 224 KB heap), rp2350-zero-usb 47.0 KB (10.2 KB and
the 480 KB heap); the UART builds 4-5 KB less, the ADS1115 ones 3 KB more. The check runs both boards on both links:
the link's frames, 'U', an 'O' above the limit refused with no PWM moved and the +15 V off, 'P' (5 tries, each +15 V
on, VPP then VDD up, VDD then VPP off, +15 V off; 320 clocks on PA3 and 29 on PA0), 'C' IHRC at 2, 4 and 8 MHz (159
gates of exactly 1 pass), 'C' bandgap, run mode at 9600, 57600 and 115200 baud, 'Q' VDD then the +15 V off. The
ADS1115 builds: only a missing ADS1115 (the simulators have none yet): 'U' 0 / 0 and every supply refused.


The ESP32 check probes a simulated PMS150G (0x18e40), writes 4 words at VDD 6.5 V and reads them back as the chip keeps them; a write at 6.7 V is refused by the firmware and one at 6.0 V is not taken by the chip; the RP2 checks probe it too.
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
| 22 | target PA0 (run mode: to the target's RX, UART2 TX; an OTP3_1 chip's second clock in 'P') | 5 |
| 23 | target PA7 (run mode: from the target's TX, UART2 RX; held low in an OTP3_1 chip's 'P') | 5 |
| 27 | the +15 V switch (high = on; a PWM output held at 0 or 100 %) | 2 |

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

 The +15 V switch (recommended; the Easy PDK switches its boost the same way): a PNP in the boost's input, turned on by
 GPIO27 through an NPN. The firmware turns it on only while a supply is on.
   ESP32 5V pin --- PNP emitter;  PNP collector --- MT3608 VIN+;  MT3608 VIN- --- GND
   PNP base --[10k]-- 5V;   PNP base --[1k]-- NPN collector;  NPN emitter --- GND
   NPN base --[10k]-- ESP32 GPIO27;  NPN base --[10k]-- GND    (GPIO27 high: +15 V on; low, reset or a failure
                                                              stop: off; the 10k to GND holds it off at reset)
   PNP: one for 0.5 A (S8550 / BC327 class); NPN: any small one (S8050 / BC337 / 2N3904).
   With the PD trigger board instead: the same switch in its 15 V output (the emitter and the base's 10k at 15 V, a
   2.2k in place of the 1k, a PNP for 25 V or more such as the BC327).
 Without the switch the firmware runs as before: the +15 V simply stays on, and GPIO27 drives nothing.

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
| 100 nF ceramic capacitors | step 2: rail decoupling, op-amp outputs; the RP2s' RC filters | owned (100 nF x100 in the orders, 2026-12-19 inventory) |
| +15 V: an MT3608 boost module set to 15 V, or a USB-C PD trigger board set to 15 V | step 2: the op-amp supply | MT3608 modules owned (x15, in the orders); the PD board owned, but it needs a PD charger that offers 15 V |
| PNP (S8550 / BC327), NPN (S8050 / BC337 / 2N3904), 10k x3, 1k (2.2k with the PD board) | the +15 V switch | owned (transistor and resistor kits) |
| **A digital multimeter** | step 2: the meter checks | **check**: not in the orders nor the buy list |
| **Schottky diodes: BAT43 or BAT85 (DO-35), or BAT54S (SOT-23) + adapter** | step 3: 10 clamps on the target lines | **buy** (not in hand yet; only 1N4148 owned: they clamp too high; 1N5817/1N5819 are too slow) |
| ADS1115 module | optional precise voltage sense (I2C) | owned |
| DIP-16 socket | the target socket | owned |
| **SOP8 150 mil to DIP8 clamshell socket** | SOP-8 Padauk chips | **buy** (with the chips) |
| Breadboard / proto board, LCR-T4 tester | building, checking parts | owned |
| BSS138 level-shifter modules | NOT for the target lines (target VDD sweeps 2-5.8 V) | owned, unused |
| Padauk chips: PFS154 x100, PFS173 x70, PFS122 x20, a lot each of PMS171B, PMS150C and PMS150G ([the chips](#the-chips-pdk13-pdk14-pdk15)) | the targets | in the orders; none in a socket before step 2's checks |

## The RP2040 Pico and the RP2350-Zero (ChipSharp targets `pico-usb` and `rp2350-zero-usb`)

The same engine on a Raspberry Pi Pico (RP2040; the "RP2040 PICO TYPE-C" clone is the same) and a Waveshare
RP2350-Zero (RP2350A). They have no DAC, so each supply's control is PWM through a two-pole RC filter. They measure
with their own ADC (or an ADS1115), switch the stages' +15 V on GPIO7, and talk to the PC on their own USB port
(ChipSharp's ConsolePort: a "USB Serial Device", ids 1209:0001, no driver) or on UART0 through a USB-UART adapter. 'I'
answers HW:9.2 on the Pico and HW:9.3 on the RP2350-Zero. The analog stage, the socket and the target lines are steps
2 and 3's; only the control side and the pins change. Checked in rp2040js and rp2350js only.

Build: `tools\build.ps1 -Board pico` (artifacts\pico-usb\PdkSharp.Pico.uf2) or `-Board rp2350-zero`
(artifacts\rp2350-zero-usb\PdkSharp.Rp2350Zero.uf2). Add `-Link uart` for the adapter build (targets pico, rp2350-zero)
and `-Sense ads1115` for the ADS1115 one (artifacts\<target>-ads1115\). Flash: hold BOOTSEL (on the RP2350-Zero: BOOT)
while plugging the board in, then `.tools\chipsharp\chipsharp.exe flash artifacts\pico-usb\PdkSharp.Pico.uf2 -t pico-usb`,
or copy the .uf2 to the RPI-RP2 / RP2350 drive. A USB build that is already running takes the next flash through its
1200-baud touch.

### What changes against the ESP32
- **Control**: PWM at 30 kHz with 4096 steps, both supplies on PWM slice 1 (GPIO2 VPP, GPIO3 VDD), each through 4.7k /
  100 nF / 4.7k / 100 nF into its LM358 stage's + input, where the 220k pull-down stays. A step is 1.5 mV on VDD and
  3.0 mV on VPP (the ESP32's DAC: 26 and 54 mV); about 0.4 mV of ripple is left at the filter. The model counts the
  filter's loss into the 220k (x0.959): VDD 6.33 V, VPP 12.47 V at the top step. A change settles to 0.1 % in about
  5 ms; the board says 5 ms, and the regulation confirms each move by measuring.
- **Sense**: the chip's 12-bit ADC on GPIO26 (VDD /6) and GPIO27 (VPP /6), 16 readings averaged (15 mV closeness). Its
  reference is the board's 3.3 V: the meter checks show how close it is. Or the ADS1115 build: I2C0 (GPIO4 SDA, GPIO5
  SCL, ADDR to GND: 0x48), A0 and A1 on the same dividers, +-2.048 V, 860 readings a second (5 mV closeness). A missing
  ADS1115 reads 0 V, and every supply request is then refused.
- **The +15 V switch**: step 2's circuit with the board's 5 V (Pico: VBUS, pin 40; RP2350-Zero: its 5V pin) at the
  PNP's emitter and GPIO7 through 10k at the NPN's base. Optional.
- **Pulse counter**: PA3 (GPIO10) counted by a PIO state machine; PA4 (GPIO12) is the gate's output. A 1-period gate is
  exact at 8 MHz in the simulators.
- **Run mode**: UART1 (GPIO8 TX to PA0, GPIO9 RX from PA7).
- **Levels**: the RP2040's pins are not 5 V tolerant; the RP2350's take 5 V only while the board is powered, and never
  GPIO26-29. Both get 1 kohm and Schottky clamps on every target line, as in step 3. The RP2350's erratum E9 (an input
  with only its own pull-down can stay near 2.2 V) needs **4.7k pull-downs to GND at the socket on PA3, PA6 and PA7** on
  the RP2350-Zero.

### Pin maps

| GPIO | Pico (RP2040) | RP2350-Zero |
|---|---|---|
| 0, 1 | UART0 TX, RX to the PC (UART build only) | the same |
| 2 | PWM 1A -> RC -> VPP stage | the same |
| 3 | PWM 1B -> RC -> VDD stage | the same |
| 4, 5 | I2C0 SDA, SCL to the ADS1115 (ADS1115 build only) | the same |
| 6 | button to GND (pull-up) | the same |
| 7 | the +15 V switch (PWM held at 0 or 100 %) | the same |
| 8 | PA0 (socket pin 11): UART1 TX; OTP3_1's second clock in 'P' | the same |
| 9 | PA7 (socket pin 6): UART1 RX | the same |
| 10 | PA3 = ICPCK (socket pin 9), the pulse counter | the same |
| 11 | PA6 = ICPDA (socket pin 7) | the same |
| 12 | PA4 (socket pin 10) | the same |
| 13 | - | LED 1 (330 ohm; the board's own LED is a WS2812, unused) |
| 14, 15 | LED 2, LED 3 (330 ohm) | the same |
| 25 | LED 1 (the Pico's own) | - |
| 26 | ADC0 <- VDD /6 | the same |
| 27 | ADC1 <- VPP /6 | the same |

```
 RP2 GPIO2 --[4.7k]--+--[4.7k]--+--- LM358 VPP stage's + input (pin 5)    (GPIO3: the same into pin 3, VDD)
                   [100nF]    [100nF]  +--[220k]-- GND
                     GND        GND
 RP2350-Zero only: 4.7k from socket pins 9 (PA3), 7 (PA6) and 6 (PA7) to GND.
 UART build: the adapter's RX to GPIO0, its TX to GPIO1, GND to GND (3.3 V levels).
```

### Parts (besides steps 2 and 3)

| Part | Have? |
|---|---|
| Pico (or Type-C clone) or RP2350-Zero, and a USB cable | owned |
| 4.7k x4 (filters), plus x3 for the RP2350-Zero's E9 pull-downs | owned (1 % kit) |
| 100 nF ceramic x4 (filters) | owned (the 100 nF x100 in the orders) |
| ADS1115 (ADS1115 build only) | owned |
| USB-UART adapter (UART build only) | owned |

### Real-board steps (the Pico; the RP2350-Zero's differences at the end)
1. Build step 2's analog stage with the RC filters above (and the switch on GPIO7 if wanted), nothing in the socket;
   meter the +15 V source (14.5-15.5 V) before anything is connected to the board.
2. Build and flash; all LEDs flash for 100 ms at start.
3. `easypdkprog -p COMx -v probe`: `Hardware:9.2 Firmware:0.8 Protocol:1.3`, then "Nothing found."; then
   `easypdkprog -v probe` without `-p` must find the board; then `tools\link-test.ps1 -Port COMx`.
4. Step 2's meter checks, items 1-7, with `tools\meter.ps1 -Port COMx`: the readback within 15 mV below each target and
   the meter within 3 %, VPP's ripple on the meter's AC range under 10 mV, the limits refused, the 5 s quiet
   switch-off, a missing +15 V refused, the switch's rail below 0.5 V idle and after a reset and 14.5-15.5 V while a
   supply is on. Readings more than 3 % off: the ADS1115 build, and repeat.
5. Step 3's wiring with the pins above and a **PFS154**: step 3, items 1-8.
6. Step 4 (calibration at 2 MHz, then padauk-hello at 8 MHz, with the logic analyzer on PA3 and PA4: each PA4 pulse
   must span exactly one PA3 rising edge), then step 5 (run mode at 115200).
7. Step 3b (a PFS173, then a PFS122), then step 6 (a PMS171B, then a PMS150C), never with `--noblankchk`, `--noverify`
   or `--nocalibrate`.

The RP2350-Zero: build with `-Board rp2350-zero`; 'I' gives `Hardware:9.3`; the first flash uses the BOOT button; LED 1
is GPIO13; the three 4.7k pull-downs must be in place before step 5 (without them, reads of PA3, PA6 and PA7 can go
wrong).

## Real-board checklist for step 1 (no chip in any socket; nothing wired but optional LEDs/button)
1. Build as above, then flash: `.tools\chipsharp\chipsharp.exe flash src\PdkSharp.Esp32\bin\Release\net10.0\PdkSharp.Esp32.dll -t esp32-devkitc --port COM6`
   (your board's port). With LEDs wired, all three flash for 100 ms when it starts.
2. Install easypdkprog: `.tools\chipsharp\chipsharp.exe setup -t pfs154-bare`.
3. With the port: `easypdkprog -p COM6 -v probe`. Expected: `FREE-PDK EASY PROG - Hardware:9.1 Firmware:0.8 Protocol:1.3`,
   then `Probing IC... Nothing found.` (an empty socket). Watch the LEDs: if they flash as easypdkprog starts,
   opening the port reset the board (report it; easypdkprog then says it found no programmer).
4. Without the port: `easypdkprog -v probe`. Expected: `Searching programmer... found: COM6` and the same lines. (The
   search opens every lower-numbered COM port with DTR on: unplug other boards, an Uno would reset.)
5. 'L' and 'B': `powershell -ExecutionPolicy Bypass -File tools\link-test.ps1 -Port COM6`: the version, then LED 1, 2,
   3, all, none (0.7 s each), then 10 s of button presses shown as pressed/released.
6. ChipSharp's port detection: `.tools\chipsharp\chipsharp.exe flash ..\ChipSharp\examples\padauk-blink\bin\Release\net10.0\PadaukBlink.dll -t pfs154-bare`
   (build that example first with `dotnet build -c Release` in its folder) without `--port`: the flash should say it
   found the programmer on COM6 by its version answer, then fail at easypdkprog's erase with `FPDK_ERROR: command ack
   failed / wrong icid` (an empty socket: nothing is written).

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
7. The +15 V switch (if wired), the meter on the LM358's pin 8: below 0.5 V with the firmware idle (no supply on) and
   right after a reset; `tools\meter.ps1 -Port COM6 -Vdd 2.0 -Vpp 4.5`: 14.5-15.5 V while it shows the readback; Enter:
   it falls (slowly: only the LM358 draws on the 47 uF). The limits of item 4 never switch it on (the meter stays below
   0.5 V).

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
3. Build ChipSharp's blink for the PFS154 (`dotnet build -c Release` in `..\ChipSharp\examples\padauk-blink`, then
   `.tools\chipsharp\chipsharp.exe build ..\ChipSharp\examples\padauk-blink\bin\Release\net10.0\PadaukBlink.dll -t pfs154-bare -o artifacts\padauk-blink`)
   and write it: `easypdkprog -p COM6 -n PFS154 --nocalibrate write artifacts\padauk-blink\PadaukBlink.hex`:
   `Erasing IC... done.`, `Writing IC (N words)... done.` (easypdkprog verifies after writing; `-v` shows it).
   `--nocalibrate` keeps the calibration out of this step (step 4 checks it): the oscillator runs untrimmed (a few
   percent off), which a blink does not mind.
4. Read it back: `easypdkprog -p COM6 -n PFS154 read back.hex`, and compare with the .hex you wrote (the same words where
   the program is, 0x3FFF after it).
5. (Left out: `chipsharp flash`, which also calibrates, is step 4's item 1.)
6. Erase: `easypdkprog -p COM6 -n PFS154 erase`: `Erasing IC... done.`; then item 2's read shows it blank again.
7. Another chip's name: `easypdkprog -p COM6 -n PFS173 read x.hex` with the PFS154 in: `FPDK_ERROR: command ack failed
   / wrong icid`.
8. Run it: take the chip out (power off first) and wire it as the padauk-blink README says (5 V, an LED on PA4); it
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
1. `.tools\chipsharp\chipsharp.exe flash ..\ChipSharp\examples\padauk-blink\bin\Release\net10.0\PadaukBlink.dll -t pfs154-bare`
   now completes: it erases, writes, verifies, then shows `IHRC calibrated: about 2000000 Hz for 2000000 Hz at 5.00 V
   (IHRCR 0x..)` and writes the result in. (easypdkprog alone: `easypdkprog -p COM6 -n PFS154 write
   artifacts\padauk-blink\PadaukBlink.hex`, without `--nocalibrate`: `* IHRC SYSCLK=2000000Hz @ 5.00V ... calibration
   result: 1999...Hz (0x..)  done.`) The calibration takes 2-3 s.
2. The clock, while it calibrates: run item 1 again with the logic analyzer on PA3 (socket pin 9, CH0) and PA4 (pin 10,
   CH1), 8 MHz, 5 s. PA3 is a square wave at the system clock / 7 (about 286 kHz for 2 MHz) whose frequency steps up
   (159 steps) after each short high pulse on PA4, one PA3 period long, with about 14 ms between them. A PA3 that never
   changes speed while PA4 pulses: the IC does not see PA4 high (see "A note on levels" above): send the capture.
3. The clock, running: take the chip to its blink circuit (5 V, LED on PA4): the logic analyzer on PA4 shows 500 ms
   high, 500 ms low; within 1 % (an untrimmed chip, written with `--nocalibrate`, is several percent off).
4. ChipSharp's hello-world at 8 MHz: build it (`dotnet build -c Release` in `..\ChipSharp\examples\padauk-hello`, then
   `.tools\chipsharp\chipsharp.exe build ..\ChipSharp\examples\padauk-hello\bin\Release\net10.0\PadaukHello.dll -t pfs154-bare-8mhz -o artifacts\padauk-hello`:
   `program 421 words of 2016 words`) and write it: `easypdkprog -p COM6 -n PFS154 write
   artifacts\padauk-hello\PadaukHello.hex` shows `* IHRC SYSCLK=8000000Hz @ 5.00V ... calibration result: ...Hz (0x..)
   done.` (or `.tools\chipsharp\chipsharp.exe flash ..\ChipSharp\examples\padauk-hello\bin\Release\net10.0\PadaukHello.dll
   -t pfs154-bare-8mhz`, which ends `IHRC calibrated: about 8000000 Hz for 8000000 Hz at 5.00 V`). PA3 runs at 1.14 MHz
   during it: the pulse counter's gate has 625 ns per pass to act in. **The first thing to watch on the
   real ESP32** ("8 MHz" in "Calibration" above): capture it with the logic analyzer on PA3 (CH0) and PA4 (CH1), 24 MHz
   or more: each PA4 pulse must hold across exactly one rising edge of PA3 (high after a falling edge, low again before
   the next one ends); the program's clock afterwards within 1 % (a hello-world's text arrives in step 5). A PA4 pulse
   spanning two rising edges: send the capture before any OTP chip.

## Step 5: run mode (after step 4)
1. With `padauk-hello` written (step 4, item 4): `easypdkprog -p COM6 -n PFS154 start`: `Running IC (5.00V)...
   IC started, press [Esc] to stop.`, then `Connected @115200 baud` and a `Hello World!` line every half second. Esc:
   `IC stopped`, VDD off (meter on socket pin 5: below 0.05 V). (chipsim shows the same without a chip:
   `.tools\chipsim\chipsim.exe pfs154 artifacts\padauk-hello\PadaukHello.hex --console PA7 --ms 1600`.)
2. `easypdkprog -p COM6 -n PFS154 -r 3.5 start`: the same at 3.5 V, the lowest VDD at which the PFS154 runs at 8 MHz
   (PFS154 datasheet V1.07, 4.1: IHRC/2 from 3.5 V; this list's earlier 3.3 V is below it).
3. If nothing comes: the logic analyzer on PA7 (socket pin 6): the program's 'U' about 0.5 s after VDD is up (5 low
   pulses of one bit, 8.6 us at 115200), the line idle for 16 bits, then its text. No 'U' means no connection: the
   firmware waits for it, as the Easy PDK does.

## Step 3b: the other flash chips (after step 3)
The same checks as step 3, items 1-7, with each chip's name and size ([the chips](#the-chips-pdk13-pdk14-pdk15)):
- A **PFS122** (PDK14, FLASH_2) through `-n PFS172` (easypdkprog 1.3 has no PFS122; ChipSharp's `pfs122-bare` builds for
  it): `probe` should answer `ICID:0xCA6`; `read` 2048 words; write ChipSharp's padauk-blink built with
  `-t pfs122-bare`. Its write and erase run at VDD 5.3 V with VPP off.
- A **PFS173** (PDK15, FLASH_1, 15-bit words), once ChipSharp's PDK15 target is merged: `probe` `ICID:0xEA2`; `read`
  3072 words (a new chip reads 0x7FFF in every word but 0xBE0-0xBEF); write, verify, calibrate with ChipSharp's
  padauk-blink and padauk-hello built for it.

## Step 6: OTP chips (only after steps 3 and 4 passed on flash chips)
Step 4's item 4 included: padauk-hello below calibrates at 8 MHz too, and a wrong calibration wastes the chip.

**Each try costs a chip.** An OTP chip is written once: it cannot be erased, and a second write can only clear more
bits, never undo the first. Use only ChipSharp's own builds here, written with `chipsharp flash`, whose OTP check reads
the chip first and refuses one that holds anything but blank words or this very program. Never pass `--noblankcheck`,
`--noverify` or `--nocalibrate` to easypdkprog for an OTP chip.

A **PMS171B** first (PDK14, OTP2_2: ChipSharp's `pms171b-bare` targets). With the board and the 15 V source unplugged,
put a PMS171B-S16 in the socket through an SOP16-to-DIP16 adapter (its pins 5-12 are the socket's, as a PFS154-S16's);
plug both back in.
1. `easypdkprog -p COM6 -v probe`: `Probing IC... found.`, `TYPE:OTP RSP:0x...`, `IC is supported: PMS171B ...
   ICID:0xD36`. (The probe writes nothing: its voltages are too low for that.)
2. `easypdkprog -p COM6 -n PMS171B read blank171.hex`: `Reading IC (1536 words)...done.`; a new chip reads 0x3FFF
   everywhere but its factory words at 0x5F6-0x5FF.
3. Build ChipSharp's hello-world for it (`dotnet build -c Release` in `..\ChipSharp\examples\padauk-hello`), then
   write it once: `.tools\chipsharp\chipsharp.exe flash ..\ChipSharp\examples\padauk-hello\bin\Release\net10.0\PadaukHello.dll
   -t pms171b-bare-8mhz`. Expect the chip found blank ("writing it, once and for good"), easypdkprog's `Writing IC (N
   words)... done.` with no "Erasing" line (an OTP chip is not erased), then `IHRC calibrated: about 8000000 Hz for
   8000000 Hz at 5.00 V`.
4. `easypdkprog -p COM6 -n PMS171B read back171.hex`: the program's words where it is, 0x3FFF after it. The same
   `chipsharp flash` again must say the chip already holds this program and write nothing.
5. `easypdkprog -p COM6 -n PMS171B start`: `Connected @115200 baud`, `Hello World!` lines (step 5).

A **PMS150C** (PDK13, OTP1_2, 13-bit words) once ChipSharp's PDK13 target is merged: the same five items with
`-n PMS150C` and its target (a PMS150C-S08 in the SOP8 clamshell or a PMS150C-D08, pin 1 at the socket's pin 5; probe
`ICID:0xA16`; 1024 words, a new chip 0x1FFF everywhere but 0x3F6-0x3FF). Until then, no PMS150C is written: no outside
program goes into an OTP chip.

What a failure looks like:
- `ERROR: Blank check failed.` (or `FPDK_ERROR: chip is not blank`, or `chipsharp flash` saying the chip already holds a
  program): the chip was written before; it is used up, take a new one. Nothing was written this time.
- `FPDK_ERROR: command ack failed / wrong icid`: not the chip named, or not seated, or a line not connected; nothing
  was written.
- `FPDK_ERROR: setup high vpp/high vdd failed`: VPP 10.5 V not reached (a 15 V source that gave 12 V cannot); nothing
  was written.
- `ERROR: Verify failed.` (or `FPDK_ERROR: verify failed`) after the write: the chip holds something other than the
  program and is wasted. Before using another chip, capture a write on a flash chip (step 3) and send it.
- `Calibration failed`: the program is written but its calibration loop is still in place of the trimmed value: the
  chip is wasted too.

A capture of an OTP write (if something goes wrong): CH0 ICPCK (pin 9), CH1 PA4 (pin 10, the data to the chip), CH2
PA6 (pin 7, the chip's data), CH3 VDD (pin 5); SPI decoder with MOSI on PA4: the key `5A 5A 5A 57` (a PMS171B;
`A5 A5 A5 A7` a PMS150C), then blocks of 2 x 14 + 12 bits (a PMS150C: 2 x 13 + 12), each followed by a clock held
about 480 us high while PA4 toggles 8 times.

