using System.Text;
using NorthPole.Api.Security;

namespace NorthPole.Core.Tests;

public class MfaTests
{
    // RFC 6238's own test secret and vectors (last six digits).
    private static readonly byte[] Secret = Encoding.ASCII.GetBytes("12345678901234567890");
    private static DateTimeOffset At(long seconds) => DateTimeOffset.FromUnixTimeSeconds(seconds);

    [Theory]
    [InlineData(59, "287082")]
    [InlineData(1111111109, "081804")]
    [InlineData(2000000000, "279037")]
    public void Accepts_the_RFC_codes(long time, string code) =>
        Assert.Equal(time / 30, AdminMfa.MatchStep(Secret, code, At(time)));

    [Theory]
    [InlineData(29, true)]   // one step early
    [InlineData(89, true)]   // one step late
    [InlineData(60, true)]
    [InlineData(90, false)] // two steps late
    [InlineData(149, false)]
    public void Allows_one_step_of_clock_drift_and_no_more(long now, bool ok) =>
        Assert.Equal(ok ? 1 : null, AdminMfa.MatchStep(Secret, "287082", At(now)));

    [Theory]
    [InlineData("")]
    [InlineData("28708")]
    [InlineData("0287082")]
    [InlineData("94287082")]
    [InlineData("28708a")]
    [InlineData("٢٨٧٠٨٢")] // digits, but not ASCII ones
    [InlineData("287083")]
    public void Refuses_anything_else(string code) => Assert.Null(AdminMfa.MatchStep(Secret, code, At(59)));

    [Fact]
    public void Five_tries_then_a_wait_per_account()
    {
        var clock = new FakeTime();
        var attempts = new MfaAttempts(clock);
        var (ana, bo) = (Guid.NewGuid(), Guid.NewGuid());
        for (var i = 0; i < MfaAttempts.Max; i++) Assert.True(attempts.TryStart(ana));
        Assert.False(attempts.TryStart(ana));
        Assert.True(attempts.TryStart(bo));
        clock.Now += MfaAttempts.Window - TimeSpan.FromSeconds(1);
        Assert.False(attempts.TryStart(ana));
        clock.Now += TimeSpan.FromSeconds(1);
        Assert.True(attempts.TryStart(ana));
    }

    [Fact]
    public void A_code_that_works_starts_the_count_afresh()
    {
        var attempts = new MfaAttempts(new FakeTime());
        var id = Guid.NewGuid();
        for (var i = 0; i < MfaAttempts.Max; i++) attempts.TryStart(id);
        attempts.Clear(id);
        Assert.True(attempts.TryStart(id));
    }

    private sealed class FakeTime : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
