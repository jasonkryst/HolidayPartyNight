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
    private const string StampClaim = "stamp";

    public static Task SignInAsync(HttpContext http, AdminUser user)
    {
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new Claim(ClaimTypes.Name, user.Username),
                new Claim(ClaimTypes.Role, "admin"),
                new Claim(StampClaim, user.SecurityStamp.ToString()),
            ],
            CookieAuthenticationDefaults.AuthenticationScheme);
        return http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity),
            new AuthenticationProperties { IsPersistent = true, ExpiresUtc = DateTimeOffset.UtcNow.AddDays(14) });
    }

    /// <summary>
    /// Refuses a cookie whose admin is gone or whose stamp is old (or missing: cookies from before stamps).
    /// The cookie isn't deleted: a slow request still carrying the old one would wipe the new one that a
    /// password change just issued.
    /// </summary>
    public static async Task ValidateAsync(CookieValidatePrincipalContext ctx)
    {
        if (Guid.TryParse(ctx.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            && Guid.TryParse(ctx.Principal?.FindFirstValue(StampClaim), out var stamp))
        {
            var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
            if (await db.AdminUsers.AnyAsync(u => u.Id == id && u.SecurityStamp == stamp, ctx.HttpContext.RequestAborted)) return;
        }
        ctx.RejectPrincipal();
    }
}
