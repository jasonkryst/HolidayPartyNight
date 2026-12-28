using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using NorthPole.Api.Logging;
using NorthPole.Api.Security;
using NorthPole.Data;
using NorthPole.Data.Entities;

namespace NorthPole.Api.Endpoints;

/// <summary>Two-step sign-in: the code step of a login, and turning it on or off for your own account.</summary>
public static class MfaEndpoints
{
    public sealed record CodeRequest(string? Code);
    public sealed record PasswordRequest(string? Password);
    public sealed record PasswordAndCodeRequest(string? Password, string? Code);

    /// <summary>The second step of a login. Needs the short-lived cookie a correct password gives.</summary>
    public static async Task<IResult> LoginCode(CodeRequest req, HttpContext http, AppDbContext db, AdminMfa mfa, ILoggerFactory loggers, CancellationToken ct)
    {
        var audit = loggers.CreateLogger(LogCategories.Audit);
        var ip = http.Connection.RemoteIpAddress?.ToString();
        if (await AdminSession.PendingAsync(http, db, ct) is not { } user)
            return Results.Json(new { error = "That took too long. Enter your password again." }, statusCode: StatusCodes.Status410Gone);
        var result = await mfa.UseCodeAsync(user, req.Code, ct);
        if (Refusal(result, StatusCodes.Status401Unauthorized) is { } refusal)
        {
            audit.LogWarning("Failed admin login for {Admin} (two-step code: {Result}) from {Ip}", user.Username, result, ip);
            return refusal;
        }
        if (result == MfaResult.RecoveryCode) audit.LogWarning("Admin {Admin} used a recovery code from {Ip}", user.Username, ip);
        return await AdminSession.CompleteLoginAsync(http, db, user, audit, ct);
    }

    public static void MapMfaEndpoints(this RouteGroupBuilder admin)
    {
        admin.MapGet("/mfa", async (ClaimsPrincipal me, AppDbContext db, CancellationToken ct) =>
        {
            var user = await Me(me, db, ct);
            return Results.Ok(new { enabled = user.MfaEnabledAt is not null, recoveryCodesLeft = await db.AdminRecoveryCodes.CountAsync(r => r.AdminUserId == user.Id, ct) });
        });

        var change = admin.MapGroup("/mfa").RequireRateLimiting("strict");

        change.MapPost("/setup", async (PasswordRequest req, ClaimsPrincipal me, AppDbContext db, AdminMfa mfa, PasswordService passwords, CancellationToken ct) =>
        {
            var user = await Me(me, db, ct);
            if (user.MfaEnabledAt is not null) return Bad("Two-step sign-in is already on.");
            if (!passwords.Verify(user.PasswordHash, req.Password ?? "")) return Bad("Wrong password.");
            var (secret, uri) = mfa.StartSetup(user);
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { secret, uri });
        });

        change.MapPost("/confirm", async (CodeRequest req, HttpContext http, ClaimsPrincipal me, AppDbContext db, AdminMfa mfa, ILoggerFactory loggers, CancellationToken ct) =>
        {
            var user = await Me(me, db, ct);
            if (user.MfaEnabledAt is not null || user.MfaSecret is null) return Bad("Start setting up two-step sign-in first.");
            if (Refusal(await mfa.UseCodeAsync(user, req.Code, ct), StatusCodes.Status400BadRequest) is { } refusal) return refusal;
            user.MfaEnabledAt = DateTimeOffset.UtcNow;
            user.SecurityStamp = Guid.NewGuid(); // sessions that never passed the second step end here
            var recoveryCodes = await mfa.ReplaceRecoveryCodesAsync(user, ct);
            await db.SaveChangesAsync(ct);
            await AdminSession.SignInAsync(http, user);
            Audit(loggers).LogInformation("Admin {Admin} turned on two-step sign-in", user.Username);
            return Results.Ok(new { recoveryCodes });
        });

        change.MapPost("/recovery-codes", async (PasswordAndCodeRequest req, ClaimsPrincipal me, AppDbContext db, AdminMfa mfa, PasswordService passwords, ILoggerFactory loggers, CancellationToken ct) =>
        {
            var user = await Me(me, db, ct);
            if (await RefusalFor(user, req, mfa, passwords, ct) is { } refusal) return refusal;
            var recoveryCodes = await mfa.ReplaceRecoveryCodesAsync(user, ct);
            await db.SaveChangesAsync(ct);
            Audit(loggers).LogInformation("Admin {Admin} made new recovery codes", user.Username);
            return Results.Ok(new { recoveryCodes });
        });

        change.MapPost("/disable", async (PasswordAndCodeRequest req, HttpContext http, ClaimsPrincipal me, AppDbContext db, AdminMfa mfa, PasswordService passwords, ILoggerFactory loggers, CancellationToken ct) =>
        {
            var user = await Me(me, db, ct);
            if (await RefusalFor(user, req, mfa, passwords, ct) is { } refusal) return refusal;
            await AdminMfa.RemoveAsync(db, user, ct);
            await db.SaveChangesAsync(ct);
            await AdminSession.SignInAsync(http, user);
            Audit(loggers).LogWarning("Admin {Admin} turned off two-step sign-in", user.Username);
            return Results.NoContent();
        });

        // For an admin who lost their phone and recovery codes. Your own needs your password and a code (above).
        admin.MapDelete("/users/{id:guid}/mfa", async (Guid id, ClaimsPrincipal me, AppDbContext db, ILoggerFactory loggers, CancellationToken ct) =>
        {
            var self = await Me(me, db, ct);
            if (self.Id == id) return Bad("Turn off your own two-step sign-in below the list, with your password and a code.");
            if (await db.AdminUsers.FirstOrDefaultAsync(u => u.Id == id, ct) is not { } user) return Results.NotFound();
            await AdminMfa.RemoveAsync(db, user, ct);
            await db.SaveChangesAsync(ct);
            Audit(loggers).LogWarning("Admin {Admin} reset two-step sign-in for {Target}", self.Username, user.Username);
            return Results.NoContent();
        });
    }

    private static async Task<IResult?> RefusalFor(AdminUser user, PasswordAndCodeRequest req, AdminMfa mfa, PasswordService passwords, CancellationToken ct)
    {
        if (user.MfaEnabledAt is null) return Bad("Two-step sign-in is off.");
        // The password first, so a typo in it doesn't use up the code.
        if (!passwords.Verify(user.PasswordHash, req.Password ?? "")) return Bad("Wrong password.");
        return Refusal(await mfa.UseCodeAsync(user, req.Code, ct), StatusCodes.Status400BadRequest);
    }

    private static IResult? Refusal(MfaResult result, int wrongStatus) => result switch
    {
        MfaResult.AppCode or MfaResult.RecoveryCode => null,
        MfaResult.TooManyTries => Results.Json(new { error = "Too many tries. Wait 15 minutes and try again." }, statusCode: StatusCodes.Status429TooManyRequests),
        MfaResult.SecretUnreadable => Results.Json(new { error = "This server can't check app codes right now. Use a recovery code." }, statusCode: wrongStatus),
        _ => Results.Json(new { error = "That code didn't work. Each code works once: wait for the next one." }, statusCode: wrongStatus),
    };

    private static Task<AdminUser> Me(ClaimsPrincipal me, AppDbContext db, CancellationToken ct)
    {
        var id = Guid.Parse(me.FindFirstValue(ClaimTypes.NameIdentifier)!);
        return db.AdminUsers.FirstAsync(u => u.Id == id, ct);
    }

    private static IResult Bad(string error) => Results.BadRequest(new { error });
    private static ILogger Audit(ILoggerFactory loggers) => loggers.CreateLogger(LogCategories.Audit);
}
