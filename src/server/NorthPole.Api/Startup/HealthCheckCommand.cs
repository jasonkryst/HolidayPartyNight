using System.Text.Json;

namespace NorthPole.Api.Startup;

/// <summary>
/// The container's health check: <c>dotnet NorthPole.Api.dll healthcheck</c>.
/// The runtime image is chiseled (no shell, curl or wget), so the app checks itself.
/// It only ever calls its own port on the loopback address and takes no other input.
/// </summary>
public static class HealthCheckCommand
{
    public const string Name = "healthcheck";
    public const int DefaultPort = 8080;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    /// <summary>The port Kestrel listens on, from ASPNETCORE_HTTP_PORTS ("8080" or "8080;8081"); 8080 if unset or invalid.</summary>
    public static int PortFrom(string? httpPorts)
    {
        var first = httpPorts?.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return int.TryParse(first, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var port) && port is > 0 and <= 65535
            ? port : DefaultPort;
    }

    /// <summary>Healthy only for a 200 whose JSON body says <c>"status": "ok"</c>.</summary>
    public static bool IsHealthy(int statusCode, string? body)
    {
        if (statusCode != 200 || string.IsNullOrEmpty(body)) return false;
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("status", out var s)
                && s.ValueKind == JsonValueKind.String && s.GetString() == "ok";
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Returns the process exit code: 0 healthy, 1 not.</summary>
    public static async Task<int> RunAsync(int port, HttpMessageHandler? handler = null)
    {
        using var http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        http.Timeout = Timeout;
        try
        {
            using var res = await http.GetAsync(new Uri($"http://127.0.0.1:{port}/api/health"));
            var body = await res.Content.ReadAsStringAsync();
            if (IsHealthy((int)res.StatusCode, body)) return 0;
            Console.Error.WriteLine($"Unhealthy: HTTP {(int)res.StatusCode}");
            return 1;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            Console.Error.WriteLine($"Unhealthy: {e.GetType().Name}");
            return 1;
        }
    }

    /// <summary>
    /// A warning when TZ asks for a time zone the image can't load, which would quietly put the
    /// edition calendar on UTC. Null when all is well.
    /// </summary>
    public static string? TimeZoneProblem(string? tz, string localZoneId)
    {
        if (string.IsNullOrWhiteSpace(tz)) return null;
        var wanted = tz.Trim().TrimStart(':');
        if (wanted is "UTC" or "Etc/UTC" or "UCT" or "Zulu" or "Etc/Zulu" or "GMT" or "Etc/GMT") return null;
        // TZ comes from the operator's environment; only echo it when it looks like a zone name.
        var shown = System.Text.RegularExpressions.Regex.IsMatch(wanted, "^[A-Za-z0-9_+\\-/]{1,64}$", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromMilliseconds(50)) ? wanted : "(not a zone name)";
        return localZoneId is "UTC" or "Etc/UTC"
            ? $"TZ is \"{shown}\" but the server is on UTC: time zone data is missing from the image, so the edition calendar uses UTC."
            : null;
    }
}
