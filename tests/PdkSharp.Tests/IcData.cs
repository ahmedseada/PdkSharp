// PdkSharp. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.
//
// The ICs' numbers as free-pdk's easypdkprog 1.3 has them (fpdkicdata.c, Copyright (C) 2019-2020 freepdk, GPL-3.0), and
// the payloads as its fpdkcom.c builds them.

namespace PdkSharp.Tests;

/// <summary>
/// An IC of easypdkprog's table (fpdkicdata.c): its id, type, widths and size, the words a check leaves out, and the
/// voltages (the "cmd" pair to enter and send the key, the operation's pair) of each command; and the 'Z', 'E', 'R',
/// 'W', 'V' payloads easypdkprog sends for it (fpdkcom.c), byte for byte. <see cref="EasyPdkProg"/> is the PFS154's.
/// </summary>
internal sealed record IcData(string Name, ushort Id, byte Type, int AddressBits, int CodeBits, int CodeWords,
    int ExcludeStart, int ExcludeEnd, (double VddCommand, double VppCommand, double Vdd, double Vpp) ReadVoltages,
    (double VddCommand, double VppCommand, double Vdd, double Vpp) WriteVoltages, int BlockSize, int ClockGroups,
    int ClocksPerGroup, (double VddCommand, double VppCommand, double Vdd, double Vpp) EraseVoltages, int EraseClocks)
{
    /// <summary>The PFS172: FLASH_2, its read and write operations at VPP 0 V.</summary>
    public static IcData Pfs172 { get; } = new("PFS172", 0xCA6, 0xF2, 13, 14, 0x800, 0x7E0, 0x7F0, (2.5, 5.5, 2.5, 0.0),
        (2.5, 5.5, 5.3, 0.0), 4, 1, 4, (2.5, 5.5, 5.3, 0.0), 14);

    /// <summary>The PFS173: FLASH_1 with 15-bit words, 3K of them.</summary>
    public static IcData Pfs173 { get; } = new("PFS173", 0xEA2, 0xF1, 13, 15, 0xC00, 0xBE0, 0xBF0, (2.5, 5.5, 2.5, 5.5),
        (2.5, 6.5, 5.8, 9.0), 4, 1, 8, (2.5, 5.5, 3.0, 9.0), 4);

    /// <summary>The PMS171B: OTP2_2, 14-bit words, 1.5K of them, blocks of 2.</summary>
    public static IcData Pms171b { get; } = new("PMS171B", 0xD36, 0x22, 12, 14, 0x600, 0x5F6, 0x600, (3.0, 5.0, 3.0, 5.0),
        (4.3, 8.0, 5.8, 10.5), 2, 1, 8, (4.3, 8.0, 5.8, 10.5), 2);

    /// <summary>The PMS133: OTP2_1, 15-bit words, 4K of them; easypdkprog 1.3 reads it only (its write data is commented out).</summary>
    public static IcData Pms133 { get; } = new("PMS133", 0xC19, 0x21, 12, 15, 0x1000, 0xFF6, 0x1000, (3.0, 5.0, 3.0, 5.0),
        (4.3, 8.0, 5.8, 10.5), 2, 1, 8, (4.3, 8.0, 5.8, 10.5), 2);

    /// <summary>The PMC251: OTP3_1, 16-bit words; read only in easypdkprog 1.3, and in none here (found by 'P' only).</summary>
    public static IcData Pmc251 { get; } = new("PMC251", 0x058, 0x31, 13, 16, 0x400, 0x3F9, 0x400, (2.5, 5.0, 2.5, 5.5),
        (4.3, 8.0, 5.8, 10.5), 1, 1, 8, (4.3, 8.0, 5.8, 10.5), 2);

    /// <summary>
    /// The PMS150G: OTP1_2 as the PMS150C, 13-bit words, 1K of them, but its own id and its write at VDD 6.5 V, VPP 6.5 V
    /// (ChipSharp's targets/chip/pms150g.json "programming", from free-pdk's development fpdkicdata.c; easypdkprog 1.3
    /// has no PMS150G); it has no erase (the erase voltages are the write's, never used).
    /// </summary>
    public static IcData Pms150g { get; } = new("PMS150G", 0x639, 0x12, 12, 13, 0x400, 0x3F5, 0x400, (2.5, 5.5, 2.0, 2.0),
        (3.5, 6.5, 6.5, 6.5), 2, 1, 8, (3.5, 6.5, 6.5, 6.5), 0);

    /// <summary>A blank word: every one of the word's bits.</summary>
    public int Blank => (1 << CodeBits) - 1;

    public byte[] BlankCheck(int? count = null) =>
        [.. Head(Id), .. Voltages(ReadVoltages), (byte)AddressBits, (byte)CodeBits, .. U16(count ?? CodeWords), 0,
            .. U16(ExcludeStart), .. U16(ExcludeEnd)];

    public byte[] Erase(ushort? id = null) => [.. Head(id ?? Id), .. Voltages(EraseVoltages), (byte)EraseClocks];

    public byte[] Read(int? count = null, int address = 0, int offset = 0, ushort? id = null) =>
        [.. Head(id ?? Id), .. Voltages(ReadVoltages), .. U16(address), (byte)AddressBits, .. U16(offset), (byte)CodeBits,
            .. U16(count ?? CodeWords)];

    public byte[] Write(int count, int address = 0, int offset = 0, ushort? id = null) =>
        [.. Head(id ?? Id), .. Voltages(WriteVoltages), .. U16(address), (byte)AddressBits, .. U16(offset), (byte)CodeBits,
            .. U16(count), (byte)BlockSize, (byte)ClockGroups, (byte)ClocksPerGroup];

    public byte[] Verify(int count, ushort? id = null) =>
        [.. Head(id ?? Id), .. Voltages(ReadVoltages), 0, 0, (byte)AddressBits, 0, 0, (byte)CodeBits, .. U16(count), 0,
            .. U16(ExcludeStart), .. U16(ExcludeEnd)];

    /// <summary>An image of <paramref name="words"/> random words of the IC's width (two bytes each, low first).</summary>
    public byte[] Image(int words, int seed)
    {
        var random = new Random(seed);
        var image = new byte[2 * words];
        for (var w = 0; w < words; w++)
        {
            var value = (ushort)random.Next(0, Blank + 1);
            image[2 * w] = (byte)value;
            image[2 * w + 1] = (byte)(value >> 8);
        }

        return image;
    }

    private byte[] Head(ushort id) => [(byte)id, (byte)(id >> 8), Type];

    private static byte[] U16(int value) => [(byte)value, (byte)(value >> 8)];

    // easypdkprog multiplies its float volts by 1000 (5.8f gives 5800)
    private static byte[] Voltages((double VddCommand, double VppCommand, double Vdd, double Vpp) pair) =>
    [
        .. BitConverter.GetBytes(Mv(pair.VddCommand)), .. BitConverter.GetBytes(Mv(pair.VppCommand)),
        .. BitConverter.GetBytes(Mv(pair.Vdd)), .. BitConverter.GetBytes(Mv(pair.Vpp)),
    ];

    private static uint Mv(double volts) => (uint)Math.Round(volts * 1000);
}
