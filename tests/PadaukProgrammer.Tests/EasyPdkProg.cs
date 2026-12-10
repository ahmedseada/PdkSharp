// Padauk programmer. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.
//
// The payloads as free-pdk's easypdkprog (fpdkcom.c, Copyright (C) 2019-2020 freepdk, GPL-3.0) builds them, and the
// PFS154's entry of its IC table (fpdkicdata.c).

namespace PadaukProgrammer.Tests;

/// <summary>The IC commands' payloads byte for byte as easypdkprog sends them, and its PFS154 numbers.</summary>
internal static class EasyPdkProg
{
    // the PFS154 (fpdkicdata.c)
    public const ushort Pfs154Id = 0xAA1;
    public const byte Pfs154Type = 0xF1;
    public const int AddressBits = 13;
    public const int CodeBits = 14;
    public const int CodeWords = 0x800;
    public const int ExcludeStart = 0x7E0;
    public const int ExcludeEnd = 0x7F0;
    public const double ReadVdd = 2.5, ReadVpp = 5.5;
    public const double WriteVddCommand = 2.5, WriteVppCommand = 5.5, WriteVdd = 5.8, WriteVpp = 8.5;
    public const double EraseVddCommand = 2.5, EraseVppCommand = 5.5, EraseVdd = 3.0, EraseVpp = 9.0;
    public const byte EraseClocks = 2;
    public const byte BlockSize = 4, ClockGroups = 1, ClocksPerGroup = 8;

    public static byte[] BlankCheck(ushort icId = Pfs154Id, byte type = Pfs154Type, double vddCommand = ReadVdd,
        double vppCommand = ReadVpp, double vddRead = ReadVdd, double vppRead = ReadVpp, int count = CodeWords)
    {
        uint vc = Mv(vddCommand), pc = Mv(vppCommand), vr = Mv(vddRead), pr = Mv(vppRead);
        // easypdkprog puts vdd_cmd's second byte where vdd_read's goes: the same here while they are equal
        return [(byte)icId, (byte)(icId >> 8), type,
            (byte)vc, (byte)(vc >> 8), (byte)(vc >> 16), (byte)(vc >> 24), (byte)pc, (byte)(pc >> 8), (byte)(pc >> 16), (byte)(pc >> 24),
            (byte)vr, (byte)(vc >> 8), (byte)(vr >> 16), (byte)(vr >> 24), (byte)pr, (byte)(pr >> 8), (byte)(pr >> 16), (byte)(pr >> 24),
            AddressBits, CodeBits, (byte)count, (byte)(count >> 8),
            0, unchecked((byte)ExcludeStart), ExcludeStart >> 8, unchecked((byte)ExcludeEnd), ExcludeEnd >> 8];
    }

    public static byte[] Erase(ushort icId = Pfs154Id, byte type = Pfs154Type, double vppErase = EraseVpp)
    {
        uint vc = Mv(EraseVddCommand), pc = Mv(EraseVppCommand), ve = Mv(EraseVdd), pe = Mv(vppErase);
        return [(byte)icId, (byte)(icId >> 8), type,
            (byte)vc, (byte)(vc >> 8), (byte)(vc >> 16), (byte)(vc >> 24), (byte)pc, (byte)(pc >> 8), (byte)(pc >> 16), (byte)(pc >> 24),
            (byte)ve, (byte)(ve >> 8), (byte)(ve >> 16), (byte)(ve >> 24), (byte)pe, (byte)(pe >> 8), (byte)(pe >> 16), (byte)(pe >> 24),
            EraseClocks];
    }

    public static byte[] Read(ushort icId = Pfs154Id, byte type = Pfs154Type, int address = 0, int offset = 0,
        int count = CodeWords)
    {
        uint vc = Mv(ReadVdd), pc = Mv(ReadVpp), vr = Mv(ReadVdd), pr = Mv(ReadVpp);
        return [(byte)icId, (byte)(icId >> 8), type,
            (byte)vc, (byte)(vc >> 8), (byte)(vc >> 16), (byte)(vc >> 24), (byte)pc, (byte)(pc >> 8), (byte)(pc >> 16), (byte)(pc >> 24),
            (byte)vr, (byte)(vc >> 8), (byte)(vr >> 16), (byte)(vr >> 24), (byte)pr, (byte)(pr >> 8), (byte)(pr >> 16), (byte)(pr >> 24),
            (byte)address, (byte)(address >> 8), AddressBits, (byte)offset, (byte)(offset >> 8), CodeBits,
            (byte)count, (byte)(count >> 8)];
    }

    public static byte[] Write(int count, ushort icId = Pfs154Id, byte type = Pfs154Type, int address = 0, int offset = 0,
        double vppWrite = WriteVpp)
    {
        uint vc = Mv(WriteVddCommand), pc = Mv(WriteVppCommand), vw = Mv(WriteVdd), pw = Mv(vppWrite);
        return [(byte)icId, (byte)(icId >> 8), type,
            (byte)vc, (byte)(vc >> 8), (byte)(vc >> 16), (byte)(vc >> 24), (byte)pc, (byte)(pc >> 8), (byte)(pc >> 16), (byte)(pc >> 24),
            (byte)vw, (byte)(vw >> 8), (byte)(vw >> 16), (byte)(vw >> 24), (byte)pw, (byte)(pw >> 8), (byte)(pw >> 16), (byte)(pw >> 24),
            (byte)address, (byte)(address >> 8), AddressBits, (byte)offset, (byte)(offset >> 8), CodeBits,
            (byte)count, (byte)(count >> 8), BlockSize, ClockGroups, ClocksPerGroup];
    }

    public static byte[] Verify(int count, ushort icId = Pfs154Id, byte type = Pfs154Type)
    {
        uint vc = Mv(ReadVdd), pc = Mv(ReadVpp), vr = Mv(ReadVdd), pr = Mv(ReadVpp);
        return [(byte)icId, (byte)(icId >> 8), type,
            (byte)vc, (byte)(vc >> 8), (byte)(vc >> 16), (byte)(vc >> 24), (byte)pc, (byte)(pc >> 8), (byte)(pc >> 16), (byte)(pc >> 24),
            (byte)vr, (byte)(vc >> 8), (byte)(vr >> 16), (byte)(vr >> 24), (byte)pr, (byte)(pr >> 8), (byte)(pr >> 16), (byte)(pr >> 24),
            0, 0, AddressBits, 0, 0, CodeBits, (byte)count, (byte)(count >> 8),
            0, unchecked((byte)ExcludeStart), ExcludeStart >> 8, unchecked((byte)ExcludeEnd), ExcludeEnd >> 8];
    }

    /// <summary>'S' frames as easypdkprog's SetBuffer cuts an image: 252 bytes each, at a byte offset.</summary>
    public static IEnumerable<byte[]> SetBuffer(byte[] image, int byteOffset = 0)
    {
        for (var at = 0; at < image.Length; at += 252)
        {
            var length = Math.Min(252, image.Length - at);
            var offset = byteOffset + at;
            yield return [(byte)offset, (byte)(offset >> 8), .. image.AsSpan(at, length)];
        }
    }

    // easypdkprog multiplies its float volts by 1000 (5.8f gives 5800)
    private static uint Mv(double volts) => (uint)Math.Round(volts * 1000);
}
