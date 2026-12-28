using NorthPole.Core.Abstractions;

namespace NorthPole.Core.Rooms;

/// <summary>
/// "Back in a bit": the host stops the party for dinner, the doorbell or the big game. The party's clock
/// stops, so every timer, on the server and on every screen, carries on later from where it was.
/// </summary>
public sealed partial class Room
{
    /// <summary>
    /// Games, timers and what the screens count by. Stops while paused. Anything about real people and
    /// real time (idle rooms, the wait between notes) uses <see cref="_wall"/> instead.
    /// </summary>
    private readonly PausableClock _clock;
    private readonly IClock _wall;

    public bool Paused { get { lock (_sync) return _clock.Stopped; } }

    /// <summary>Stops the party, or carries on. Returns an error, or null.</summary>
    public string? SetPaused(Guid byPlayer, bool paused)
    {
        lock (_sync)
        {
            Touch();
            if (HeadElf()?.Id != byPlayer) return $"Only the {Host} can pause the party.";
            if (Stage is RoomStage.Lobby or RoomStage.Finished) return "There's nothing to pause right now.";
            if (_clock.Stopped == paused) return null;
            if (paused) _clock.Stop();
            else Resume();
            Cue(paused ? "pop" : "go");
            MarkDirty();
            Changed();
            return null;
        }
    }

    private void Resume()
    {
        _clock.Start();
        LockPicks(); // the second half is on: no more guessing
    }

    private object? PausedView() => !_clock.Stopped ? null : new
    {
        title = Occasion?.PauseTitle ?? Edition.Word("pauseTitle"),
        text = Edition.Word("pauseText"),
    };
}
