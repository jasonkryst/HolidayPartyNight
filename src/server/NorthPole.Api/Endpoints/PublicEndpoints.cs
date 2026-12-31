using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NorthPole.Api.Security;
using NorthPole.Core.Games;
using NorthPole.Core.Players;
using NorthPole.Core.Rooms;
using NorthPole.Data;

namespace NorthPole.Api.Endpoints;

public static class PublicEndpoints
{
    public sealed record CreateRoomRequest(string? Pin);

    /// <summary>The running version: the release number, or 1.2.3-ci.N+sha for CI builds (build metadata trimmed to a short sha).</summary>
    public static readonly string AppVersion = ReadVersion();

    private static string ReadVersion()
    {
        var v = typeof(PublicEndpoints).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "0.0.0";
        var plus = v.IndexOf('+');
        return plus >= 0 && v.Length > plus + 8 ? v[..(plus + 8)] : v;
    }

    /// <summary>A past party's occasion for display; null for the everyday default or one that no longer exists.</summary>
    private static string? OccasionLabel(string edition, string? occasion) =>
        NorthPole.Core.Editions.EditionCatalog.Shared.Find(edition)?.Occasions.Skip(1).FirstOrDefault(o => o.Id == occasion) is { } o ? $"{o.Emoji} {o.Label}" : null;

    public static void MapPublicEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/health", () => Results.Ok(new { status = "ok", version = AppVersion }));

        // Google Analytics measurement ID (from the GA_MEASUREMENT_ID env var), or null when it's off.
        api.MapGet("/analytics", (Microsoft.Extensions.Options.IOptions<NorthPole.Api.Startup.AnalyticsOptions> o) =>
            Results.Ok(new { googleMeasurementId = o.Value.ValidMeasurementId }));

        // What the Privacy Policy and Terms pages need, read from the live settings so they always match
        // what this deployment actually does (analytics on or off, how long logs are kept).
        api.MapGet("/legal", (Microsoft.Extensions.Options.IOptions<NorthPole.Api.Startup.LegalOptions> legal,
            Microsoft.Extensions.Options.IOptions<NorthPole.Api.Startup.AnalyticsOptions> analytics, NorthPole.Api.Logging.LogRetentionStore logs) =>
        {
            var l = legal.Value;
            var r = logs.Current;
            return Results.Ok(new
            {
                operatorName = l.ValidOperatorName,
                contact = l.ValidContact,
                jurisdiction = l.ValidJurisdiction,
                analytics = analytics.Value.ValidMeasurementId is not null,
                logRetentionDays = r.Days,
                logMaxEntries = r.MaxEntries,
                partyIdleHours = (int)RoomManager.IdleTimeout.TotalHours,
            });
        });

        api.MapGet("/config", (RoomManager rooms, HostPinService pin, NorthPole.Api.Persistence.EditionService editions) =>
        {
            // Today's edition, for the home page's look and words (each party then has its own).
            var edition = editions.Decide().Edition;
            return Results.Ok(new
            {
                hostPinRequired = pin.IsRequired,
                version = AppVersion,
                maxPlayers = Room.MaxPlayers,
                maxNameLength = Room.MaxNameLength,
                avatars = edition.Avatars,
                // Art for every edition's avatars: old games (Hall of Fame, stats) keep theirs.
                avatarArt = editions.Catalog.AllAvatarArt.Values,
                games = rooms.Catalog.All.Select(edition.Skin),
                edition = edition.ClientView(),
            });
        });

        // An edition's words, avatars and quick notes (phones and the TV fetch their party's edition once).
        api.MapGet("/editions/{id}", (string id, HttpContext http) =>
        {
            if (NorthPole.Core.Editions.EditionCatalog.Shared.Find(id) is not { } e) return Results.NotFound();
            http.Response.Headers.CacheControl = "public, max-age=300";
            return Results.Ok(e.ClientView());
        }).RequireRateLimiting("content");

        // How often each game has been played here, for the host's "most popular" sort. Counts only.
        api.MapGet("/game-popularity", async (NorthPole.Api.Persistence.GamePopularity popularity, CancellationToken ct) =>
            Results.Ok(await popularity.GetAsync(ct))).RequireRateLimiting("records");

        // Facts for the TV's news ticker (admin-editable, falls back to the built-in set), for the party's edition.
        api.MapGet("/ticker-facts", (string? edition, NorthPole.Api.Persistence.ContentCache cache) =>
        {
            var ed = NorthPole.Core.Editions.EditionCatalog.Shared.Get(edition).Id;
            var items = cache.GetItems(GameCatalog.TickerFacts.Id).Where(i => i.In(ed)).ToList();
            if (items.Count == 0) items = NorthPole.Core.Content.SeedContent.For(GameCatalog.TickerFacts.Id).Where(i => i.In(ed)).ToList();
            return Results.Ok(items.Select(i => i.Prompt).OrderBy(_ => Random.Shared.Next()).Take(40));
        }).RequireRateLimiting("content");

        // "On the scene" interviews for the ticker: quote, who said it, and where they're from.
        api.MapGet("/ticker-interviews", (string? edition, NorthPole.Api.Persistence.ContentCache cache) =>
        {
            var ed = NorthPole.Core.Editions.EditionCatalog.Shared.Get(edition).Id;
            var items = cache.GetItems(GameCatalog.TickerInterviews.Id).Where(i => i.In(ed)).ToList();
            if (items.Count == 0) items = NorthPole.Core.Content.SeedContent.For(GameCatalog.TickerInterviews.Id).Where(i => i.In(ed)).ToList();
            return Results.Ok(items
                .Where(i => !string.IsNullOrWhiteSpace(i.Answer))
                .Select(i => new { quote = i.Prompt, who = i.Answer, from = i.Note })
                .OrderBy(_ => Random.Shared.Next()).Take(40));
        }).RequireRateLimiting("content");

        api.MapPost("/rooms", (CreateRoomRequest req, RoomManager rooms, HostPinService pin, NorthPole.Api.Persistence.EditionService editions, ILoggerFactory loggers, HttpContext http) =>
        {
            var log = loggers.CreateLogger(NorthPole.Api.Logging.LogCategories.Games);
            if (!pin.Check(req.Pin))
            {
                log.LogWarning("Wrong host PIN from {Ip}", http.Connection.RemoteIpAddress?.ToString());
                return Results.Json(new { error = "That's not the right host PIN." }, statusCode: 403);
            }
            var room = editions.CreateRoom(rooms);
            log.LogInformation("Room {Room} created ({Edition}); {Open} parties open", room.Code, room.Edition.Id, rooms.Rooms.Count());
            return Results.Ok(new { code = room.Code, hostToken = room.HostToken });
        }).RequireRateLimiting("strict");

        api.MapGet("/rooms/{code}", (string code, RoomManager rooms, RoomCodeGuard guard, HttpContext http) =>
        {
            var client = ClientAddress.Key(http);
            if (!guard.TryLookup(client)) return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            var room = rooms.Find(code);
            if (room is null) return Results.NotFound(new { error = "No party with that code. Check the TV!" });
            guard.WasRight(client);
            var players = room.Players;
            return Results.Ok(new
            {
                code = room.Code,
                stage = room.Stage.ToString().ToLowerInvariant(),
                playerCount = players.Count,
                maxPlayers = Room.MaxPlayers,
                full = players.Count >= Room.MaxPlayers,
                takenAvatars = room.TakenAvatars(),
                edition = room.Edition.ClientView(),
            });
        }).RequireRateLimiting("rooms");

        // Public "Hall of Fame": recent finished games and best single-game scores. Names only.
        api.MapGet("/hall-of-fame", async (string? edition, AppDbContext db, CancellationToken ct) =>
        {
            // ?edition=<id> narrows every list to that edition's parties; only known edition ids filter.
            var only = NorthPole.Core.Editions.EditionCatalog.Shared.Find(edition)?.Id;
            // A no-losers party (#247) never enters the Hall of Fame: it has no winner, and its scores were never shown.
            var finished = db.Games.AsNoTracking().Where(g => g.Status == "finished" && g.Ending != "everyone" && (only == null || g.Edition == only));
            var recent = await finished
                .OrderByDescending(g => g.EndedAt)
                .Take(12)
                .Select(g => new
                {
                    id = g.Id,
                    roomCode = g.RoomCode,
                    endedAt = g.EndedAt,
                    g.Edition,
                    g.Occasion,
                    playlist = g.Playlist,
                    players = g.Players.OrderBy(p => p.Rank).ThenByDescending(p => p.Score).Select(p => new { p.Name, p.Avatar, p.Score, p.Rank }),
                })
                .ToListAsync(ct);
            var best = await db.GamePlayers.AsNoTracking()
                .Where(p => p.Avatar != NorthPole.Api.Persistence.PlayerErasure.Avatar)
                .Join(finished, p => p.GameId, g => g.Id, (p, g) => new { p.Name, p.Avatar, p.Score, g.EndedAt })
                .OrderByDescending(x => x.Score)
                .Take(10)
                .ToListAsync(ct);
            var champions = await db.GamePlayers.AsNoTracking()
                .Where(p => p.Rank == 1 && p.Avatar != NorthPole.Api.Persistence.PlayerErasure.Avatar && (only == null || finished.Any(g => g.Id == p.GameId)))
                .GroupBy(p => p.Name)
                .Select(g => new { name = g.Key, wins = g.Count() })
                .OrderByDescending(x => x.wins)
                .Take(10)
                .ToListAsync(ct);
            // Legends: the same phone across parties (players who opted into a device profile).
            var profiled = await db.GamePlayers.AsNoTracking()
                .Where(p => p.ProfileId != null)
                .Join(finished, p => p.GameId, g => g.Id, (p, g) => new { p.ProfileId, p.Name, p.Avatar, p.Score, p.Rank, g.EndedAt })
                .ToListAsync(ct);
            var legends = profiled
                .GroupBy(x => x.ProfileId)
                .Select(g =>
                {
                    var latest = g.OrderByDescending(x => x.EndedAt).First();
                    return new { name = latest.Name, avatar = latest.Avatar, parties = g.Count(), wins = g.Count(x => x.Rank == 1), points = g.Sum(x => x.Score) };
                })
                .Where(x => x.parties >= 1)
                .OrderByDescending(x => x.wins).ThenByDescending(x => x.points)
                .Take(10)
                .ToList();
            // Which editions have parties (for the filter chips), whatever the filter.
            var counts = await db.Games.AsNoTracking()
                .Where(g => g.Status == "finished")
                .GroupBy(g => g.Edition)
                .Select(g => new { id = g.Key, parties = g.Count() })
                .ToListAsync(ct);
            var editions = counts
                .Select(c => (c, e: NorthPole.Core.Editions.EditionCatalog.Shared.Find(c.id)))
                .Where(x => x.e is not null)
                .Select(x => new { id = x.e!.Id, name = x.e.Label, emoji = x.e.Emoji, x.c.parties })
                .OrderByDescending(x => x.parties)
                .ToList();
            var parties = recent.Select(g => new { g.id, g.roomCode, g.endedAt, g.playlist, g.players, occasion = OccasionLabel(g.Edition, g.Occasion) });
            return Results.Ok(new { recent = parties, best, champions, legends, editions, edition = only });
        }).RequireRateLimiting("records");

        // One phone's record across every finished party. The id is a random value only that phone knows, and it's
        // the only key to the record: it comes in a header because web addresses end up in proxy logs.
        api.MapGet("/stats/me", async ([FromHeader(Name = "X-Profile-Id")] string? profile, AppDbContext db, GameCatalog catalog, HttpContext http, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            if (!Guid.TryParseExact(profile, "D", out var id)) return Results.BadRequest(new { error = "No player record was asked for." });
            return Results.Ok(await NorthPole.Api.Persistence.PlayerRecord.LoadAsync(db, id, catalog, ct));
        }).RequireRateLimiting("records");

        // "Delete my record". Knowing the id is the permission, as for reading. The custom header also means no other site can send this.
        api.MapDelete("/stats/me", async ([FromHeader(Name = "X-Profile-Id")] string? profile, RoomManager rooms, NorthPole.Api.Persistence.DbWriteQueue queue, ILoggerFactory loggers, CancellationToken ct) =>
        {
            if (!Guid.TryParseExact(profile, "D", out var id)) return Results.BadRequest(new { error = "No player record was asked for." });
            var log = loggers.CreateLogger(NorthPole.Api.Logging.LogCategories.Games);
            try
            {
                if (await NorthPole.Api.Persistence.PlayerErasure.RunAsync(id, rooms, queue, ct) > 0) log.LogInformation("A player deleted their own record");
                return Results.NoContent();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "Could not delete a player's record");
                return Results.Json(new { error = "Your record couldn't be deleted right now. Try again in a minute." }, statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        }).RequireRateLimiting("records");
    }
}
