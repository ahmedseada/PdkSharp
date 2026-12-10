// Padauk programmer. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.
//
// The model follows the programming interface as the "Clean room analysis of the PMS150C/PFS154 programming sequence"
// (cpldcpu, free-pdk) describes it and free-pdk's Easy PDK firmware drives it.

namespace PadaukProgrammer.Tests;

/// <summary>
/// A flash Padauk IC (a PFS154 by default) in the socket, as its programming interface behaves:
/// <list type="bullet">
/// <item>Programming mode: VDD coming up (past 1.5 V) while VPP is at least 2 V above it; otherwise the IC runs its
/// program and ignores the lines. VDD below 1 V: off.</item>
/// <item>The key: 32 bits, the programmer's data taken on each rising edge; 0xA5A5A5A then the command (6 read, 7
/// write, 3 erase). Then 16 clocks the IC answers on: 3 it does not drive, a 1, its 12-bit id MSB first; one more
/// clock (bus turn-round); then the command's phase.</item>
/// <item>Read: 13 address bits in; 14 data bits out, the first on the first rising edge after the address; one
/// turn-round clock; again.</item>
/// <item>Write: 4 x 14 data bits and 13 address bits in; 8 clocks high at least 10 us each at write voltages (VDD 5 V
/// and VPP 7.5 V or more), then one more: the 4 words at the (4-aligned) address are programmed (bits only cleared).</item>
/// <item>Erase: clocks high 4 ms or more at VPP 8 V or more; after 2 of them the memory is blank but its factory area.</item>
/// </list>
/// It drives the data line from the rising edge of the first bit it sends to the falling edge of its last one; the board
/// records a contention when the programmer drives the line then.
/// </summary>
internal sealed class FakePadauk(int id = 0xAA1, int words = 0x800, int dataBits = 14, int addressBits = 13)
{
    private enum Phase { Off, Running, Key, Answer, ReadAddress, ReadData, ReadTurn, WriteBits, WritePulses, WriteLast, Erase, Ignoring }

    private Phase _phase = Phase.Off;
    private int _count;        // bits or clocks of the phase so far
    private UInt128 _shift;    // bits taken in (a write block's 69 do not fit 64)
    private int _command;
    private int _word;         // the word being read out
    private long _risingAt;    // when the clock last rose
    private int _longPulses;   // erase: long clocks seen
    private bool _pulsesGood;  // write: every write clock long enough at write voltages
    private bool _lastBitHigh; // write: the clock of the block's last bit is still high (its falling is not a write clock)

    public int Id { get; } = id;

    public int Blank { get; } = (1 << dataBits) - 1;

    /// <summary>The flash, each word 14 bits; blank but its factory area (0x7E0-0x7EF: IHRC and bandgap values).</summary>
    public ushort[] Memory { get; } = CreateMemory(words, dataBits);

    public double Vdd { get; private set; }

    public double Vpp { get; private set; }

    /// <summary>Each time it entered programming mode: VDD and VPP at that moment.</summary>
    public List<(double Vdd, double Vpp)> Entries { get; } = [];

    public List<int> Commands { get; } = [];

    /// <summary>The write clocks' high times, in microseconds.</summary>
    public List<double> WritePulses { get; } = [];

    /// <summary>The erase clocks' high times, in microseconds.</summary>
    public List<double> ErasePulses { get; } = [];

    public int BlocksWritten { get; private set; }

    public int Erasures { get; private set; }

    /// <summary>What went against the interface (a misaligned block, a short write clock, low write voltages, ...).</summary>
    public List<string> Problems { get; } = [];

    public bool Drives { get; private set; }

    public bool Data { get; private set; }

    public static int FactoryStart => 0x7E0;

    public static int FactoryEnd => 0x7EF;

    /// <summary>The supplies changed (the board's analog stage tells).</summary>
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
                _phase = Phase.Running;   // a normal start: the IC runs its program, the lines are not its interface
            }
        }
    }

    public void Rising(bool? programmer, long nanoseconds)
    {
        _risingAt = nanoseconds;
        var bit = programmer ?? false;
        switch (_phase)
        {
            case Phase.Key:
                _shift = (_shift << 1) | (bit ? UInt128.One : UInt128.Zero);
                if (++_count == 32)
                {
                    if ((_shift >> 4) == (UInt128)0x0A5A5A5A)
                    {
                        _command = (int)(_shift & 0xF);
                        Commands.Add(_command);
                        _phase = Phase.Answer;
                        _count = 0;
                    }
                    else
                    {
                        _phase = Phase.Ignoring;
                    }
                }

                break;

            case Phase.Answer:
                _count++;
                if (_count == 4)
                {
                    Drive(true);
                }
                else if (_count >= 5 && _count <= 16)
                {
                    Drive(((Id >> (16 - _count)) & 1) != 0);
                }
                else if (_count == 17)
                {
                    // the turn-round clock: the command's phase starts after it
                    _count = 0;
                    _shift = UInt128.Zero;
                    _phase = _command switch
                    {
                        6 => Phase.ReadAddress,
                        7 => Phase.WriteBits,
                        3 => Phase.Erase,
                        _ => Phase.Ignoring,
                    };
                    _longPulses = 0;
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
                break;

            case Phase.ReadTurn:
                _phase = Phase.ReadAddress;
                _count = 0;
                _shift = UInt128.Zero;
                break;

            case Phase.WriteBits:
                _shift = (_shift << 1) | (bit ? UInt128.One : UInt128.Zero);
                if (++_count == 4 * dataBits + addressBits)
                {
                    _phase = Phase.WritePulses;
                    _count = 0;
                    _pulsesGood = true;
                    _lastBitHigh = true;
                }

                break;

            case Phase.WritePulses:
            case Phase.Erase:
                break;   // judged on the falling edge, by how long the clock was high

            case Phase.WriteLast:
                Program();
                _phase = Phase.WriteBits;
                _count = 0;
                _shift = UInt128.Zero;
                break;
        }
    }

    public void Falling(long nanoseconds)
    {
        var highMicroseconds = (nanoseconds - _risingAt) / 1000.0;
        switch (_phase)
        {
            case Phase.Answer when _count == 16:
            case Phase.ReadData when _count == dataBits:
                Drives = false;   // the last bit sent: the IC lets go of the line
                if (_phase == Phase.ReadData)
                {
                    _phase = Phase.ReadTurn;
                }

                break;

            case Phase.WritePulses when _lastBitHigh:
                _lastBitHigh = false;
                break;

            case Phase.WritePulses:
                WritePulses.Add(highMicroseconds);
                if (highMicroseconds < 10)
                {
                    _pulsesGood = false;
                    Problems.Add($"a write clock high only {highMicroseconds:0.0} us");
                }

                if (Vdd < 5.0 || Vpp < 7.5)
                {
                    _pulsesGood = false;
                    Problems.Add($"a write clock at VDD {Vdd:0.00} V, VPP {Vpp:0.00} V");
                }

                if (++_count == 8)
                {
                    _phase = Phase.WriteLast;
                }

                break;

            case Phase.Erase:
                if (highMicroseconds >= 4000)
                {
                    ErasePulses.Add(highMicroseconds);
                    if (Vpp < 8.0)
                    {
                        Problems.Add($"an erase clock at VPP {Vpp:0.00} V");
                    }
                    else if (++_longPulses == 2)
                    {
                        for (var a = 0; a < Memory.Length; a++)
                        {
                            if (a < FactoryStart || a > FactoryEnd)
                            {
                                Memory[a] = (ushort)Blank;
                            }
                        }

                        Erasures++;
                    }
                }

                break;
        }
    }

    // a written block: 4 words, then the address (the bits are in _shift, the first word highest)
    private void Program()
    {
        var address = (int)(_shift & (UInt128)((1u << addressBits) - 1));
        if (!_pulsesGood)
        {
            return;
        }

        if (address % 4 != 0)
        {
            Problems.Add($"a block at 0x{address:X} (not 4-aligned)");
            return;
        }

        for (var w = 0; w < 4; w++)
        {
            var value = (int)((_shift >> (addressBits + (3 - w) * dataBits)) & (UInt128)(uint)Blank);
            if (address + w < Memory.Length)
            {
                Memory[address + w] &= (ushort)value;
            }
        }

        BlocksWritten++;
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
        for (var a = FactoryStart; a <= FactoryEnd && a < words; a++)
        {
            memory[a] = (ushort)(0x0200 + a - FactoryStart);
        }

        return memory;
    }
}
