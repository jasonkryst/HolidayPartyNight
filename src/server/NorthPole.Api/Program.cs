using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using NorthPole.Api.Endpoints;
using NorthPole.Api.Logging;
using NorthPole.Api.Persistence;
using NorthPole.Api.Realtime;
using NorthPole.Api.Security;
using NorthPole.Api.Startup;
using NorthPole.Core.Abstractions;
using NorthPole.Core.Content;
using NorthPole.Core.Games;
using NorthPole.Core.Rooms;
using NorthPole.Data;

// The container health check (the chiseled image has no shell or curl): answer and exit before any setup.
if (args is [HealthCheckCommand.Name])
{
    Environment.ExitCode = await HealthCheckCommand.RunAsync(HealthCheckCommand.PortFrom(Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS")));
    return;
}

// The built client lands in wwwroot (Docker copies it there). In development it may not exist yet;
// make sure it does so static-file hosting doesn't refuse to start.
Directory.CreateDirectory(Path.Combine(Directory.GetCurrentDirectory(), "wwwroot"));

var builder = WebApplication.CreateBuilder(args);

// ---------------------------------------------------------------- logging
// Console: JSON lines in production (docker compose logs), one readable line per entry in development
// (see Logging:Console in appsettings). Warnings, errors and the app's own events are also stored in the
// database for Admin → Logs and export, kept per the retention setting (default: forever).
// Levels per category are tunable from env, e.g. Logging__LogLevel__NorthPole=Debug.
var logQueue = new LogQueue();
builder.Services.AddSingleton(logQueue);
builder.Logging.AddProvider(new StoredLogProvider(logQueue));
builder.Services.AddSingleton<LogRetentionStore>();
builder.Services.AddSingleton<LogWriter>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<LogWriter>());

// ---------------------------------------------------------------- configuration
builder.Services.Configure<PartyOptions>(builder.Configuration.GetSection("Party"));
builder.Services.Configure<AdminBootstrapOptions>(builder.Configuration.GetSection("Admin"));
builder.Services.Configure<AnalyticsOptions>(builder.Configuration.GetSection("Analytics"));
builder.Services.Configure<LegalOptions>(builder.Configuration.GetSection("Legal"));
var analyticsId = builder.Configuration.GetSection("Analytics").Get<AnalyticsOptions>()?.ValidMeasurementId;
if (!string.IsNullOrWhiteSpace(builder.Configuration["Analytics:GoogleMeasurementId"]) && analyticsId is null)
    Console.WriteLine("Analytics: GA_MEASUREMENT_ID doesn't look like a GA4 ID (G-XXXXXXX); analytics is off.");

var connectionString = WithoutGssProbe(builder.Configuration.GetConnectionString("Default")
    ?? "Host=localhost;Port=5432;Database=northpole;Username=northpole;Password=northpole");
if (args is [AdminCommands.ResetMfa, ..])
{
    Environment.ExitCode = await AdminCommands.ResetMfaAsync(args, connectionString);
    return;
}
builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connectionString));

/// <summary>
/// Npgsql tries GSS (Kerberos) encryption first by default, which loads libgssapi_krb5 (not in the
/// image, so it logs "Cannot load library") and costs a round trip per new connection. This app
/// authenticates with a password over the private network, so skip it unless the connection
/// string asks for a GSS mode itself.
/// </summary>
static string WithoutGssProbe(string connectionString)
{
    var csb = new Npgsql.NpgsqlConnectionStringBuilder(connectionString);
    if (connectionString.Contains("gss", StringComparison.OrdinalIgnoreCase)) return connectionString;
    csb.GssEncryptionMode = Npgsql.GssEncryptionMode.Disable;
    return csb.ConnectionString;
}

// ---------------------------------------------------------------- game engine
builder.Services.AddSingleton<IClock, SystemClock>();
builder.Services.AddSingleton(GameCatalog.CreateDefault());
builder.Services.AddSingleton<ContentCache>();
builder.Services.AddSingleton<IContentSource>(sp => sp.GetRequiredService<ContentCache>());
builder.Services.AddSingleton<GameSettingsStore>();
builder.Services.AddSingleton<EditionService>();
builder.Services.AddSingleton<GamePopularity>();
builder.Services.AddSingleton<IGameSettingsSource>(sp => sp.GetRequiredService<GameSettingsStore>());
builder.Services.AddSingleton<DbWriteQueue>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<DbWriteQueue>());
builder.Services.AddSingleton<GameRecorder>();
builder.Services.AddSingleton<IRoomObserver>(sp => new LoggingRoomObserver(sp.GetRequiredService<GameRecorder>(), sp.GetRequiredService<ILoggerFactory>()));
builder.Services.AddSingleton<RoomManager>();
builder.Services.AddSingleton<RoomSaver>();
builder.Services.AddSingleton<ConnectionRegistry>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<HubGuard>();
builder.Services.AddSingleton<RoomCodeGuard>();
builder.Services.AddHostedService<RoomTicker>();
builder.Services.AddSignalR(o =>
{
    o.MaximumReceiveMessageSize = 64 * 1024;
    o.KeepAliveInterval = TimeSpan.FromSeconds(10);
    o.ClientTimeoutInterval = TimeSpan.FromSeconds(30);
    o.AddFilter<HubLogging>();
});

// ---------------------------------------------------------------- security
builder.Services.AddSingleton<PasswordService>();
builder.Services.AddSingleton<MfaAttempts>();
builder.Services.AddSingleton<PasswordAttempts>();
builder.Services.AddSingleton<AdminDevices>();
builder.Services.AddScoped<AdminMfa>();
builder.Services.AddSingleton<HostPinService>();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.Cookie.Name = "northpole.admin";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Strict;
        o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        o.SlidingExpiration = true;
        o.Events.OnValidatePrincipal = AdminSession.ValidateAsync;
        // An API: answer 401/403 instead of redirecting to a login page.
        o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = 401; return Task.CompletedTask; };
        o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = 403; return Task.CompletedTask; };
    })
    .AddCookie(AdminSession.PendingScheme, o =>
    {
        o.Cookie.Name = "northpole.admin.pending";
        o.Cookie.Path = "/api/admin/login";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Strict;
        o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        o.ExpireTimeSpan = AdminSession.PendingFor;
        o.SlidingExpiration = false;
    });
builder.Services.AddAuthorization();
var keysPath = builder.Configuration["DataProtection:KeysPath"];
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("NorthPole");
// In Docker, keep keys on a volume so admin logins survive container restarts.
if (!string.IsNullOrWhiteSpace(keysPath)) dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));

// Sent on HTTPS only. The app sends it so every host has it, whatever proxy is in front; turn it off there, or
// browsers get two. No includeSubDomains: on a bare domain it would force HTTPS on the owner's other sites.
builder.Services.AddHsts(o => o.MaxAge = TimeSpan.FromDays(730));

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    void PerMinute(string policy, int limit) => o.AddPolicy(policy, c =>
        RateLimitPartition.GetFixedWindowLimiter(ClientAddress.Key(c), _ => new FixedWindowRateLimiterOptions { PermitLimit = limit, Window = TimeSpan.FromMinutes(1) }));
    // Sixteen phones and a TV or two can share one address, so each kind of request has its own budget.
    PerMinute("strict", 10);      // logins and room creation: slow brute force right down
    PerMinute("client-log", 30);  // phones reporting errors: enough for a bad moment, too few to flood the log
    PerMinute("records", 60);     // Hall of Fame and player records: database queries
    PerMinute("content", 300);    // themes and ticker items: public, and served from memory
    PerMinute("rooms", 300);      // the join page's checks; wrong codes have their own limit (RoomCodeGuard)
});

// Behind Nginx Proxy Manager: trust X-Forwarded-* so rate limits see real client IPs and HTTPS is detected.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    // Only believe X-Forwarded-* from the proxy's side of the network (Docker networks, the LAN,
    // loopback). Someone reaching the app port directly from the internet can't fake their IP
    // to slip past the rate limits.
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
    foreach (var net in new[] { "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "127.0.0.0/8", "100.64.0.0/10", "::1/128", "fc00::/7", "fe80::/10" })
        o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(net));
});

builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase);

var app = builder.Build();
app.Logger.LogInformation("Holiday Party Night {Version} starting ({Environment})", PublicEndpoints.AppVersion, app.Environment.EnvironmentName);
if (HealthCheckCommand.TimeZoneProblem(Environment.GetEnvironmentVariable("TZ"), TimeZoneInfo.Local.Id) is { } tzProblem)
    app.Logger.LogWarning("{Problem}", tzProblem);

app.UseForwardedHeaders();
app.UseLoggedExceptionHandler();
app.UseRequestLogging();
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.Use((ctx, next) => SecurityHeaders(ctx, next, analyticsId is not null));
await app.InitializeDatabaseAsync();

app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx =>
    {
        // Vite fingerprints /assets/*; cache them forever. Everything else revalidates, so a new
        // manifest or icon reaches installed apps on their next launch.
        if (ctx.Context.Request.Path.StartsWithSegments("/assets"))
            ctx.Context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        else
            ctx.Context.Response.Headers.CacheControl = "no-cache";
    },
});
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapPublicEndpoints();
app.MapAdminEndpoints();
app.MapClientLogEndpoints();
app.MapHub<GameHub>("/hub");
app.MapFallback("/api/{**rest}", () => Results.NotFound());
app.MapFallbackToFile("index.html");

app.Run();

/// <summary>Exposed for integration tests.</summary>
public partial class Program
{
    /// <summary>
    /// Browser hardening on every response. The CSP allows only this site's own scripts, styles,
    /// fonts and WebSocket; inline styles are allowed because React sets some style attributes.
    /// With Google Analytics configured, Google's tag script and its collection endpoints are allowed too.
    /// </summary>
    internal static Task SecurityHeaders(HttpContext ctx, Func<Task> next, bool analytics = false)
    {
        var h = ctx.Response.Headers;
        // Only host-name characters, so an odd Host header can't add CSP directives.
        var host = new string((ctx.Request.Host.Value ?? "").Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or ':' or '[' or ']').ToArray());
        h["X-Content-Type-Options"] = "nosniff";
        h["X-Frame-Options"] = "SAMEORIGIN";
        h["Referrer-Policy"] = "same-origin";
        h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=(), screen-wake-lock=(self)";
        h["Cross-Origin-Opener-Policy"] = "same-origin";
        // Google's documented GA4 CSP: the tag loads from googletagmanager.com and sends hits to
        // the (regional) google-analytics.com / analytics.google.com collectors.
        // WebSocket: encrypted (wss) on HTTPS pages; plain ws only when the page itself is plain HTTP
        // (local development, or the app port opened directly on the LAN). Behind the proxy, HTTPS is
        // detected from X-Forwarded-Proto, so production never allows unencrypted sockets.
        // nosemgrep: javascript.lang.security.detect-insecure-websocket.detect-insecure-websocket -- reviewed: ws only for plain-HTTP pages
        var socket = ctx.Request.IsHttps ? $"wss://{host}" : $"ws://{host}";
        var gaScript = analytics ? " https://*.googletagmanager.com" : "";
        var gaConnect = analytics ? " https://*.google-analytics.com https://*.analytics.google.com https://*.googletagmanager.com" : "";
        var gaImg = analytics ? " https://*.google-analytics.com https://*.googletagmanager.com" : "";
        h["Content-Security-Policy"] =
            $"default-src 'self'; script-src 'self'{gaScript}; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:{gaImg}; " +
            $"font-src 'self' data:; connect-src 'self' {socket}{gaConnect}; media-src 'self' blob: data:; " +
            "object-src 'none'; base-uri 'self'; form-action 'self'; frame-src 'self'; frame-ancestors 'self'; " +
            // The web-app manifest is our own file; the app runs no workers (no service worker yet, #63).
            "manifest-src 'self'; worker-src 'none'";
        return next();
    }
}
