// PdkSharp. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.

using PdkSharp;
using static PdkSharp.Tests.Checks;

namespace PdkSharp.Tests;

/// <summary>
/// 'P' after the OTP3_1 probe (fpdk.c's FPDK_ProbeIC, its fifth kind: the 16-bit PMC251, PMC271, PMS271): the five
/// tries in their order, each with its clocks on PA3, the fifth with PA0 as its second clock and PA7 held low, and those
/// two lines released after; an OTP3_1 IC found by its id; the ICs found before it found as they were, with no fifth try;
/// and every other command refused on OTP3_1 with nothing powered.
/// </summary>
public sealed class ProbeTests
{
    // the clock's rising edges of each try: flash (the key, the 16-bit answer, one more), OTP1_2 and OTP2_2 (the key,
    // 2 x 16 + 12 bits), OTP2_1 (the key, 16 + 12), OTP3_1 (its key of 32 + 27 bits; its answer comes on PA0)
    private const int Flash = 49, Otp1_2 = 76, Otp2_2 = 76, Otp2_1 = 60, Otp3_1 = 59;

    [Fact]
    public void P_in_an_empty_socket_tries_five_kinds_the_last_with_PA0_and_PA7_and_finds_nothing()
    {
        var session = new Session();

        session.Command('P');

        var payload = session.Answer().Payload;
        Assert.Equal(16, payload.Length);
        Assert.Equal((0u, 4500u, 2000u, 0u), (BitConverter.ToUInt32(payload, 0), BitConverter.ToUInt32(payload, 4),
            BitConverter.ToUInt32(payload, 8), BitConverter.ToUInt32(payload, 12)));
        var lines = session.Board.Lines;
        Assert.Equal(Flash + Otp1_2 + Otp2_2 + Otp2_1 + Otp3_1, lines.ClockRises);   // 320
        Assert.Equal(16 + 1 + 12, lines.Pa0Rises);                                    // 29: a word, a 1, the id
        Assert.Equal([Flash + Otp1_2 + Otp2_2 + Otp2_1], lines.Pa0OutputAtClockRise); // PA0 an output in the fifth try only
        Assert.False(lines.Pa0IsOutput || lines.Pa7IsOutput);
        AssertLeftSafe(session);
    }

    [Fact]
    public void P_finds_an_OTP3_1_PMC251_by_its_id_in_the_answer_on_PA0()
    {
        var ic = new FakeOtp3(id: 0x058);
        var session = new Session(ic: ic);

        session.Command('P');

        var payload = session.Answer().Payload;
        var response = BitConverter.ToUInt32(payload, 0);
        Assert.Equal(0x31u, BitConverter.ToUInt32(payload, 12));
        Assert.Equal(0x058u, response & 0xFFF);
        Assert.Equal((1u << 12) | 0x058u, response);   // a word of 0, a 1, the id
        Assert.Equal(5, ic.Entries);                    // each try enters; only the fifth's key is its own
        Assert.Equal(29, ic.BitsSent);
        Assert.Empty(ic.Problems);                      // PA7 held low while it answered
        AssertLeftSafe(session);
    }

    [Fact]
    public void A_flash_or_OTP1_2_IC_is_found_as_before_and_the_OTP3_1_try_does_not_run()
    {
        var pfs154 = new Session(ic: new FakePadauk());
        pfs154.Command('P');
        var flash = pfs154.Answer().Payload;

        Assert.Equal((0xF0u, 0xAA1u), (BitConverter.ToUInt32(flash, 12), BitConverter.ToUInt32(flash, 0) & 0xFFF));
        Assert.Equal(Flash, pfs154.Board.Lines.ClockRises);
        Assert.Empty(pfs154.Board.Lines.Pa0OutputAtClockRise);

        var pms150c = new Session(ic: new FakeOtp());
        pms150c.Command('P');
        var otp = pms150c.Answer().Payload;

        Assert.Equal(0x12u, BitConverter.ToUInt32(otp, 12));
        Assert.Equal(Flash + Otp1_2, pms150c.Board.Lines.ClockRises);
        Assert.Empty(pms150c.Board.Lines.Pa0OutputAtClockRise);
        AssertLeftSafe(pms150c);
    }

    [Theory]
    [InlineData('R')]
    [InlineData('Z')]
    [InlineData('W')]
    [InlineData('V')]
    [InlineData('E')]
    public void Every_other_command_on_an_OTP3_1_IC_is_unknown_with_nothing_powered(char command)
    {
        var ic = new FakeOtp3();
        var session = new Session(ic: ic);
        var pmc251 = IcData.Pmc251;

        session.Command(command, command switch
        {
            'R' => pmc251.Read(count: 16),
            'Z' => pmc251.BlankCheck(count: 16),
            'W' => pmc251.Write(count: 16),
            'V' => pmc251.Verify(count: 16),
            _ => pmc251.Erase(),
        });

        Assert.Equal(Protocol.ErrorUnknown, Result(session.Answer()));
        Assert.Equal(0, ic.Entries);
        Assert.Empty(session.Board.Events);   // no supply, not even the +15 V
        Assert.Equal(0, session.Board.Lines.ClockRises);
    }
}
