# Changelog

## Unreleased

- **Version 0.8.** 'I' answers "FREE-PDK EASY PROG - HW:9.n SW:0.8 PROTO:1.3": the firmware with the PMS150G's write VDD
  below (0.7 was steps 1-6 and the second host).
- **The PMS150G's write VDD, up to 6.6 V, for that chip only.** A 'W' whose payload names the PMS150G (its id 0x639,
  OTP1_2, 13-bit words) may set the write's VDD up to 6.6 V (`Padauk.Pms150gVddMillivolts`), and only after the chip in
  the socket has answered with the PMS150G's id at the command's own voltages; every other request keeps the boards'
  6.0 V limit, refused above it as before, and the regulation still never leaves a supply above the request. An 'O'
  with a third u32, the PMS150G's id, may set VDD up to 6.6 V too, for the meter check before the first PMS150G
  (`tools\meter.ps1 -Pms150g`); without it 'O' is as before. The power-up and power-down order, the +15 V switch and
  everything off on a failure are unchanged. For ChipSharp's own client of the Easy PDK protocol (`chipsharp flash -t
  pms150g-bare`), which writes the PMS150G's scrambled words over protocol 1.3 at VDD 6.5 V; easypdkprog 1.3 cannot write
  the chip. The ESP32 board reaches 6.5 V (its stage's top is 6.6 V); the Pico's and the RP2350-Zero's stage tops out at
  6.33 V, so a PMS150G's write fails there before its first pulse, nothing written. Checked in ChipSharp's simulator (a
  PMS150G in chipsim's socket, written, verified and calibrated by ChipSharp's client); not yet on a real board.
