namespace NorthPole.Core.Abstractions;

/// <summary>
/// A party's own time. It follows the real clock until it's stopped, and carries on from the same
/// moment when it starts again, so nothing that counts down on it notices the gap.
/// </summary>
public sealed class PausableClock(IClock real) : IClock
{
    private TimeSpan _missed = TimeSpan.Zero;
    private DateTimeOffset? _stoppedAt;

    public DateTimeOffset Now => _stoppedAt ?? real.Now - _missed;

    public bool Stopped => _stoppedAt is not null;

    public void Stop() => _stoppedAt ??= Now;

    public void Start()
    {
        if (_stoppedAt is not { } at) return;
        _missed = real.Now - at;
        _stoppedAt = null;
    }
}
