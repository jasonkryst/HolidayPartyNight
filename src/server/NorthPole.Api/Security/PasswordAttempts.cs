using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;

namespace NorthPole.Api.Security;

/// <summary>
/// Limits wrong admin passwords per username, whatever address they come from. Every browser that has never
/// signed in shares one count, so an attacker can fill it. One that has (<see cref="AdminDevices"/>) has its
/// own, so that can't keep the real admin out. Made-up usernames are counted too: a refusal says nothing
/// about which ones exist.
/// </summary>
public sealed class PasswordAttempts(TimeProvider time) : AttemptLimiter<string>(time, Max, Window)
{
    public const int Max = 10;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    /// <summary>What a try counts against. Hashed, so a username of any length takes the same room.</summary>
    public static string Key(string username, Guid? device) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{device}|{username}")));
}

/// <summary>
/// Remembers, in an encrypted cookie, that a browser has signed in to an account before. It never signs
/// anyone in or skips a step: it only gives that browser its own allowance of wrong passwords.
/// </summary>
public sealed class AdminDevices(IDataProtectionProvider protection)
{
    private static readonly TimeSpan KeepFor = TimeSpan.FromDays(365);

    // One per account, so two admins can share a laptop.
    private static string CookieName(Guid userId) => $"northpole.device.{userId:N}";

    // Tied to the account: renaming the cookie can't make it work for another admin.
    private ITimeLimitedDataProtector Protector(Guid userId) =>
        protection.CreateProtector("NorthPole.AdminDevice", userId.ToString()).ToTimeLimitedDataProtector();

    /// <summary>This browser's id if it has signed in to the account before, else null.</summary>
    public Guid? Known(HttpContext http, Guid userId)
    {
        if (http.Request.Cookies[CookieName(userId)] is not { Length: > 0 } cookie) return null;
        try { return Guid.TryParseExact(Protector(userId).Unprotect(cookie), "N", out var id) ? id : null; }
        catch (CryptographicException) { return null; } // forged, expired, or from before the keys changed
    }

    /// <summary>Call only for someone fully signed in.</summary>
    public void Remember(HttpContext http, Guid userId)
    {
        var id = Known(http, userId) ?? Guid.NewGuid();
        http.Response.Cookies.Append(CookieName(userId), Protector(userId).Protect(id.ToString("N"), KeepFor), new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Secure = http.Request.IsHttps,
            Path = "/api/admin",
            MaxAge = KeepFor,
            IsEssential = true,
        });
    }
}
