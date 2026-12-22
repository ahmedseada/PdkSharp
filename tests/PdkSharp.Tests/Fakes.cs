// PdkSharp. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.

using PdkSharp;

// The engine keeps its state in static fields (one programmer per firmware): the tests run one at a time.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace PdkSharp.Tests;

/// <summary>The other end of the link: the chunks the PC sent, as the board reads them, and what the board answered.</summary>
internal sealed class Wire
{
    public Queue<byte[]> Incoming { get; } = new();

    public List<byte> Outgoing { get; } = [];

    public int Offset { get; set; }   // how much of Incoming's first chunk the board has read
}

/// <summary>A link that gives the board the PC's chunks one at a time (a chunk never runs into the next).</summary>
internal readonly struct FakeLink(Wire wire) : IHostLink
{
    public int Read(Span<byte> buffer)
    {
        if (wire.Incoming.Count == 0)
        {
            return 0;
        }

        var chunk = wire.Incoming.Peek();
        var count = Math.Min(buffer.Length, chunk.Length - wire.Offset);
        chunk.AsSpan(wire.Offset, count).CopyTo(buffer);
        wire.Offset += count;
        if (wire.Offset == chunk.Length)
        {
            wire.Incoming.Dequeue();
            wire.Offset = 0;
        }

        return count;
    }

    public void Write(ReadOnlySpan<byte> bytes) => wire.Outgoing.AddRange(bytes.ToArray());
}

/// <summary>
/// The analog stage of the classic ESP32 board as the tests model it: an 8-bit DAC (0 to its full scale), an LM358
/// stage per supply (gain, an output no higher than its supply less its headroom, and a floor), a 100k/20k divider and
/// a 12-bit ADC against 3.3 V (quantised), with errors to set: the DAC's real full scale, the gains, a sense that reads
/// low or high, a broken sense, a missing +15 V.
/// </summary>
internal sealed class AnalogStage
{
    public int Steps { get; set; } = 256;

    public double DacFullScaleVolts { get; set; } = 3.3;

    public double VddGain { get; set; } = 2.0;

    public double VppGain { get; set; } = 1 + 20.0 / 6.8;

    /// <summary>The op-amp's supply, while the board's +15 V switch is on (0: the +15 V source is missing).</summary>
    public double SupplyVolts { get; set; } = 15.0;

    /// <summary>The +15 V switch (IBoard.BoostSwitch): off, the stages have no supply and their outputs sit at the floor.</summary>
    public bool BoostOn { get; private set; }

    /// <summary>The board switched the +15 V: the stages' outputs follow (the fake target in the socket is told).</summary>
    public void Boost(bool on)
    {
        for (var supply = 0; supply < 2; supply++)
        {
            _first[supply] = FirstPole((Supply)supply);
            _from[supply] = TrueVolts((Supply)supply);
            _since[supply] = Now?.Invoke() ?? 0;
        }

        BoostOn = on;
        Changed?.Invoke(TrueVolts(Supply.Vdd), TrueVolts(Supply.Vpp));
    }

    /// <summary>How far below its supply the LM358's output can go (TI: 2 V typical at 10 kohm).</summary>
    public double HeadroomVolts { get; set; } = 2.0;

    public double FloorVolts { get; set; } = 0.005;

    /// <summary>The measurement reads the true output times this (0.98: a sense 2 % low).</summary>
    public double SenseFactor { get; set; } = 1.0;

    public bool SenseBroken { get; set; }

    public int[] Step { get; } = new int[2];

    /// <summary>The stage's time constant (an RC filter's), in microseconds; 0: it follows its control at once (a DAC).</summary>
    public double LagMicroseconds { get; set; }

    /// <summary>
    /// How many equal RC stages of <see cref="LagMicroseconds"/> the lag has: 1, or 2 (the RP2 boards' PWM through two RC
    /// poles of 0.47 ms: the first u + a e^(-t/tau), the second u + (b + a t / tau) e^(-t/tau) after a step to u).
    /// </summary>
    public int Poles { get; set; } = 1;

    /// <summary>The measurement's ADC: its full scale at the pin, in volts, and its counts (12 bits against 3.3 V; an ADS1115 at +-2.048 V: 32768).</summary>
    public double SenseFullScaleVolts { get; set; } = 3.3;

    public int SenseCounts { get; set; } = 4096;

    /// <summary>
    /// <see cref="Highest"/> also follows the outputs through the board's delays (a step of 0.1 ms), not only at each
    /// change: a lagging output reaches its highest between changes.
    /// </summary>
    public bool TrackDelays { get; set; }

    /// <summary>The board's clock, for the lag (the fake board sets it).</summary>
    public Func<long>? Now { get; set; }

    private readonly double[] _from = new double[2];   // where each output was when its control last changed
    private readonly double[] _first = new double[2];  // and, with two poles, where the first pole's output was
    private readonly long[] _since = new long[2];       // and when

    /// <summary>The highest true output each supply has had, in volts.</summary>
    public double[] Highest { get; } = new double[2];

    public List<(Supply Supply, int Step)> Moves { get; } = [];

    // where the output goes at the present step
    private double Settled(Supply supply)
    {
        if (SupplyVolts <= 0 || !BoostOn)
        {
            return 0;
        }

        var gain = supply == Supply.Vdd ? VddGain : VppGain;
        var ideal = Step[(int)supply] * DacFullScaleVolts / (Steps - 1) * gain;
        return Math.Min(SupplyVolts - HeadroomVolts, Math.Max(FloorVolts, ideal));
    }

    public double TrueVolts(Supply supply)
    {
        var target = Settled(supply);
        if (LagMicroseconds <= 0 || Now is null)
        {
            return target;
        }

        var t = (Now() - _since[(int)supply]) / 1000.0 / LagMicroseconds;
        return Poles == 2
            ? target + (_from[(int)supply] - target + (_first[(int)supply] - target) * t) * Math.Exp(-t)
            : target + (_from[(int)supply] - target) * Math.Exp(-t);
    }

    // the first of two poles' output (with one pole, the output itself)
    private double FirstPole(Supply supply)
    {
        var target = Settled(supply);
        if (Poles != 2 || LagMicroseconds <= 0 || Now is null)
        {
            return TrueVolts(supply);
        }

        var t = (Now() - _since[(int)supply]) / 1000.0 / LagMicroseconds;
        return target + (_first[(int)supply] - target) * Math.Exp(-t);
    }

    /// <summary>Notes each output where it is now in <see cref="Highest"/>.</summary>
    public void Track()
    {
        for (var supply = 0; supply < 2; supply++)
        {
            Highest[supply] = Math.Max(Highest[supply], TrueVolts((Supply)supply));
        }
    }

    /// <summary>Told each time a supply changes (the fake target in the socket), with the true VDD and VPP.</summary>
    public Action<double, double>? Changed { get; set; }

    public void Set(Supply supply, int step)
    {
        Assert.InRange(step, 0, Steps - 1);
        _first[(int)supply] = FirstPole(supply);
        _from[(int)supply] = TrueVolts(supply);
        _since[(int)supply] = Now?.Invoke() ?? 0;
        Step[(int)supply] = step;
        Moves.Add((supply, step));
        Highest[(int)supply] = Math.Max(Highest[(int)supply], TrueVolts(supply));
        Changed?.Invoke(TrueVolts(Supply.Vdd), TrueVolts(Supply.Vpp));
    }

    public int MeasureMillivolts(Supply supply)
    {
        if (SenseBroken)
        {
            return 0;
        }

        // the divider's output (/6) on the ADC (12 bits against 3.3 V), then times 6 again
        var atPin = TrueVolts(supply) * SenseFactor / 6;
        var reading = Math.Min(SenseCounts - 1, (int)Math.Round(atPin / SenseFullScaleVolts * SenseCounts));
        return (int)Math.Round(reading * SenseFullScaleVolts * 1000 / SenseCounts * 6);
    }
}

/// <summary>What the fake board shows: its LEDs, its button, its clock, its analog stage and its target lines.</summary>
internal sealed class BoardState
{
    public int Leds { get; set; } = -1;   // -1 until the engine sets them

    public bool Button { get; set; }

    /// <summary>The board's time, in nanoseconds: delays, and each line call's cost (<see cref="LineCallNanoseconds"/>).</summary>
    public long Nanoseconds { get; set; }

    /// <summary>What one call to a target line costs (0: free; the ESP32 at 40 MHz: about what the bench measured).</summary>
    public long LineCallNanoseconds { get; set; }

    public AnalogStage Analog { get; } = new();

    /// <summary>What the board says its stages take to settle (the ESP32's DAC stage: 1 ms here).</summary>
    public int SettleMicroseconds { get; set; } = 1000;

    public int SenseToleranceMillivolts { get; set; } = 5;

    public int LineWriteMicroseconds { get; set; }

    public TargetLines Lines { get; } = new();

    public int InterruptsOffDepth { get; set; }

    public bool CounterOpen { get; set; }

    public bool UartOpen { get; set; }

    /// <summary>A board method that throws (as ChipSharp throws for a wrong pin or bus) after <see cref="FailAfter"/> calls.</summary>
    public string? FailOn { get; set; }

    public int FailAfter { get; set; }

    /// <summary>The method in <see cref="FailOn"/> fails every time from then on, not once.</summary>
    public bool FailAlways { get; set; }

    public void Maybe(string method)
    {
        if (method == FailOn && FailAfter-- <= 0)
        {
            if (!FailAlways)
            {
                FailOn = null;
            }

            throw new ArgumentOutOfRangeException("pin", $"the fake board's {method} failed");
        }
    }

    public int UartBaud { get; set; }

    /// <summary>VDD's true volts when the target UART last opened (it must not drive an unpowered IC).</summary>
    public double UartOpenedAtVdd { get; set; }

    public int InterruptsOffCount { get; set; }

    /// <summary>
    /// The supplies' controls and the +15 V switch, in the order the engine set them: "VDD 12", "VPP 0", "boost on",
    /// "boost off" (a step for VDD and VPP).
    /// </summary>
    public List<string> Events { get; } = [];

    /// <summary>What <see cref="Events"/> held when the engine had started (Engine.Start's switch-off), before the test.</summary>
    public List<string> StartEvents { get; } = [];

    /// <summary>The +15 V switch as the engine last set it.</summary>
    public bool BoostOn => Analog.BoostOn;

    /// <summary>How long the board's BoostSwitch(true) waits for the +15 V to come up (0: at once).</summary>
    public int BoostStartMicroseconds { get; set; }

    /// <summary>Which board 'I' says (IBoard.HardwareMinor): 1 the classic ESP32, 2 the RP2040 Pico, 3 the RP2350-Zero.</summary>
    public int HardwareMinor { get; set; } = 1;

    /// <summary>The stages' output at the top step, as the board's design says (the ESP32's: 3.3 V times 2 and 3.94).</summary>
    public int VddFullScaleMillivolts { get; set; } = 6600;

    public int VppFullScaleMillivolts { get; set; } = 13006;
}

/// <summary>
/// The programmer's ends of the target's clock and data lines, and the IC in the socket (none, or a fake Padauk IC):
/// who drives the data line, what is read, and any moment both drive it at once (a contention).
/// </summary>
internal sealed class TargetLines
{
    public bool ClockIsOutput { get; set; }

    public bool ClockHigh { get; set; }

    public bool DataIsOutput { get; set; }

    public bool DataLevel { get; set; }

    public bool Pa4IsOutput { get; set; }

    public bool Pa4Level { get; set; }

    /// <summary>PA0 an output (an OTP3_1 IC's second clock, during the probe's fifth try).</summary>
    public bool Pa0IsOutput { get; set; }

    public bool Pa0Level { get; set; }

    /// <summary>PA0's rising edges while it was the programmer's output.</summary>
    public int Pa0Rises { get; set; }

    /// <summary>PA7 an output, held low (the OTP3_1 probe).</summary>
    public bool Pa7IsOutput { get; set; }

    /// <summary>The clock's rising edges.</summary>
    public int ClockRises { get; set; }

    /// <summary>Each time PA0 was made an output: how many rising edges the clock had had by then.</summary>
    public List<int> Pa0OutputAtClockRise { get; } = [];

    public IFakeIc? Ic { get; set; }

    public List<string> Contentions { get; } = [];

    public bool Idle => !ClockIsOutput && !DataIsOutput && !Pa4IsOutput && !Pa0IsOutput && !Pa7IsOutput;

    public void CheckContention(string where)
    {
        if (DataIsOutput && Ic is { Drives: true })
        {
            Contentions.Add(where);
        }
    }
}

internal readonly struct FakeBoard(BoardState state) : IBoard
{
    public int HardwareMinor => state.HardwareMinor;

    public void SetLeds(int mask) => state.Leds = mask;

    public bool ButtonPressed() => state.Button;

    public int Milliseconds => (int)(state.Nanoseconds / 1_000_000);

    public int ControlSteps => state.Analog.Steps;

    // the design's numbers, as the board gives them (the ESP32's by default: 3.3 V times the stage's gain)
    public int FullScaleMillivolts(Supply supply) => supply == Supply.Vdd ? state.VddFullScaleMillivolts : state.VppFullScaleMillivolts;

    public int LimitMillivolts(Supply supply) => supply == Supply.Vdd ? 6000 : 11000;

    public void SetControl(Supply supply, int step)
    {
        state.Maybe(nameof(SetControl));
        state.Events.Add($"{(supply == Supply.Vdd ? "VDD" : "VPP")} {step}");
        state.Analog.Set(supply, step);
    }

    public void BoostSwitch(bool on)
    {
        state.Maybe(nameof(BoostSwitch));
        state.Events.Add(on ? "boost on" : "boost off");
        state.Analog.Boost(on);
        if (on)
        {
            state.Nanoseconds += state.BoostStartMicroseconds * 1000L;
        }
    }

    public int MeasureMillivolts(Supply supply)
    {
        state.Maybe(nameof(MeasureMillivolts));
        return state.Analog.MeasureMillivolts(supply);
    }

    public int ReferenceMillivolts => 3300;

    public int SettleMicroseconds => state.SettleMicroseconds;

    public int SenseToleranceMillivolts => state.SenseToleranceMillivolts;

    public int LineWriteMicroseconds => state.LineWriteMicroseconds;

    public void DelayMicroseconds(int microseconds)
    {
        if (!state.Analog.TrackDelays)
        {
            state.Nanoseconds += microseconds * 1000L;
            return;
        }

        for (var left = microseconds; left > 0; left -= 100)
        {
            state.Nanoseconds += Math.Min(100, left) * 1000L;
            state.Analog.Track();
        }
    }

    public void TargetLinesIdle()
    {
        Call();
        var lines = state.Lines;
        lines.DataIsOutput = false;
        lines.ClockIsOutput = false;
        lines.Pa4IsOutput = false;
        lines.Pa0IsOutput = false;
        lines.Pa7IsOutput = false;
        if (lines.ClockHigh)
        {
            lines.ClockHigh = false;   // the pull-down takes the clock low
            lines.Ic?.Falling(state.Nanoseconds);
        }
    }

    public void ClockOutput()
    {
        Call();
        state.Lines.ClockIsOutput = true;
        ClockWrite(false);
    }

    public void ClockWrite(bool high)
    {
        Call();
        var lines = state.Lines;
        Assert.True(lines.ClockIsOutput, "the clock written while it is not an output");
        if (high == lines.ClockHigh)
        {
            return;
        }

        lines.ClockHigh = high;
        if (high)
        {
            lines.ClockRises++;
            lines.Ic?.Rising(lines, state.Nanoseconds);
            lines.CheckContention("a rising clock edge");
        }
        else
        {
            lines.Ic?.Falling(state.Nanoseconds);
        }
    }

    public void DataOutput()
    {
        Call();
        state.Lines.DataIsOutput = true;
        state.Lines.DataLevel = false;
        state.Lines.CheckContention("the data line made an output");
    }

    public void DataInput()
    {
        Call();
        state.Lines.DataIsOutput = false;
    }

    public void DataWrite(bool high)
    {
        Call();
        Assert.True(state.Lines.DataIsOutput, "the data line written while it is not an output");
        state.Lines.DataLevel = high;
        state.Lines.CheckContention("the data line written");
    }

    public bool DataRead()
    {
        Call();
        state.Maybe(nameof(DataRead));
        var lines = state.Lines;
        return lines.DataIsOutput ? lines.DataLevel : lines.Ic is { Drives: true } ic && ic.Data;   // else the pull-down
    }

    public void Pa4Output()
    {
        Call();
        state.Lines.Pa4IsOutput = true;
        state.Lines.Pa4Level = false;
    }

    public void Pa4Write(bool high)
    {
        Call();
        var lines = state.Lines;
        Assert.True(lines.Pa4IsOutput, "PA4 written while it is not an output");
        if (high != lines.Pa4Level)
        {
            lines.Pa4Level = high;
            lines.Ic?.Pa4Changed(high, state.Nanoseconds);
        }
    }

    public void Pa0Output()
    {
        Call();
        state.Lines.Pa0IsOutput = true;
        state.Lines.Pa0Level = false;
        state.Lines.Pa0OutputAtClockRise.Add(state.Lines.ClockRises);
    }

    public void Pa0Write(bool high)
    {
        Call();
        var lines = state.Lines;
        Assert.True(lines.Pa0IsOutput, "PA0 written while it is not an output");
        if (high != lines.Pa0Level)
        {
            lines.Pa0Level = high;
            if (high)
            {
                lines.Pa0Rises++;
            }

            lines.Ic?.Pa0Changed(lines, high, state.Nanoseconds);
        }
    }

    public void Pa7Output()
    {
        Call();
        state.Lines.Pa7IsOutput = true;
    }

    public int InterruptsOff()
    {
        state.InterruptsOffDepth++;
        state.InterruptsOffCount++;
        return 1;
    }

    public void InterruptsRestore(int value)
    {
        Assert.Equal(1, value);
        state.InterruptsOffDepth--;
        Assert.True(state.InterruptsOffDepth >= 0, "interrupts restored more often than turned off");
    }

    // ---- calibration: the IC's loop, if it runs one, answers the counter ----

    public void CounterOpen()
    {
        Call();
        Assert.False(state.Lines.ClockIsOutput, "PA3 counted while the programmer drives it");
        state.CounterOpen = true;
    }

    public int CounterMeasure(int microseconds)
    {
        state.Maybe(nameof(CounterMeasure));
        Assert.True(state.CounterOpen, "a measurement before CounterOpen");
        state.Nanoseconds += microseconds * 1000L;
        var loop = RunningLoop();
        return loop is null ? 0 : (int)Math.Floor(loop.Pa3Hertz * microseconds / 1e6);
    }

    public bool CounterGate(int periods, int timeoutMicroseconds)
    {
        Assert.True(state.CounterOpen, "a gate before CounterOpen");
        Assert.True(periods > 0, "a gate of no periods");
        var loop = RunningLoop();
        if (loop is null)
        {
            state.Nanoseconds += timeoutMicroseconds * 1000L;
            return false;
        }

        // to the next falling edge, then the periods
        state.Nanoseconds += (long)((periods + 1) * 1e9 / loop.Pa3Hertz);
        loop.Step(periods);
        return true;
    }

    public void CounterClose()
    {
        Call();
        state.CounterOpen = false;
    }

    public bool Pa0Read()
    {
        Call();
        return RunningLoop() is { } loop && loop.Pa0;
    }

    // ---- run mode: the IC's serial port, if it runs one ----

    public void TargetUartOpen(int baud)
    {
        Call();
        state.UartOpen = true;
        state.UartBaud = baud;
        state.UartOpenedAtVdd = state.Analog.TrueVolts(Supply.Vdd);
        if (RunningSerial() is { } serial)
        {
            serial.OpenedAt = baud;
        }
    }

    public int TargetDetectBaud(int timeoutMicroseconds)
    {
        Assert.True(state.UartOpen, "the speed detected on a UART that is not open");
        var serial = RunningSerial();
        var baud = serial?.Detect() ?? 0;
        state.Nanoseconds += (baud > 0 ? 10 * 1000000L / baud : timeoutMicroseconds) * 1000L;
        if (baud > 0)
        {
            state.UartBaud = baud;
        }

        return baud;
    }

    public void TargetUartClose()
    {
        Call();
        state.UartOpen = false;
        if (RunningSerial() is { } serial)
        {
            serial.OpenedAt = 0;
        }
    }

    public int TargetUartRead(Span<byte> buffer)
    {
        state.Maybe(nameof(TargetUartRead));
        Assert.True(state.UartOpen, "the UART read before it is open");
        var serial = RunningSerial();
        return serial is not null && serial.Detected && Math.Abs(serial.OpenedAt - serial.Baud) * 100 <= serial.Baud * 3
            ? serial.Read(buffer) : 0;
    }

    public void TargetUartWrite(ReadOnlySpan<byte> bytes)
    {
        Assert.True(state.UartOpen, "the UART written before it is open");
        RunningSerial()?.Received.AddRange(bytes.ToArray());
    }

    private FakeSerial? RunningSerial() =>
        state.Lines.Ic is { Running: true, Serial: { } serial } ? serial : null;

    private FakeCalibrationLoop? RunningLoop() =>
        state.Lines.Ic is { Running: true, Loop: { } loop } ? loop : null;

    private void Call() => state.Nanoseconds += state.LineCallNanoseconds;
}

/// <summary>An engine on a fake link and board, started as the firmware starts; the PC's side of the protocol.</summary>
internal sealed class Session
{
    private readonly Wire _wire = new();
    private FakeLink _link;
    private FakeBoard _board;

    public Session(Action<AnalogStage>? analog = null, IFakeIc? ic = null, Action<BoardState>? board = null)
    {
        Board.Analog.Now = () => Board.Nanoseconds;
        analog?.Invoke(Board.Analog);
        board?.Invoke(Board);
        if (ic is not null)
        {
            Board.Lines.Ic = ic;
            Board.Analog.Changed = ic.Supplies;
        }

        _link = new FakeLink(_wire);
        _board = new FakeBoard(Board);
        Engine.Start(ref _board);
        Board.Analog.Moves.Clear();
        Board.StartEvents.AddRange(Board.Events);
        Board.Events.Clear();
    }

    public BoardState Board { get; } = new();

    /// <summary>Sends one chunk of bytes and lets the engine take all of it.</summary>
    public void Send(params byte[] chunk)
    {
        _wire.Incoming.Enqueue(chunk);
        while (_wire.Incoming.Count > 0)
        {
            Engine.Poll(ref _link, ref _board);
        }
    }

    /// <summary>A command frame, as easypdkprog writes it: the command, the payload's length, the payload.</summary>
    public void Command(char command, params byte[] payload) =>
        Send([(byte)command, (byte)payload.Length, .. payload]);

    /// <summary>'O' with VDD and VPP in millivolts.</summary>
    public void SetVoltages(int vddMillivolts, int vppMillivolts) =>
        Command('O', [.. BitConverter.GetBytes(vddMillivolts), .. BitConverter.GetBytes(vppMillivolts)]);

    public void Wait(int milliseconds) => Board.Nanoseconds += milliseconds * 1_000_000L;

    /// <summary>Lets time pass with nothing from the PC, the engine polling once a millisecond.</summary>
    public void Idle(int milliseconds)
    {
        for (var i = 0; i < milliseconds; i++)
        {
            Wait(1);
            Engine.Poll(ref _link, ref _board);
        }
    }

    /// <summary>Every byte the board sent since the last call.</summary>
    public byte[] Output()
    {
        var bytes = _wire.Outgoing.ToArray();
        _wire.Outgoing.Clear();
        return bytes;
    }

    /// <summary>
    /// The answers the board sent since the last call, each read as easypdkprog reads one: a type, a length of two bytes
    /// (low first), the payload; anything left over fails the test.
    /// </summary>
    public List<(char Type, byte[] Payload)> Answers()
    {
        var bytes = Output();
        var answers = new List<(char, byte[])>();
        var at = 0;
        while (at < bytes.Length)
        {
            Assert.True(bytes.Length - at >= 3, $"a header cut short at byte {at}: {Convert.ToHexString(bytes)}");
            var length = bytes[at + 1] | (bytes[at + 2] << 8);
            Assert.True(bytes.Length - at - 3 >= length, $"a payload cut short at byte {at}: {Convert.ToHexString(bytes)}");
            answers.Add(((char)bytes[at], bytes.AsSpan(at + 3, length).ToArray()));
            at += 3 + length;
        }

        return answers;
    }

    /// <summary>The one answer the board sent since the last call.</summary>
    public (char Type, byte[] Payload) Answer() => Assert.Single(Answers());
}
