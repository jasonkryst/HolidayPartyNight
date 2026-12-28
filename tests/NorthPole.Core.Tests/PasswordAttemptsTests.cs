using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using NorthPole.Api.Security;

namespace NorthPole.Core.Tests;

public class PasswordAttemptsTests
{
    private readonly FakeTime _clock = new();

    [Fact]
    public void Strangers_share_one_count_and_a_known_browser_has_its_own()
    {
        var attempts = new PasswordAttempts(_clock);
        var (stranger, known, other) = (PasswordAttempts.Key("ana", null), PasswordAttempts.Key("ana", Guid.NewGuid()), PasswordAttempts.Key("bo", null));
        for (var i = 0; i < PasswordAttempts.Max; i++) Assert.True(attempts.TryStart(stranger));
        Assert.False(attempts.TryStart(stranger));
        Assert.True(attempts.TryStart(other));
        for (var i = 0; i < PasswordAttempts.Max; i++) Assert.True(attempts.TryStart(known));
        Assert.False(attempts.TryStart(known)); // a stolen cookie doesn't mean endless guesses
        attempts.Clear(known);
        Assert.True(attempts.TryStart(known));
        Assert.False(attempts.TryStart(stranger));
        _clock.Now += PasswordAttempts.Window;
        Assert.True(attempts.TryStart(stranger));
    }

    [Fact]
    public void Made_up_usernames_are_forgotten_once_their_time_is_up()
    {
        var attempts = new PasswordAttempts(_clock);
        for (var i = 0; i < 500; i++) attempts.TryStart(PasswordAttempts.Key($"nobody{i}", null));
        _clock.Now += PasswordAttempts.Window;
        attempts.TryStart(PasswordAttempts.Key("ana", null));
        Assert.Equal(1, attempts.Tracked);
    }

    [Fact]
    public void A_browser_is_known_only_to_the_account_it_signed_in_to()
    {
        var devices = new AdminDevices(new EphemeralDataProtectionProvider());
        var (ana, bo) = (Guid.NewGuid(), Guid.NewGuid());
        var signIn = new DefaultHttpContext();
        devices.Remember(signIn, ana);
        var set = signIn.Response.Headers.SetCookie.ToString();
        Assert.Contains("httponly", set);
        Assert.Contains("samesite=strict", set);
        var value = Uri.UnescapeDataString(set.Split(';')[0].Split('=', 2)[1]);

        Guid? Known(Guid user, string cookie)
        {
            var http = new DefaultHttpContext();
            http.Request.Headers.Cookie = $"northpole.device.{user:N}={cookie}";
            return devices.Known(http, user);
        }
        Assert.NotNull(Known(ana, value));
        Assert.Null(Known(bo, value)); // renamed for another account
        Assert.Null(Known(ana, value[..^2]));
        Assert.Null(Known(ana, Guid.NewGuid().ToString("N")));
        Assert.Null(devices.Known(new DefaultHttpContext(), ana));
    }

    private sealed class FakeTime : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
