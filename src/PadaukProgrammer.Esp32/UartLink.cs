// Padauk programmer. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.

using System;
using ChipSharp.Hardware;

namespace PadaukProgrammer.Esp32;

/// <summary>
/// The link to the PC on UART0 (GPIO 1 TX, GPIO 3 RX) through the board's USB bridge, at 115200 baud: ChipSharp's Uart
/// moves the bytes as they are. UART0 is also ChipSharp's console: this firmware writes no text there, so only the
/// runtime's message after a failure (the program has stopped then) could ever reach the PC.
/// </summary>
internal struct UartLink : IHostLink
{
    private const int Port = 0;

    public static void Open() => Uart.Open(Port, Pins.HostTx, Pins.HostRx, Pins.HostBaud);

    public readonly int Read(Span<byte> buffer) => Uart.Read(Port, buffer);

    public readonly void Write(ReadOnlySpan<byte> bytes) => Uart.Write(Port, bytes);
}
