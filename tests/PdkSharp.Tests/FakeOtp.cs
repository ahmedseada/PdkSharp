// PdkSharp. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.
//
// The model follows the PMS150C part of the "Clean room analysis of the PMS150C/PFS154 programming sequence" (cpldcpu,
// free-pdk) and free-pdk's Easy PDK firmware's OTP path.

namespace PdkSharp.Tests;

/// <summary>
/// A one-time programmable Padauk IC (a PMS150C by default: OTP1_2, 13-bit words, 0x400 of them, 12 address bits) in
/// the socket. Truly write-once: a write can only clear bits (a 1 becomes a 0, never back).
/// <list type="bullet">
/// <item>Programming mode: VDD coming up while VPP is at least 2 V above it.</item>
/// <item>The key on PA4: 32 bits, 0xA5A5A5A then the command (6 read, 7 write); no answer. After a valid key the IC drives
/// PA6 (its data out); after anything else it ignores the lines.</item>
/// <item>Read: 12 address bits in on PA4, 13 data bits out on PA6 (the first on the first rising edge after the
/// address), again.</item>
/// <item>Write: frames of 2 x 13 data bits and 12 address bits on PA4 (the first frame's address bits clock its 12-bit id
/// out on PA6), one clock, then a clock held high 300 us or more while PA4 toggles 6 times or more: that executes the
/// write, at VPP 9.5 V and VDD 5 V or more (<see cref="WriteVppAtLeast"/>, <see cref="WriteVddAtLeast"/>: a PMS150G's
/// write is at VPP 6.5 V and VDD 6.5 V); one more clock; the next frame. A frame left before the held clock, a short
/// clock in its place, or low voltages write nothing.</item>
/// </list>
/// <paramref name="kind"/> is easypdkprog's type: 0x12 OTP1_2 (the PMS150C, the PMS154C), 0x22 OTP2_2 (the PMS171B, the
/// PMS152) or 0x21 OTP2_1 (the PMS133): OTP2_x's key is 0x5A5A5A5 then the command (fpdk.c), and an OTP2_1 frame has 1
/// word, not 2. Its factory area is the 8 words from 10 before the end (0x3F6 of 1K words, 0x5F6 of 1.5K, 0xFF6 of 4K).
/// </summary>
internal sealed class FakeOtp(int id = 0xA16, int words = 0x400, int dataBits = 13, int addressBits = 12, int kind = 0x12) : IFakeIc
{
    private enum Phase { Off, Running, Key, ReadAddress, ReadData, WriteFrame, Ignoring }

    private Phase _phase = Phase.Off;
    private int _count;
    private UInt128 _shift;
    private bool _firstFrame;
    private int _word;
    private long _risingAt;
    private int _toggles;      // PA4's changes while the clock is held high

    public int Id { get; } = id;

    /// <summary>easypdkprog's type: 0x12, 0x22 or 0x21.</summary>
    public int Kind { get; } = kind;

    /// <summary>The words of a write frame: 1 on OTP2_1, else 2.</summary>
    public int FrameWords { get; } = kind == 0x21 ? 1 : 2;

    /// <summary>The factory area's first word (8 words): 10 before the end.</summary>
    public int FactoryStart { get; } = words - 10;

    public int Blank { get; } = (1 << dataBits) - 1;

    /// <summary>Blank but its factory area (0x3F6-0x3FD of 1K words), as a new chip.</summary>
    public ushort[] Memory { get; } = CreateMemory(words, dataBits, words - 10);

    public double Vdd { get; private set; }

    public double Vpp { get; private set; }

    public List<(double Vdd, double Vpp)> Entries { get; } = [];

    public List<int> Commands { get; } = [];

    /// <summary>The executed writes: address, the two words (the second blank on OTP2_1), VDD and VPP then, the held clock's microseconds.</summary>
    public List<(int Address, int First, int Second, double Vdd, double Vpp, double Microseconds)> Writes { get; } = [];

    /// <summary>Frames that reached a held clock but did not execute (short, few toggles, low voltages).</summary>
    public List<string> Problems { get; } = [];

    /// <summary>The least VPP a write executes at: 9.5 V (the PMS150C's 10.5 V write, less a margin); 6.0 V for a PMS150G.</summary>
    public double WriteVppAtLeast { get; init; } = 9.5;

    /// <summary>The least VDD a write executes at: 5.0 V (the PMS150C's 5.8 V write, less a margin); 6.0 V for a PMS150G.</summary>
    public double WriteVddAtLeast { get; init; } = 5.0;

    /// <summary>PA4's changes while a write frame's clock is held high: the write pulses, whether or not they executed.</summary>
    public int WritePulses { get; private set; }

    /// <summary>The highest VDD seen while a write frame's clock was held high (0 when none was).</summary>
    public double HighestWriteVdd { get; private set; }

    public bool Drives { get; private set; }

    public bool Data { get; private set; }

    public bool Running => _phase == Phase.Running;

    public FakeCalibrationLoop? Loop => null;

    public FakeSerial? Serial => null;

    private int FrameBits => FrameWords * dataBits + addressBits;

    public void Supplies(double vdd, double vpp)
    {
        var rising = Vdd < 1.5 && vdd >= 1.5;
        Vdd = vdd;
        Vpp = vpp;
        if (vdd < 1.0)
        {
            _phase = Phase.Off;
            Drives = false;
        }
        else if (rising && _phase == Phase.Off)
        {
            if (vpp >= vdd + 2.0)
            {
                Entries.Add((vdd, vpp));
                _phase = Phase.Key;
                _count = 0;
                _shift = UInt128.Zero;
            }
            else
            {
                _phase = Phase.Running;
            }
        }
    }

    public void Pa4Changed(bool level, long nanoseconds)
    {
        if (_phase == Phase.WriteFrame && _count == FrameBits + 2)
        {
            _toggles++;   // during the held clock
            WritePulses++;
            HighestWriteVdd = Math.Max(HighestWriteVdd, Vdd);
        }
    }

    public void Rising(TargetLines lines, long nanoseconds)
    {
        _risingAt = nanoseconds;
        var bit = lines.Pa4IsOutput && lines.Pa4Level;   // an OTP IC takes its bits on PA4
        switch (_phase)
        {
            case Phase.Key:
                _shift = (_shift << 1) | (bit ? UInt128.One : UInt128.Zero);
                if (++_count == 32)
                {
                    if ((_shift >> 4) == (UInt128)(Kind == 0x12 ? 0x0A5A5A5Au : 0x05A5A5A5u))
                    {
                        Drive(false);   // a valid key: the IC owns PA6 from now on (the PDF: pulled low after it)
                        var command = (int)(_shift & 0xF);
                        Commands.Add(command);
                        _count = 0;
                        _shift = UInt128.Zero;
                        _phase = command switch { 6 => Phase.ReadAddress, 7 => Phase.WriteFrame, _ => Phase.Ignoring };
                        _firstFrame = true;
                    }
                    else
                    {
                        _phase = Phase.Ignoring;
                    }
                }

                break;

            case Phase.ReadAddress:
                _shift = (_shift << 1) | (bit ? UInt128.One : UInt128.Zero);
                if (++_count == addressBits)
                {
                    var address = (int)_shift;
                    _word = address < Memory.Length ? Memory[address] : Blank;
                    _phase = Phase.ReadData;
                    _count = 0;
                }

                break;

            case Phase.ReadData:
                _count++;
                Drive(((_word >> (dataBits - _count)) & 1) != 0);
                if (_count == dataBits)
                {
                    _phase = Phase.ReadAddress;
                    _count = 0;
                    _shift = UInt128.Zero;
                }

                break;

            case Phase.WriteFrame:
                _count++;
                if (_count <= FrameBits)
                {
                    _shift = (_shift << 1) | (bit ? UInt128.One : UInt128.Zero);
                    var addressClock = _count - FrameWords * dataBits;   // 1-12 during the address
                    Drive(_firstFrame && addressClock >= 1 && ((Id >> (addressBits - addressClock)) & 1) != 0);
                }
                else if (_count == FrameBits + 1)
                {
                    Drive(false);   // the leading clock
                }
                else if (_count == FrameBits + 2)
                {
                    _toggles = 0;   // the held clock: judged when it falls
                }
                else
                {
                    // the trailing clock: the next frame starts
                    _count = 0;
                    _shift = UInt128.Zero;
                    _firstFrame = false;
                }

                break;
        }
    }

    public void Falling(long nanoseconds)
    {
        if (_phase != Phase.WriteFrame || _count != FrameBits + 2)
        {
            return;
        }

        var held = (nanoseconds - _risingAt) / 1000.0;
        var address = (int)(_shift & (UInt128)((1u << addressBits) - 1));
        var first = (int)((_shift >> (addressBits + (FrameWords - 1) * dataBits)) & (UInt128)(uint)Blank);
        var second = FrameWords == 2 ? (int)((_shift >> addressBits) & (UInt128)(uint)Blank) : Blank;
        if (held < 300 || _toggles < 6)
        {
            return;   // a frame left without its write (the id check's, the probe's)
        }

        if (Vpp < WriteVppAtLeast || Vdd < WriteVddAtLeast)
        {
            Problems.Add($"a write at VDD {Vdd:0.00} V, VPP {Vpp:0.00} V");
            return;
        }

        if (address % FrameWords != 0)
        {
            Problems.Add($"a write at 0x{address:X} (not {FrameWords}-aligned)");
            return;
        }

        // one time only: bits can only be cleared
        Memory[address] &= (ushort)first;
        if (FrameWords == 2 && address + 1 < Memory.Length)
        {
            Memory[address + 1] &= (ushort)second;
        }

        Writes.Add((address, first, second, Vdd, Vpp, held));
    }

    private void Drive(bool level)
    {
        Drives = true;
        Data = level;
    }

    private static ushort[] CreateMemory(int words, int dataBits, int factoryStart)
    {
        var memory = new ushort[words];
        Array.Fill(memory, (ushort)((1 << dataBits) - 1));
        for (var a = factoryStart; a <= factoryStart + 7 && a < words; a++)
        {
            memory[a] = (ushort)(0x0100 + a - factoryStart);
        }

        return memory;
    }
}

/// <summary>
/// An OTP3_1 Padauk IC (a PMC251 by default: 16-bit words, its 12-bit id 0x058) in the socket, as far as 'P' reaches it
/// (fpdk.c's FPDK_ProbeIC, its fifth kind): in programming mode, a key of 32 bits of 0x5A5A5A5A and 27 zeros on PA4
/// (clocked by PA3), then on each rising edge of PA0 (its second clock) a bit on PA6: a word's 16 bits, a 1, the id. Every
/// other key it ignores. PA7 must be held low (an output) while it answers.
/// </summary>
internal sealed class FakeOtp3(int id = 0x058, int dataBits = 16) : IFakeIc
{
    private enum Phase { Off, Running, Key, Answer, Ignoring }

    private Phase _phase = Phase.Off;
    private int _count;
    private ulong _shift;
    private double _vdd;

    public int Id { get; } = id;

    /// <summary>Each time it entered programming mode.</summary>
    public int Entries { get; private set; }

    /// <summary>Its answers' bits sent, in all.</summary>
    public int BitsSent { get; private set; }

    /// <summary>What went against the interface (PA7 not held low while it answered).</summary>
    public List<string> Problems { get; } = [];

    public bool Drives { get; private set; }

    public bool Data { get; private set; }

    public bool Running => _phase == Phase.Running;

    public FakeCalibrationLoop? Loop => null;

    public FakeSerial? Serial => null;

    public void Supplies(double vdd, double vpp)
    {
        var rising = _vdd < 1.5 && vdd >= 1.5;
        _vdd = vdd;
        if (vdd < 1.0)
        {
            _phase = Phase.Off;
            Drives = false;
        }
        else if (rising && _phase == Phase.Off)
        {
            _phase = vpp >= vdd + 2.0 ? Phase.Key : Phase.Running;
            Entries += _phase == Phase.Key ? 1 : 0;
            _count = 0;
            _shift = 0;
        }
    }

    public void Rising(TargetLines lines, long nanoseconds)
    {
        if (_phase != Phase.Key)
        {
            return;
        }

        _shift = (_shift << 1) | (lines.Pa4IsOutput && lines.Pa4Level ? 1UL : 0UL);
        if (++_count == 32 + 27)
        {
            _phase = _shift == (0x5A5A5A5AUL << 27) ? Phase.Answer : Phase.Ignoring;
            _count = 0;
        }
    }

    public void Falling(long nanoseconds)
    {
    }

    public void Pa4Changed(bool level, long nanoseconds)
    {
    }

    public void Pa0Changed(TargetLines lines, bool level, long nanoseconds)
    {
        if (_phase != Phase.Answer || !level)
        {
            return;
        }

        if (!lines.Pa7IsOutput)
        {
            Problems.Add("PA7 not held low while the IC answers");
        }

        // a word's bits (0 here), a 1, then the id, MSB first
        _count++;
        BitsSent++;
        Drives = true;
        Data = _count == dataBits + 1 || (_count > dataBits + 1 && ((Id >> (dataBits + 13 - _count)) & 1) != 0);
    }
}
