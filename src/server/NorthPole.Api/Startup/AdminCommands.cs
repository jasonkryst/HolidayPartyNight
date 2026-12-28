using Microsoft.EntityFrameworkCore;
using NorthPole.Api.Logging;
using NorthPole.Api.Security;
using NorthPole.Data;
using NorthPole.Data.Entities;

namespace NorthPole.Api.Startup;

/// <summary>
/// Commands for whoever runs the server, instead of starting it:
/// <c>docker compose exec app dotnet NorthPole.Api.dll reset-mfa USERNAME</c>
/// </summary>
public static class AdminCommands
{
    public const string ResetMfa = "reset-mfa";

    /// <summary>For a sole admin who lost their phone and recovery codes. Returns the exit code.</summary>
    public static async Task<int> ResetMfaAsync(string[] args, string connectionString)
    {
        if (args.Length != 2)
        {
            Console.Error.WriteLine($"Usage: {ResetMfa} USERNAME");
            return 2;
        }
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options);
        var username = PasswordService.NormalizeUsername(args[1]);
        if (await db.AdminUsers.FirstOrDefaultAsync(u => u.Username == username) is not { } user)
        {
            Console.Error.WriteLine("No admin with that username.");
            return 1;
        }
        await AdminMfa.RemoveAsync(db, user, default);
        // The running app's log isn't reachable from here, so write to Admin → Logs directly.
        db.Logs.Add(new LogRecord { Time = DateTimeOffset.UtcNow, Level = "Warning", Category = LogCategories.Audit, Message = $"Two-step sign-in for {user.Username} was reset from the server's command line" });
        await db.SaveChangesAsync();
        Console.WriteLine($"Two-step sign-in is off for {user.Username}. Sign in with the password, then turn it on again.");
        return 0;
    }
}
