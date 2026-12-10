// Padauk programmer. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.
//
// The model follows the PMS150C part of the "Clean room analysis of the PMS150C/PFS154 programming sequence" (cpldcpu,
// free-pdk) and free-pdk's Easy PDK firmware's OTP path.

namespace PadaukProgrammer.Tests;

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
/// write, at VPP 9.5 V and VDD 5 V or more; one more clock; the next frame. A frame left before the held clock, a
/// short clock in its place, or low voltages write nothing.</item>
/// </list>
/// </summary>
internal sealed class FakeOtp(int id = 0xA16, int words = 0x400, int dataBits = 13, int addressBits = 12) : IFakeIc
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

    public int Blank { get; } = (1 << dataBits) - 1;

    /// <summary>Blank but its factory area (0x3F6-0x3FD), as a new chip.</summary>
    public ushort[] Memory { get; } = CreateMemory(words, dataBits);

    public double Vdd { get; private set; }

    public double Vpp { get; private set; }

    public List<(double Vdd, double Vpp)> Entries { get; } = [];

    public List<int> Commands { get; } = [];

    /// <summary>The executed writes: address, the two words, VDD and VPP then, the held clock's microseconds.</summary>
    public List<(int Address, int First, int Second, double Vdd, double Vpp, double Microseconds)> Writes { get; } = [];

    /// <summary>Frames that reached a held clock but did not execute (short, few toggles, low voltages).</summary>
    public List<string> Problems { get; } = [];

    public bool Drives { get; private set; }

    public bool Data { get; private set; }

    public bool Running => _phase == Phase.Running;

    public FakeCalibrationLoop? Loop => null;

    public FakeSerial? Serial => null;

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
        if (_phase == Phase.WriteFrame && _count == 2 * dataBits + addressBits + 2)
        {
            _toggles++;   // during the held clock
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
                    if ((_shift >> 4) == (UInt128)0x0A5A5A5A)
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
                if (_count <= 2 * dataBits + addressBits)
                {
                    _shift = (_shift << 1) | (bit ? UInt128.One : UInt128.Zero);
                    var addressClock = _count - 2 * dataBits;   // 1-12 during the address
                    Drive(_firstFrame && addressClock >= 1 && ((Id >> (addressBits - addressClock)) & 1) != 0);
                }
                else if (_count == 2 * dataBits + addressBits + 1)
                {
                    Drive(false);   // the leading clock
                }
                else if (_count == 2 * dataBits + addressBits + 2)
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
        if (_phase != Phase.WriteFrame || _count != 2 * dataBits + addressBits + 2)
        {
            return;
        }

        var held = (nanoseconds - _risingAt) / 1000.0;
        var address = (int)(_shift & (UInt128)((1u << addressBits) - 1));
        var first = (int)((_shift >> (addressBits + dataBits)) & (UInt128)(uint)Blank);
        var second = (int)((_shift >> addressBits) & (UInt128)(uint)Blank);
        if (held < 300 || _toggles < 6)
        {
            return;   // a frame left without its write (the id check's, the probe's)
        }

        if (Vpp < 9.5 || Vdd < 5.0)
        {
            Problems.Add($"a write at VDD {Vdd:0.00} V, VPP {Vpp:0.00} V");
            return;
        }

        if (address % 2 != 0)
        {
            Problems.Add($"a write at 0x{address:X} (not 2-aligned)");
            return;
        }

        // one time only: bits can only be cleared
        Memory[address] &= (ushort)first;
        if (address + 1 < Memory.Length)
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

    private static ushort[] CreateMemory(int words, int dataBits)
    {
        var memory = new ushort[words];
        Array.Fill(memory, (ushort)((1 << dataBits) - 1));
        for (var a = 0x3F6; a <= 0x3FD && a < words; a++)
        {
            memory[a] = (ushort)(0x0100 + a - 0x3F6);
        }

        return memory;
    }
}
