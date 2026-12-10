// Padauk programmer. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see Protocol.cs and LICENSE.

using System;

namespace PadaukProgrammer;

/// <summary>
/// The link to the PC that runs easypdkprog: bytes both ways, exactly as they are (no text encoding, no line ends).
/// A board implements it with a struct (its UART through a USB bridge, its own USB port), and the engine calls it
/// through a generic constraint, so ChipSharp compiles each call as a direct call.
/// </summary>
public interface IHostLink
{
    /// <summary>Moves the bytes that have arrived into <paramref name="buffer"/>, as many as fit; 0 when none. Never waits.</summary>
    int Read(Span<byte> buffer);

    /// <summary>Sends <paramref name="bytes"/> as they are, waiting for room.</summary>
    void Write(ReadOnlySpan<byte> bytes);
}
