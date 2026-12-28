using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using NorthPole.Data;
using NorthPole.Data.Entities;

namespace NorthPole.Api.Security;

/// <summary>
/// The admin sign-in cookie. It carries the account's security stamp, and every request checks that
/// against the database, so removing an admin or changing the stamp ends their sessions at once.
/// </summary>
public static class AdminSession
{
    /// <summary>
    /// The state between a correct password and the two-step code. A separate cookie with its own encryption
    /// purpose, so it can never pass for the admin cookie.
    /// </summary>
    public const string PendingScheme = "AdminPending";
    public static readonly TimeSpan PendingFor = TimeSpan.FromMinutes(5);
    private const string StampClaim = "stamp";

    public static Task SignInAsync(HttpContext http, AdminUser user)
    {
        http.RequestServices.GetRequiredService<AdminDevices>().Remember(http, user.Id);
        return http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, Principal(user, CookieAuthenticationDefaults.AuthenticationScheme),
            new AuthenticationProperties { IsPersistent = true, ExpiresUtc = DateTimeOffset.UtcNow.AddDays(14) });
    }

    public static Task StartPendingAsync(HttpContext http, AdminUser user) =>
        http.SignInAsync(PendingScheme, Principal(user, PendingScheme));

    /// <summary>Who has given the right password and still owes a code, or null (also when their account has changed since).</summary>
    public static async Task<AdminUser?> PendingAsync(HttpContext http, AppDbContext db, CancellationToken ct)
    {
        var principal = (await http.AuthenticateAsync(PendingScheme)).Principal;
        return Read(principal) is { } who
            ? await db.AdminUsers.FirstOrDefaultAsync(u => u.Id == who.Id && u.SecurityStamp == who.Stamp && u.MfaEnabledAt != null, ct)
            : null;
    }

    /// <summary>Every step passed: records the login and gives the admin cookie.</summary>
    public static async Task<IResult> CompleteLoginAsync(HttpContext http, AppDbContext db, AdminUser user, ILogger audit, CancellationToken ct)
    {
        audit.LogInformation("Admin {Admin} logged in from {Ip}", user.Username, http.Connection.RemoteIpAddress?.ToString());
        user.LastLoginAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        await http.SignOutAsync(PendingScheme);
        await SignInAsync(http, user);
        return Results.Ok(new { username = user.Username });
    }

    private static ClaimsPrincipal Principal(AdminUser user, string scheme)
    {
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new Claim(ClaimTypes.Name, user.Username),
                new Claim(ClaimTypes.Role, "admin"),
                new Claim(StampClaim, user.SecurityStamp.ToString()),
            ],
            scheme);
        return new ClaimsPrincipal(identity);
    }

    private static (Guid Id, Guid Stamp)? Read(ClaimsPrincipal? principal) =>
        Guid.TryParse(principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) && Guid.TryParse(principal?.FindFirstValue(StampClaim), out var stamp)
            ? (id, stamp) : null;

    /// <summary>
    /// Refuses a cookie whose admin is gone or whose stamp is old (or missing: cookies from before stamps).
    /// The cookie isn't deleted: a slow request still carrying the old one would wipe the new one that a
    /// password change just issued.
    /// </summary>
    public static async Task ValidateAsync(CookieValidatePrincipalContext ctx)
    {
        if (Read(ctx.Principal) is { } who)
        {
            var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
            if (await db.AdminUsers.AnyAsync(u => u.Id == who.Id && u.SecurityStamp == who.Stamp, ctx.HttpContext.RequestAborted)) return;
        }
        ctx.RejectPrincipal();
    }
}
