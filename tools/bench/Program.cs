// PdkSharp. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.
//
// The bit sequences' cost on the classic ESP32 (40 MHz under ChipSharp), timed in ChipSharp's simulator: each part
// between two marker edges, which chipsim prints with their times (tools\bench.ps1). The board is the ESP32 board's
// target lines (GPIO18 clock, GPIO19 data) with no supplies: nothing is in the socket, the data line reads 0.
//   GPIO4  high: 256 flash words read (13 + 14 + 1 clocks each, the first data bit held 5 us)
//   GPIO16 high: 64 FLASH_1 write blocks (4 x 14 + 13 bits, 8 clocks of 15 + 15 us, 1 clock)
//   GPIO17 high: one command key and its 16-bit answer (49 clocks)
//   GPIO2  high: 32 OTP1_2 write blocks (the PMS150C's: 2 x 13 + 12 bits on PA4, GPIO21; then the clock held high while
//                PA4 toggles 8 x (30 + 30 us)); words and addresses 0, so PA4's only highs are the toggles

using System;
using ChipSharp.Hardware;
using PdkSharp;

const int Words = 256;
const int Blocks = 64;
const int OtpBlocks = 32;

Pin.Output(4);
Pin.Output(16);
Pin.Output(17);
Pin.Output(2);
var board = new BenchBoard();
board.TargetLinesIdle();
board.ClockOutput();
board.DataOutput();
Span<ushort> block = stackalloc ushort[4];
block.Fill(0x1555);
Timing.DelayMilliseconds(1);

var state = Interrupts.Off();
Pin.Write(4, true);
for (var w = 0; w < Words; w++)
{
    Padauk.ReadWord(ref board, Padauk.Flash1, w, 13, 14);
}

Pin.Write(4, false);
Interrupts.Restore(state);
Timing.DelayMilliseconds(1);

Pin.Write(16, true);
for (var b = 0; b < Blocks; b++)
{
    Padauk.WriteBlock(ref board, Padauk.Flash1, b * 4, 13, block, 14, 1, 8);
}

Pin.Write(16, false);
Timing.DelayMilliseconds(1);

Pin.Write(17, true);
Padauk.SendCommand(ref board, Padauk.Flash1, 6);
Pin.Write(17, false);
Timing.DelayMilliseconds(1);

Span<ushort> otpBlock = stackalloc ushort[2];
otpBlock.Clear();
board.Pa4Output();
Pin.Write(2, true);
for (var b = 0; b < OtpBlocks; b++)
{
    Padauk.WriteBlock(ref board, Padauk.Otp1_2, 0, 12, otpBlock, 13, 1, 8);
}

Pin.Write(2, false);
Timing.DelayMilliseconds(1);

// the ESP32 board's target lines as Esp32Board drives them; no supplies
internal struct BenchBoard : IBoard
{
    public readonly int HardwareMinor => 1;
    public readonly void SetLeds(int mask) { }
    public readonly bool ButtonPressed() => false;
    public readonly int Milliseconds => Environment.TickCount;
    public readonly int ControlSteps => 256;
    public readonly int FullScaleMillivolts(Supply supply) => 6600;
    public readonly int LimitMillivolts(Supply supply) => 0;
    public readonly void SetControl(Supply supply, int step) { }
    public readonly int MeasureMillivolts(Supply supply) => 0;
    public readonly int ReferenceMillivolts => 3300;
    public readonly void BoostSwitch(bool on) { }
    public readonly int SettleMicroseconds => 0;
    public readonly int SenseToleranceMillivolts => 10;
    public readonly int LineWriteMicroseconds => 3;   // as Esp32Board's
    public readonly void DelayMicroseconds(int microseconds) => Timing.DelayMicroseconds(microseconds);

    public readonly void TargetLinesIdle()
    {
        Pin.Input(18, Pull.Down);
        Pin.Input(19, Pull.Down);
    }

    public readonly void ClockOutput()
    {
        Pin.Write(18, false);
        Pin.Output(18);
    }

    public readonly void ClockWrite(bool high) => Pin.Write(18, high);

    public readonly void DataOutput()
    {
        Pin.Write(19, false);
        Pin.Output(19);
    }

    public readonly void DataInput() => Pin.Input(19, Pull.Down);
    public readonly void DataWrite(bool high) => Pin.Write(19, high);
    public readonly bool DataRead() => Pin.Read(19);
    public readonly int InterruptsOff() => Interrupts.Off();
    public readonly void InterruptsRestore(int state) => Interrupts.Restore(state);
    public readonly void CounterOpen() { }
    public readonly int CounterMeasure(int microseconds) => 0;
    public readonly bool CounterGate(int periods, int timeoutMicroseconds) => false;
    public readonly void CounterClose() { }
    public readonly bool Pa0Read() => false;
    public readonly void Pa4Output()
    {
        Pin.Write(21, false);
        Pin.Output(21);
    }

    public readonly void Pa4Write(bool high) => Pin.Write(21, high);
    public readonly void Pa0Output()
    {
        Pin.Write(22, false);
        Pin.Output(22);
    }

    public readonly void Pa0Write(bool high) => Pin.Write(22, high);
    public readonly void Pa7Output()
    {
        Pin.Write(23, false);
        Pin.Output(23);
    }

    public readonly void TargetUartOpen(int baud) { }
    public readonly int TargetDetectBaud(int timeoutMicroseconds) => 0;
    public readonly void TargetUartClose() { }
    public readonly int TargetUartRead(Span<byte> buffer) => 0;
    public readonly void TargetUartWrite(ReadOnlySpan<byte> bytes) { }
}
