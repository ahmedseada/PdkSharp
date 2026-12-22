// PdkSharp. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.
//
// The model follows the programming interface as the "Clean room analysis of the PMS150C/PFS154 programming sequence"
// (cpldcpu, free-pdk) describes it and free-pdk's Easy PDK firmware drives it.

namespace PdkSharp.Tests;

/// <summary>An IC in the socket, as the fake board's lines and supplies drive it.</summary>
internal interface IFakeIc
{
    bool Drives { get; }

    bool Data { get; }

    bool Running { get; }

    FakeCalibrationLoop? Loop { get; }

    FakeSerial? Serial { get; }

    void Supplies(double vdd, double vpp);

    void Rising(TargetLines lines, long nanoseconds);

    void Falling(long nanoseconds);

    void Pa4Changed(bool level, long nanoseconds);

    /// <summary>PA0 changed while the programmer drives it (an OTP3_1 IC's second clock); most ICs ignore it.</summary>
    void Pa0Changed(TargetLines lines, bool level, long nanoseconds)
    {
    }
}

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
/// <para>
/// <paramref name="kind"/> 2 is a FLASH_2 IC (the PFS172, fpdk.c's FLASH_2 path): its commands are 0xC read, 7 write and 5
/// erase; its answer is 17 clocks (4 it does not drive, a 1, the id); a write block is the 13 address bits first, then the
/// 4 words, then per clock group one short clock, the long write clocks (VDD 5 V or more; VPP may be 0) and 4 short ones,
/// after which the block is programmed; an erase clock wants VDD 5 V or more. The factory area is the last 32 words but
/// 16 (0x7E0-0x7EF of 2K, 0xBE0-0xBEF of the PFS173's 3K).
/// </para>
/// </summary>
internal sealed class FakePadauk(int id = 0xAA1, int words = 0x800, int dataBits = 14, int addressBits = 13, int kind = 1) : IFakeIc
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
    private int _shortAfter;   // FLASH_2 write: the short clocks after the long ones

    public int Id { get; } = id;

    public int Blank { get; } = (1 << dataBits) - 1;

    /// <summary>1 for FLASH_1 (the PFS154, the PFS173), 2 for FLASH_2 (the PFS172).</summary>
    public int Kind { get; } = kind;

    /// <summary>The factory area's first word: 0x7E0 of 2K words, 0xBE0 of 3K (to <see cref="FactoryEnd"/>).</summary>
    public int FactoryStart { get; } = words - 0x20;

    public int FactoryEnd => FactoryStart + 0xF;

    /// <summary>The flash, each word its bits; blank but its factory area (IHRC and bandgap values).</summary>
    public ushort[] Memory { get; } = CreateMemory(words, dataBits, words - 0x20);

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

    /// <summary>The calibration loop easypdkprog wrote into it, which it runs when powered with VPP off; null: none.</summary>
    public FakeCalibrationLoop? Loop { get; set; }

    /// <summary>Its program's serial port (run mode), which sends from the moment it runs; null: none.</summary>
    public FakeSerial? Serial { get; set; }

    /// <summary>True while it runs its program (VDD up, not in programming mode).</summary>
    public bool Running => _phase == Phase.Running;

    /// <summary>VDD the last time it changed while the IC ran its program.</summary>
    public double RunningVdd { get; private set; }

    public bool Data { get; private set; }

    // the answer's clocks: 16 (3 not driven, a 1, the id) on FLASH_1, 17 (4 not driven) on FLASH_2
    private int AnswerBits => Kind == 2 ? 17 : 16;

    /// <summary>The supplies changed (the board's analog stage tells).</summary>
    public void Supplies(double vdd, double vpp)
    {
        var rising = Vdd < 1.5 && vdd >= 1.5;
        Vdd = vdd;
        Vpp = vpp;
        if (_phase == Phase.Running && vdd >= 1.0)
        {
            RunningVdd = vdd;
        }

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
                RunningVdd = vdd;
                Loop?.Start();
                Serial?.Start();
            }
        }
    }

    public void Pa4Changed(bool level, long nanoseconds)
    {
    }

    public void Rising(TargetLines lines, long nanoseconds)
    {
        _risingAt = nanoseconds;
        var bit = lines.DataIsOutput && lines.DataLevel;   // a flash IC takes its bits on PA6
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
                if (_count == AnswerBits - 12)
                {
                    Drive(true);
                }
                else if (_count > AnswerBits - 12 && _count <= AnswerBits)
                {
                    Drive(((Id >> (AnswerBits - _count)) & 1) != 0);
                }
                else if (_count == AnswerBits + 1)
                {
                    // the turn-round clock: the command's phase starts after it
                    _count = 0;
                    _shift = UInt128.Zero;
                    _phase = (Kind, _command) switch
                    {
                        (1, 6) or (2, 0xC) => Phase.ReadAddress,
                        (_, 7) => Phase.WriteBits,
                        (1, 3) or (2, 5) => Phase.Erase,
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
                    _shortAfter = 0;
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
            case Phase.Answer when _count == AnswerBits:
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

            case Phase.WritePulses when Kind == 2:
                // FLASH_2: a short clock, the long write clocks, then 4 short ones that end the block
                if (highMicroseconds >= 10)
                {
                    WritePulses.Add(highMicroseconds);
                    if (Vdd < 5.0)
                    {
                        _pulsesGood = false;
                        Problems.Add($"a write clock at VDD {Vdd:0.00} V");
                    }

                    _count++;
                }
                else if (_count > 0 && ++_shortAfter == 4)
                {
                    Program();
                    _phase = Phase.WriteBits;
                    _count = 0;
                    _shift = UInt128.Zero;
                }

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
                    if (Kind == 1 ? Vpp < 8.0 : Vdd < 5.0)
                    {
                        Problems.Add($"an erase clock at VDD {Vdd:0.00} V, VPP {Vpp:0.00} V");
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

    // a written block: FLASH_1 4 words, then the address; FLASH_2 the address, then 4 words (the bits are in _shift, the
    // first highest)
    private void Program()
    {
        var addressShift = Kind == 2 ? 4 * dataBits : 0;
        var wordsShift = Kind == 2 ? 0 : addressBits;
        var address = (int)((_shift >> addressShift) & (UInt128)((1u << addressBits) - 1));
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
            var value = (int)((_shift >> (wordsShift + (3 - w) * dataBits)) & (UInt128)(uint)Blank);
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

    private static ushort[] CreateMemory(int words, int dataBits, int factoryStart)
    {
        var memory = new ushort[words];
        Array.Fill(memory, (ushort)((1 << dataBits) - 1));
        for (var a = factoryStart; a <= factoryStart + 0xF && a < words; a++)
        {
            memory[a] = (ushort)(0x0200 + a - factoryStart);
        }

        return memory;
    }
}

/// <summary>
/// The calibration loop as the IC runs it (fpdkiccalib.c's): A from 0, the trim register = A, A + 1 in each pass that
/// sees PA4 high, PA3 toggled once a pass of 7 cycles. The system clock as a function of the trim; the bandgap's
/// comparator (on PA0) high below a threshold, low from it on.
/// </summary>
internal sealed class FakeCalibrationLoop(int kind, Func<int, double> systemClock, int bandgapThreshold = 0x70)
{
    public int Kind { get; } = kind;

    public int Trim { get; private set; }

    /// <summary>False: PA4's high is too low for the IC to read (its VIH), so the trim never moves.</summary>
    public bool SeesPa4High { get; set; } = true;

    public List<int> Gates { get; } = [];

    public void Start() => Trim = 0;

    /// <summary>The system clock at the trim now, in Hz.</summary>
    public double SystemClock => systemClock(Trim);

    /// <summary>PA3's frequency: one period a pass of 7 cycles.</summary>
    public double Pa3Hertz => SystemClock / 7;

    public bool Pa0 => Trim < bandgapThreshold;

    public void Step(int passes)
    {
        Gates.Add(passes);
        if (SeesPa4High)
        {
            Trim = (Trim + passes) & 0xFF;
        }
    }
}

/// <summary>
/// The IC program's serial port in run mode: at <paramref name="baud"/>, it sends the bytes given from the moment it
/// runs ('U' first, for the programmer to find the speed), and keeps what it receives. The board's speed detection
/// times its first byte as ChipSharp's Uart.DetectBaud does: the standard speed within 3 %, else the speed itself.
/// </summary>
internal sealed class FakeSerial(int baud, byte[] sends)
{
    private static readonly int[] Standard = [1200, 2400, 4800, 9600, 14400, 19200, 28800, 38400, 57600, 76800, 115200, 230400, 460800];

    private int _sent;      // bytes of `sends` delivered through the UART

    public int Baud { get; } = baud;

    public List<byte> Received { get; } = [];

    /// <summary>The speed the board's UART was opened at; 0: not open.</summary>
    public int OpenedAt { get; set; }

    /// <summary>True once the board has timed the first byte.</summary>
    public bool Detected { get; private set; }

    /// <summary>How many of the board's looks for the first byte find nothing yet (the IC's program starting).</summary>
    public int LooksBeforeFirstByte { get; init; }

    private int _looks;

    public void Start()
    {
        _sent = 0;
        _looks = 0;
        OpenedAt = 0;
        Detected = false;
    }

    /// <summary>The board times the next byte: the first (dropped); 0 when there is none (or it was timed already).</summary>
    public int Detect()
    {
        if (Detected || sends.Length == 0 || _looks++ < LooksBeforeFirstByte)
        {
            return 0;
        }

        Detected = true;
        _sent = 1;
        var speed = Baud;
        foreach (var standard in Standard)
        {
            if (Math.Abs(Baud - standard) * 100 <= standard * 3)
            {
                speed = standard;
            }
        }

        OpenedAt = speed;
        return speed;
    }

    /// <summary>What the UART has received of the IC's bytes since it opened (the first byte passed before it did).</summary>
    public int Read(Span<byte> buffer)
    {
        if (OpenedAt == 0)
        {
            return 0;
        }

        _sent = Math.Max(_sent, 1);
        var count = Math.Min(buffer.Length, sends.Length - _sent);
        sends.AsSpan(_sent, count).CopyTo(buffer);
        _sent += count;
        return count;
    }
}
