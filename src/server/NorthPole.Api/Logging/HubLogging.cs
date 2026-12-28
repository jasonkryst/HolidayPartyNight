using Microsoft.AspNetCore.SignalR;
using NorthPole.Api.Realtime;
using NorthPole.Core.Rooms;

namespace NorthPole.Api.Logging;

/// <summary>
/// Logs the realtime side without touching each hub method: connections closing (and why), hub
/// calls that throw, host commands that change the party, and commands the room refused.
/// </summary>
public sealed class HubLogging(ConnectionRegistry registry, RoomManager rooms, ILoggerFactory loggers) : IHubFilter
{
    private readonly ILogger _log = loggers.CreateLogger(LogCategories.Connections);
    private readonly ILogger _games = loggers.CreateLogger(LogCategories.Games);

    /// <summary>Commands worth a line in the log when they succeed.</summary>
    private static readonly HashSet<string> Notable = ["start", "end", "playAgain", "edition", "occasion", "kick", "pause", "resume", "finalScore"];

    public async ValueTask<object?> InvokeMethodAsync(HubInvocationContext ctx, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        object? result;
        try
        {
            result = await next(ctx);
        }
        catch (Exception ex)
        {
            var (room, who) = Describe(ctx.Context.ConnectionId);
            _log.LogError(ex, "Hub call {Method} failed for {Who} in room {Room}", ctx.HubMethodName, who, room ?? "-");
            throw;
        }

        switch (ctx.HubMethodName)
        {
            case nameof(GameHub.JoinAsHost) when Ok(result):
                _log.LogInformation("TV joined room {Room}", registry.Get(ctx.Context.ConnectionId)?.RoomCode);
                break;
            case nameof(GameHub.JoinAsHost) or nameof(GameHub.JoinAsPlayer) when !Ok(result):
                _log.LogInformation("{Method} refused: {Error}", ctx.HubMethodName, Error(result));
                break;
            case nameof(GameHub.Command):
                var command = ctx.HubMethodArguments.Count > 0 && ctx.HubMethodArguments[0] is string c ? LogSafe.Text(c, 40) : null;
                var (room, who) = Describe(ctx.Context.ConnectionId);
                if (result is string error)
                    _games.LogInformation("Command {Command} from {Who} in room {Room} refused: {Error}", command, who, room ?? "-", error);
                else if (command is not null && Notable.Contains(command))
                    _games.LogInformation("{Who} ran {Command} in room {Room}", who, command, room ?? "-");
                break;
        }
        return result;
    }

    public Task OnConnectedAsync(HubLifetimeContext ctx, Func<HubLifetimeContext, Task> next)
    {
        _log.LogDebug("Connection {Connection} opened", ctx.Context.ConnectionId);
        return next(ctx);
    }

    public Task OnDisconnectedAsync(HubLifetimeContext ctx, Exception? exception, Func<HubLifetimeContext, Exception?, Task> next)
    {
        // Read who it was before the hub forgets the connection.
        var (room, who) = Describe(ctx.Context.ConnectionId);
        if (exception is not null)
            _log.LogWarning("{Who} dropped from room {Room}: {Reason}", who, room ?? "-", exception.Message);
        else if (room is not null)
            _log.LogInformation("{Who} left room {Room}", who, room);
        return next(ctx, exception);
    }

    /// <summary>The room code and a readable "who" ("TV", or the player's name) for a connection.</summary>
    private (string? Room, string Who) Describe(string connectionId)
    {
        var info = registry.Get(connectionId);
        if (info is null) return (null, "unjoined connection");
        if (info.Role == ClientRole.Host) return (info.RoomCode, "TV");
        var name = info.PlayerId is { } id ? rooms.Find(info.RoomCode)?.Players.FirstOrDefault(p => p.Id == id)?.Name : null;
        return (info.RoomCode, name is null ? "a player" : $"player {LogSafe.Text(name, 40)}");
    }

    private static bool Ok(object? result) => result?.GetType().GetProperty("ok")?.GetValue(result) is true;
    private static string? Error(object? result) => result?.GetType().GetProperty("error")?.GetValue(result) as string;
}
