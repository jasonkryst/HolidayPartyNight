using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;

namespace NorthPole.Api.Logging;

/// <summary>HTTP logging that stays quiet when things are fine, and an exception handler that never leaks details.</summary>
public static class RequestLogging
{
    /// <summary>Requests slower than this are logged as warnings.</summary>
    public static readonly TimeSpan Slow = TimeSpan.FromSeconds(2);

    /// <summary>
    /// One line per request: errors (5xx) as errors, slow requests as warnings, refused ones
    /// (401/403/429) as information with the client IP, everything else at Debug.
    /// The realtime hub is skipped: its long-lived connection is logged by the hub filter instead.
    /// </summary>
    public static IApplicationBuilder UseRequestLogging(this IApplicationBuilder app)
    {
        var log = app.ApplicationServices.GetRequiredService<ILoggerFactory>().CreateLogger(LogCategories.Http);
        return app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Path.StartsWithSegments("/hub")) { await next(); return; }
            var started = Stopwatch.GetTimestamp();
            await next();
            var elapsed = Stopwatch.GetElapsedTime(started);
            var status = ctx.Response.StatusCode;
            var method = LogSafe.Text(ctx.Request.Method, 10);
            var path = LogSafe.Text(ctx.Request.Path.Value);
            var ms = (int)elapsed.TotalMilliseconds;
            if (status >= 500)
                log.LogError("{Method} {Path} → {Status} in {Ms} ms", method, path, status, ms);
            else if (elapsed > Slow)
                log.LogWarning("Slow request: {Method} {Path} → {Status} in {Ms} ms", method, path, status, ms);
            // (/api/admin/me answering 401 is just the admin page asking "am I signed in?")
            else if (status is 401 or 403 or 429 && !(status == 401 && ctx.Request.Path.StartsWithSegments("/api/admin/me")))
                log.LogInformation("{Method} {Path} → {Status} from {Ip}", method, path, status, ctx.Connection.RemoteIpAddress?.ToString());
            else if (log.IsEnabled(LogLevel.Debug) && !ctx.Request.Path.StartsWithSegments("/api/health"))
                log.LogDebug("{Method} {Path} → {Status} in {Ms} ms", method, path, status, ms);
        });
    }

    /// <summary>
    /// Unhandled exceptions: logged with the full stack and a trace id; the browser only gets
    /// { error, traceId }, so an admin can find the matching log line without exposing internals.
    /// </summary>
    public static IApplicationBuilder UseLoggedExceptionHandler(this IApplicationBuilder app)
    {
        var log = app.ApplicationServices.GetRequiredService<ILoggerFactory>().CreateLogger(LogCategories.Http);
        return app.UseExceptionHandler(errors => errors.Run(async ctx =>
        {
            var feature = ctx.Features.Get<IExceptionHandlerPathFeature>();
            var traceId = Activity.Current?.TraceId.ToString() ?? ctx.TraceIdentifier;
            // A malformed request (bad JSON, wrong types) is the caller's mistake, not a server error.
            if (feature?.Error is BadHttpRequestException bad)
            {
                log.LogWarning("Bad request on {Method} {Path}: {Reason}", LogSafe.Text(ctx.Request.Method, 10), LogSafe.Text(feature.Path), LogSafe.Text(bad.Message, 300));
                ctx.Response.StatusCode = bad.StatusCode;
                await ctx.Response.WriteAsJsonAsync(new { error = "That request didn't make sense to the server.", traceId });
                return;
            }
            log.LogError(feature?.Error, "Unhandled exception on {Method} {Path} (trace {TraceId})", LogSafe.Text(ctx.Request.Method, 10), LogSafe.Text(feature?.Path), traceId);
            ctx.Response.StatusCode = StatusCodes.Status500InternalServerError;
            await ctx.Response.WriteAsJsonAsync(new { error = "Something went wrong on the server.", traceId });
        }));
    }
}
