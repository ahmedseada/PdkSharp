// Padauk programmer. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.

using System;
using ChipSharp.Hardware;
using PadaukProgrammer;

namespace PadaukProgrammer.Rp2;

#if USB_LINK
/// <summary>
/// The link to the PC on the chip's own USB port (the -usb targets: ChipSharp's USB CDC console), taken for bytes with
/// ChipSharp's ConsolePort: no text of the runtime's lands there from Open on.
/// </summary>
internal struct HostLink : IHostLink
{
    public static void Open() => ConsolePort.Open();

    public readonly int Read(Span<byte> buffer) => ConsolePort.Read(buffer);

    public readonly void Write(ReadOnlySpan<byte> bytes) => ConsolePort.Write(bytes);
}
#else
/// <summary>
/// The link to the PC on UART0 (GPIO 0 TX, GPIO 1 RX) through a USB-UART adapter, at 115200 baud (built with
/// -p:Link=uart, for the targets pico and rp2350-zero, whose console is that UART: this firmware writes no text there).
/// </summary>
internal struct HostLink : IHostLink
{
    private const int Port = 0;

    public static void Open() => Uart.Open(Port, Pins.HostTx, Pins.HostRx, 115200);

    public readonly int Read(Span<byte> buffer) => Uart.Read(Port, buffer);

    public readonly void Write(ReadOnlySpan<byte> bytes) => Uart.Write(Port, bytes);
}
#endif
