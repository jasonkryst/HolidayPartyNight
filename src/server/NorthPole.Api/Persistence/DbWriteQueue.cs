using System.Threading.Channels;
using NorthPole.Data;

namespace NorthPole.Api.Persistence;

/// <summary>
/// Serialises database writes off the game loop. Rooms enqueue work under their lock and
/// never wait on Postgres; a single background reader applies the work in order.
/// </summary>
public sealed class DbWriteQueue(IServiceScopeFactory scopes, ILogger<DbWriteQueue> log) : BackgroundService
{
    private readonly Channel<Func<AppDbContext, Task>> _channel =
        Channel.CreateBounded<Func<AppDbContext, Task>>(new BoundedChannelOptions(10_000) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

    public void Enqueue(Func<AppDbContext, Task> work) => _channel.Writer.TryWrite(work);

    /// <summary>Runs in turn, after every write already waiting, and waits for the result.</summary>
    public async Task<T> RunAsync<T>(Func<AppDbContext, Task<T>> work, TimeSpan timeout, CancellationToken ct)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Enqueue(async db =>
        {
            try { done.TrySetResult(await work(db)); }
            catch (Exception ex) { done.TrySetException(ex); throw; }
        });
        return await done.Task.WaitAsync(timeout, ct);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var work in _channel.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                await work(db);
                await db.SaveChangesAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // History is nice-to-have; never let a DB hiccup stop the party.
                log.LogWarning(ex, "Failed to record game history");
            }
        }
    }
}
