namespace NorthPole.Api.Logging;

/// <summary>
/// POST /api/client-log: phones and TVs report crashes and connection problems here, so they show up
/// in the server log and Admin → Logs. Anonymous, rate-limited and size-capped. The client sends no
/// names or typed text: just the error, the page path and the kind of device.
/// </summary>
public static class ClientLogEndpoints
{
    public sealed record ClientLogRequest(string? Kind, string? Message, string? Stack, string? Page, string? Device, int? Seconds);

    private static readonly HashSet<string> Kinds = ["error", "rejection", "render", "connection", "reconnected"];

    public static void MapClientLogEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/client-log", (ClientLogRequest req, ILoggerFactory loggers) =>
        {
            var kind = req.Kind is { } k && Kinds.Contains(k) ? k : "error";
            var log = loggers.CreateLogger(LogCategories.Client);
            var message = LogSafe.Text(req.Message, 500) is { Length: > 0 } m ? m : "(no message)";
            var page = LogSafe.Text(req.Page, 120) is { Length: > 0 } pg ? pg : "?";
            var device = LogSafe.Text(req.Device, 40) is { Length: > 0 } d ? d : "?";
            var stack = LogSafe.Text(req.Stack, 1500);
            switch (kind)
            {
                case "reconnected":
                    log.LogInformation("{Device} on {Page} reconnected after {Seconds}s offline", device, page, req.Seconds ?? 0);
                    break;
                case "connection":
                    log.LogWarning("{Device} on {Page} lost its connection: {Message}", device, page, message);
                    break;
                default:
                    var what = kind switch { "render" => "a screen crash", "rejection" => "an unhandled async error", _ => "an error" };
                    log.LogWarning("{Device} on {Page} hit {What}: {Message} {Stack}", device, page, what, message, stack);
                    break;
            }
            return Results.NoContent();
        }).RequireRateLimiting("client-log").DisableAntiforgery();
    }
}
