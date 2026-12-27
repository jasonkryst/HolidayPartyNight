using System.Text.Json;
using NorthPole.Core.Players;

namespace NorthPole.Core.Games.CountdownFreeze;

/// <summary>
/// Count to ten in your head. Everyone taps START when they like, counts ten seconds with no clock
/// anywhere, and taps STOP. The phone sends the server-clock time of each tap (see
/// <see cref="GameModule.TapTime"/>), so Wi-Fi lag doesn't change anyone's count.
/// Scoring: within 0.1 s = 600; otherwise up to 450, falling off to nothing at 4 s away.
/// </summary>
public sealed class CountdownFreezeGame : GameModule
{
    public const string GameId = "countdown-freeze";
    public const double TargetSeconds = 10;
    public const double CountSeconds = 30;
    public const double ResultSeconds = 9;
    public const double BullseyeSeconds = 0.1;
    public const double FalloffSeconds = 4;
    public const int BullseyePoints = 600;
    public const int MaxPoints = 450;
    /// <summary>A stop sooner than this is an accidental double tap on START, and is ignored.</summary>
    public const double MinSeconds = 1;

    public static readonly GameSetting[] Tunables = [new("rounds", "Rounds", 3, 1, 6)];
    public override IReadOnlyList<GameSetting> Settings => Tunables;

    private int _round = -1;
    private DateTimeOffset _phaseStart;
    private readonly Dictionary<Guid, DateTimeOffset> _started = [];
    private readonly Dictionary<Guid, (double Seconds, int Points)> _stopped = [];

    public override GameInfo Info { get; } = new(
        GameId, "Countdown Freeze", "⏱️", "Ten seconds. No clock. Good luck.",
        [
            "Tap START, then count ten seconds in your head.",
            "Tap STOP when you think it's been exactly ten. No peeking at a clock!",
            "The closer to 10.0, the more points. Within a tenth of a second is a bullseye.",
        ],
        MinPlayers: 1, ApproxMinutes: 2, UsesContent: false);

    /// <summary>A visible timer would do the counting for you.</summary>
    protected override bool PhaseTimerIsSecret => Phase == "count";

    public override void Start() => Next();

    private void Next()
    {
        _round++;
        _started.Clear();
        _stopped.Clear();
        if (_round >= Setting("rounds")) { Finish(); return; }
        _phaseStart = Ctx.Now;
        SetPhaseExact("count", CountSeconds);
        Ctx.Cue("question");
    }

    public override void OnAction(Player player, string action, JsonElement data)
    {
        if (Phase != "count" || _stopped.ContainsKey(player.Id)) return;
        if (action == "start")
        {
            if (_started.ContainsKey(player.Id)) return;
            var at = TapTime(data);
            _started[player.Id] = at < _phaseStart ? _phaseStart : at;
            Ctx.MarkDirty();
        }
        else if (action == "stop" && _started.TryGetValue(player.Id, out var from))
        {
            var seconds = (TapTime(data) - from).TotalSeconds;
            if (seconds < MinSeconds) return;
            _stopped[player.Id] = (seconds, PointsFor(seconds));
            Ctx.Cue("lock");
            Ctx.MarkDirty();
            if (Ctx.ConnectedPlayers.All(p => _stopped.ContainsKey(p.Id))) EndPhaseEarly();
        }
    }

    public static int PointsFor(double seconds)
    {
        var off = Math.Abs(seconds - TargetSeconds);
        return off <= BullseyeSeconds
            ? BullseyePoints
            : (int)Math.Round(Math.Pow(Math.Max(0, 1 - off / FalloffSeconds), 1.5) * MaxPoints / 10) * 10;
    }

    protected override void OnPhaseTimeout()
    {
        if (Phase != "count") { Next(); return; }
        // Points arrive with the reveal: a score that moved earlier would tell people how they did.
        foreach (var (id, s) in _stopped)
            if (Ctx.Players.FirstOrDefault(p => p.Id == id) is { } p) Ctx.Award(p, s.Points, "countdown");
        SetPhaseExact("result", ResultSeconds);
        Ctx.Cue("reveal");
    }

    private bool Playing => _round >= 0 && _round < Setting("rounds");

    private static object View((double Seconds, int Points) s) =>
        new { seconds = Math.Round(s.Seconds, 2), points = s.Points, bullseye = s.Points == BullseyePoints };

    public override object HostView() => !Playing ? new { } : new
    {
        index = _round,
        total = Setting("rounds"),
        answered = _stopped.Keys,
        results = Phase != "result" ? null : _stopped
            .OrderBy(s => Math.Abs(s.Value.Seconds - TargetSeconds))
            .Select(s => (Player: Ctx.Players.FirstOrDefault(p => p.Id == s.Key), Stop: s.Value))
            .Where(r => r.Player is not null)
            .Select(r => new { player = Who(r.Player!), stop = View(r.Stop) }),
    };

    public override object PlayerView(Player player) => !Playing ? new { } : new
    {
        index = _round,
        total = Setting("rounds"),
        started = _started.ContainsKey(player.Id),
        stopped = _stopped.ContainsKey(player.Id),
        // Your own time stays hidden until the reveal too, so nobody calls it out early.
        mine = Phase == "result" && _stopped.TryGetValue(player.Id, out var s) ? View(s) : null,
    };
}
