using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using NorthPole.Data;
using NorthPole.Data.Entities;
using OtpNet;

namespace NorthPole.Api.Security;

public enum MfaResult { AppCode, RecoveryCode, Wrong, TooManyTries, SecretUnreadable }

/// <summary>
/// Two-step sign-in with an authenticator app (TOTP, RFC 6238) and single-use recovery codes.
/// The secret is encrypted with the Data Protection keys; recovery codes are stored hashed and don't
/// need those keys, so they still work if the keys are lost.
/// </summary>
public sealed class AdminMfa(AppDbContext db, IDataProtectionProvider protection, MfaAttempts attempts, TimeProvider time, ILogger<AdminMfa> log)
{
    public const int RecoveryCodeCount = 10;
    private const string Issuer = "Holiday Party Night";
    private const string RecoveryAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // no I, O, 0 or 1
    private const int RecoveryLength = 16; // 80 random bits: far too many to guess, so a fast hash is safe

    // Tied to the account: a secret copied onto another admin's row can't be read.
    private IDataProtector Protector(Guid userId) => protection.CreateProtector("NorthPole.AdminMfa", userId.ToString());

    /// <summary>Gives the admin a new secret, not in use until a code has worked. The caller saves.</summary>
    public (string Secret, string Uri) StartSetup(AdminUser user)
    {
        var secret = KeyGeneration.GenerateRandomKey(OtpHashMode.Sha1); // SHA-1 is what every authenticator app supports
        user.MfaSecret = Protector(user.Id).Protect(Convert.ToBase64String(secret));
        user.MfaLastStep = null;
        var text = Base32Encoding.ToString(secret).TrimEnd('=');
        return (text, new OtpUri(OtpType.Totp, text, user.Username, Issuer).ToString());
    }

    /// <summary>Checks an app code or a recovery code, and uses it up.</summary>
    public async Task<MfaResult> UseCodeAsync(AdminUser user, string? input, CancellationToken ct)
    {
        if (!attempts.TryStart(user.Id)) return MfaResult.TooManyTries;
        var code = Normalize(input);
        var result = MfaResult.Wrong;
        if (IsAppCode(code))
        {
            if (ReadSecret(user) is not { } secret) return MfaResult.SecretUnreadable;
            // The database decides, so the same code sent twice at once works only once.
            if (MatchStep(secret, code, time.GetUtcNow()) is { } step
                && await db.AdminUsers.Where(u => u.Id == user.Id && (u.MfaLastStep == null || u.MfaLastStep < step))
                    .ExecuteUpdateAsync(s => s.SetProperty(u => u.MfaLastStep, step), ct) == 1)
                result = MfaResult.AppCode;
        }
        else if (code.Length == RecoveryLength)
        {
            var hash = HashRecoveryCode(user.Id, code);
            if (await db.AdminRecoveryCodes.Where(r => r.AdminUserId == user.Id && r.CodeHash == hash).ExecuteDeleteAsync(ct) == 1)
                result = MfaResult.RecoveryCode;
        }
        if (result != MfaResult.Wrong) attempts.Clear(user.Id);
        return result;
    }

    /// <summary>Replaces the admin's recovery codes and returns the new ones, to be shown once. The caller saves.</summary>
    public async Task<string[]> ReplaceRecoveryCodesAsync(AdminUser user, CancellationToken ct)
    {
        db.AdminRecoveryCodes.RemoveRange(await db.AdminRecoveryCodes.Where(r => r.AdminUserId == user.Id).ToListAsync(ct));
        var codes = Enumerable.Range(0, RecoveryCodeCount).Select(_ => RandomNumberGenerator.GetString(RecoveryAlphabet, RecoveryLength)).ToArray();
        db.AdminRecoveryCodes.AddRange(codes.Select(c => new AdminRecoveryCode { AdminUserId = user.Id, CodeHash = HashRecoveryCode(user.Id, c) }));
        return [.. codes.Select(c => string.Join('-', c.Chunk(4).Select(part => new string(part))))];
    }

    /// <summary>Turns it off and signs the admin out everywhere. The caller saves.</summary>
    public static async Task RemoveAsync(AppDbContext db, AdminUser user, CancellationToken ct)
    {
        user.MfaSecret = null;
        user.MfaEnabledAt = null;
        user.SecurityStamp = Guid.NewGuid();
        db.AdminRecoveryCodes.RemoveRange(await db.AdminRecoveryCodes.Where(r => r.AdminUserId == user.Id).ToListAsync(ct));
    }

    /// <summary>The 30-second step this code belongs to, one step early or late allowed; null if it's wrong.</summary>
    public static long? MatchStep(byte[] secret, string code, DateTimeOffset now) =>
        IsAppCode(code) && new Totp(secret).VerifyTotp(now.UtcDateTime, code, out var step, new VerificationWindow(previous: 1, future: 1)) ? step : null;

    private static bool IsAppCode(string code) => code.Length == 6 && code.All(char.IsAsciiDigit);

    private static string Normalize(string? input) =>
        input is null || input.Length > 64 ? "" : new string(input.Where(char.IsAsciiLetterOrDigit).ToArray()).ToUpperInvariant();

    private static string HashRecoveryCode(Guid userId, string code) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{userId}:{code}")));

    private byte[]? ReadSecret(AdminUser user)
    {
        if (user.MfaSecret is null) return null;
        try { return Convert.FromBase64String(Protector(user.Id).Unprotect(user.MfaSecret)); }
        catch (CryptographicException)
        {
            log.LogError("Can't read the two-step secret of admin {Admin}: the Data Protection keys it was saved with are missing. Recovery codes still work", user.Username);
            return null;
        }
    }
}

/// <summary>
/// Limits wrong codes per account, whatever address they come from. Only someone who already has the
/// password gets as far as trying a code.
/// </summary>
public sealed class MfaAttempts(TimeProvider time)
{
    public const int Max = 5;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    private readonly ConcurrentDictionary<Guid, (int Count, DateTimeOffset Start)> _tries = new();

    /// <summary>Counts a try before the code is checked, so tries sent all at once can't slip past. False = refuse.</summary>
    public bool TryStart(Guid userId)
    {
        var now = time.GetUtcNow();
        var allowed = false;
        _tries.AddOrUpdate(userId,
            _ => { allowed = true; return (1, now); },
            (_, t) =>
            {
                if (now - t.Start >= Window) { allowed = true; return (1, now); }
                allowed = t.Count < Max;
                return allowed ? (t.Count + 1, t.Start) : t;
            });
        return allowed;
    }

    /// <summary>A code worked: start counting afresh.</summary>
    public void Clear(Guid userId) => _tries.TryRemove(userId, out _);
}
