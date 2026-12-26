using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NorthPole.Data;
using NorthPole.Data.Entities;

namespace NorthPole.Api.Logging;

/// <summary>Admin → Logs: browse, filter and export stored logs, and set how long they're kept.</summary>
public static class LogEndpoints
{
    public sealed record RetentionRequest(int? Days, int? MaxEntries);

    public static void MapLogEndpoints(this RouteGroupBuilder admin)
    {
        // Newest first, a page at a time: pass the last id you got as "before" for the next page.
        admin.MapGet("/logs", async (string? level, string? category, string? q, DateTimeOffset? from, DateTimeOffset? to, long? before, int? take, AppDbContext db, CancellationToken ct) =>
        {
            var size = Math.Clamp(take ?? 200, 1, 500);
            var query = Filter(db.Logs.AsNoTracking(), level, category, q, from, to);
            if (before is { } b) query = query.Where(l => l.Id < b);
            var entries = await query.OrderByDescending(l => l.Id).Take(size + 1).ToListAsync(ct);
            var more = entries.Count > size;
            if (more) entries.RemoveAt(size);
            return Results.Ok(new { entries, more });
        });

        admin.MapGet("/logs/summary", async (AppDbContext db, LogRetentionStore retention, CancellationToken ct) =>
        {
            // An exact count scans the whole table, which gets slow once logs are kept for years:
            // use Postgres's own estimate for big tables and count exactly only while it's small.
            var estimate = await db.Database.SqlQueryRaw<long>("SELECT GREATEST(reltuples, 0)::bigint AS \"Value\" FROM pg_class WHERE relname = 'logs'").SingleOrDefaultAsync(ct);
            var exact = estimate < 200_000;
            var count = exact ? await db.Logs.LongCountAsync(ct) : estimate;
            var oldest = await db.Logs.OrderBy(l => l.Id).Select(l => (DateTimeOffset?)l.Time).FirstOrDefaultAsync(ct);
            var bytes = await db.Database.SqlQueryRaw<long>("SELECT pg_total_relation_size('logs') AS \"Value\"").SingleAsync(ct);
            return Results.Ok(new { count, exact, oldest, bytes, dropped = LogQueue.Dropped, retention = retention.Current });
        });

        admin.MapPut("/logs/retention", async (RetentionRequest req, LogRetentionStore retention, LogWriter writer, CancellationToken ct) =>
        {
            var value = new LogRetention(req.Days ?? 0, req.MaxEntries ?? 0);
            if (value.Validate() is { } error) return Results.BadRequest(new { error });
            await retention.SetAsync(value, ct);
            writer.CleanupSoon();
            return Results.Ok(value);
        });

        // Download the logs matching the current filters, oldest first, streamed so any size works.
        admin.MapGet("/logs/export", async (string? format, string? level, string? category, string? q, DateTimeOffset? from, DateTimeOffset? to,
            AppDbContext db, HttpContext http, ILoggerFactory loggers, CancellationToken ct) =>
        {
            var csv = !string.Equals(format, "jsonl", StringComparison.OrdinalIgnoreCase);
            var who = LogSafe.Text(http.User.FindFirstValue(ClaimTypes.Name), 60);
            static string Or(string s, string fallback) => s.Length > 0 ? s : fallback;
            loggers.CreateLogger(LogCategories.Audit).LogInformation("Admin {Admin} exported logs as {Format} (level: {Level}, category: {Category}, search: {Search}, dates: {From} to {To})",
                who, csv ? "CSV" : "JSON Lines", Or(LogSafe.Text(level, 16), "all"), Or(LogSafe.Text(category, 32), "all"), Or(LogSafe.Text(q, 80), "none"),
                from?.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture) ?? "start", to?.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture) ?? "now");

            var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);
            http.Response.ContentType = csv ? "text/csv; charset=utf-8" : "application/x-ndjson; charset=utf-8";
            http.Response.Headers.ContentDisposition = $"attachment; filename=\"party-logs-{stamp}.{(csv ? "csv" : "jsonl")}\"";
            http.Response.Headers.CacheControl = "no-store";

            await using var writer = new StreamWriter(http.Response.Body, new UTF8Encoding(false), 64 * 1024);
            if (csv) await writer.WriteLineAsync("time_utc,level,category,message,exception");
            var rows = Filter(db.Logs.AsNoTracking(), level, category, q, from, to).OrderBy(l => l.Id).AsAsyncEnumerable();
            await foreach (var l in rows.WithCancellation(ct))
            {
                await writer.WriteLineAsync(csv
                    ? string.Join(',', l.Time.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture), Cell(l.Level), Cell(l.Category), Cell(l.Message), Cell(l.Exception))
                    : JsonSerializer.Serialize(new { time = l.Time, level = l.Level, category = l.Category, message = l.Message, exception = l.Exception }));
            }
            await writer.FlushAsync(ct);
            return Results.Empty;
        });
    }

    private static IQueryable<LogRecord> Filter(IQueryable<LogRecord> query, string? level, string? category, string? q, DateTimeOffset? from, DateTimeOffset? to)
    {
        if (level is "Error") query = query.Where(l => l.Level == "Error" || l.Level == "Critical");
        else if (level is "Warning") query = query.Where(l => l.Level == "Warning" || l.Level == "Error" || l.Level == "Critical");
        if (!string.IsNullOrWhiteSpace(category)) query = query.Where(l => l.Category == category);
        if (from is { } f) query = query.Where(l => l.Time >= f.ToUniversalTime());
        if (to is { } t) query = query.Where(l => l.Time < t.ToUniversalTime());
        if (!string.IsNullOrWhiteSpace(q))
        {
            // Match the text literally: % and _ typed in the search box aren't wildcards.
            var like = "%" + q.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            query = query.Where(l => EF.Functions.ILike(l.Message, like, "\\") || (l.Exception != null && EF.Functions.ILike(l.Exception, like, "\\")));
        }
        return query;
    }

    /// <summary>
    /// One CSV cell: quoted, quotes doubled, and a leading = + - @ (or tab/CR) neutralised with a ' so a
    /// spreadsheet never runs a logged value as a formula (CSV injection).
    /// </summary>
    internal static string Cell(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if (value[0] is '=' or '+' or '-' or '@' or '\t' or '\r') value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
