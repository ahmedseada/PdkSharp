// PdkSharp: a Padauk programmer whose firmware is C#, built with ChipSharp.
// Copyright (C) 2026 Ahmed Seada
//
// The protocol's numbers follow free-pdk's Easy PDK programmer (easy-pdk-programmer-software,
// Firmware/source/Src/fpdkproto.h and fpdkusb.c, Copyright (C) 2019-2020 freepdk, https://free-pdk.github.io), so that
// its host tool, easypdkprog, drives this programmer as it drives an Easy PDK.
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later
// version. This program is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the
// implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the GNU General Public License for more
// details. You should have received a copy of the GNU General Public License along with this program. If not, see
// <https://www.gnu.org/licenses/>.

namespace PdkSharp;

/// <summary>
/// The Easy PDK link protocol, as easypdkprog speaks it (protocol 1.3). The PC sends <c>[command][length][payload]</c>
/// (length one byte, 0-255); the programmer answers <c>[type][length low][length high][payload]</c>, the type
/// <see cref="Ack"/> with the command's result, <see cref="Error"/> with none, or <see cref="DebugData"/> with bytes from
/// the target's serial port in run mode. Numbers are little-endian, voltages in millivolts.
/// </summary>
public static class Protocol
{
    // ---- commands (the PC's first byte) ----

    /// <summary>'I': the version text, which easypdkprog checks (PROTO must be 1.3).</summary>
    public const byte GetVersion = (byte)'I';

    /// <summary>'L': one byte, the LEDs on (bit 0 LED 1, bit 1 LED 2, bit 2 LED 3).</summary>
    public const byte SetLeds = (byte)'L';

    /// <summary>'B': answers one byte, 1 while the button is pressed.</summary>
    public const byte GetButton = (byte)'B';

    /// <summary>
    /// 'O': VDD and VPP in millivolts (two u32), and optionally an IC's id (a third u32: the PMS150G's lets VDD go up to
    /// 6.6 V, for a meter check). easypdkprog never sends it (free-pdk's test tool and ours do).
    /// </summary>
    public const byte SetVoltages = (byte)'O';

    /// <summary>'U': answers the reference, VDD and VPP measured, in millivolts (three u32). Test tools only.</summary>
    public const byte GetVoltages = (byte)'U';

    /// <summary>'S': a u16 byte offset into the IC buffer, then the bytes to put there.</summary>
    public const byte SetBuffer = (byte)'S';

    /// <summary>'G': a u16 byte offset and a u16 count; answers those bytes of the IC buffer.</summary>
    public const byte GetBuffer = (byte)'G';

    /// <summary>'P': probe the IC; answers four u32: the response (0 for none), VPP and VDD used, the IC type.</summary>
    public const byte ProbeIc = (byte)'P';

    /// <summary>'Z': blank check; answers a u16 result (the IC id, or an error code).</summary>
    public const byte BlankCheckIc = (byte)'Z';

    /// <summary>'E': erase (flash ICs); answers a u16 result.</summary>
    public const byte EraseIc = (byte)'E';

    /// <summary>'R': read the IC into the buffer; answers a u16 result.</summary>
    public const byte ReadIc = (byte)'R';

    /// <summary>'W': write the buffer to the IC; answers a u16 result.</summary>
    public const byte WriteIc = (byte)'W';

    /// <summary>'V': verify the IC against the buffer; answers a u16 result.</summary>
    public const byte VerifyIc = (byte)'V';

    /// <summary>'C': calibrate the IC's oscillator; answers the trim value and the frequency (two u32).</summary>
    public const byte CalibrateIc = (byte)'C';

    /// <summary>'X': run the IC at a VDD (u32 mV), its serial port forwarded in <see cref="DebugData"/> frames.</summary>
    public const byte ExecuteIc = (byte)'X';

    /// <summary>'Q': stop the IC.</summary>
    public const byte StopIc = (byte)'Q';

    /// <summary>'D': bytes for the running IC's serial port; never answered.</summary>
    public const byte DebugDataCommand = (byte)'D';

    // ---- answer types (the programmer's first byte) ----

    /// <summary>'A': done, the result follows.</summary>
    public const byte Ack = (byte)'A';

    /// <summary>'E': not done (an unknown command, a payload too short, a buffer range outside the buffer).</summary>
    public const byte Error = (byte)'E';

    /// <summary>'D': bytes from the running IC's serial port.</summary>
    public const byte DebugData = (byte)'D';

    // ---- the u16 results of the IC commands that are errors (easypdkprog: any result of 0xFFF0 or more) ----

    public const ushort ErrorUnknown = 0xFFFF;
    public const ushort ErrorVoltages = 0xFFFE;
    public const ushort ErrorOperationVoltages = 0xFFFD;
    public const ushort ErrorWrongIc = 0xFFFC;
    public const ushort ErrorVerify = 0xFFFB;
    public const ushort ErrorNotBlank = 0xFFFA;

    // ---- versions ----

    /// <summary>The protocol this firmware speaks: easypdkprog accepts exactly 1.3.</summary>
    public const int ProtocolMajor = 1;
    public const int ProtocolMinor = 3;

    /// <summary>
    /// The hardware number's major part for every programmer of this repository: 9, far from the Easy PDK boards'
    /// 1.x, so that easypdkprog's "Hardware:9.n" says which programmer answered; the board gives the minor part
    /// (<see cref="IBoard.HardwareMinor"/>: 1 the classic ESP32, 2 the RP2040 Pico, 3 the RP2350-Zero).
    /// </summary>
    public const int HardwareMajor = 9;

    /// <summary>
    /// This firmware's version: 0.n at step n (0.7: steps 1-6 and the second host, the RP2040 Pico and the RP2350-Zero; 0.8:
    /// the PMS150G's write VDD, up to 6.6 V for that chip alone).
    /// </summary>
    public const int SoftwareMajor = 0;
    public const int SoftwareMinor = 8;

    /// <summary>The IC buffer's size in bytes: 0x1000 words of 16 bits, as the Easy PDK's.</summary>
    public const int BufferBytes = 0x2000;
}
