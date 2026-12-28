using NorthPole.Core.Players;

namespace NorthPole.Core.Rooms;

/// <summary>
/// Watch Party: at halftime everyone predicts the big game's final score. The host starts it while the
/// party is paused, and enters the real score at the final whistle, whenever that comes. If the party
/// is over first, it waits on the scores screen until then. Once per party.
/// </summary>
public sealed partial class Room
{
    public const int MaxTeamName = 16;
    public const int MaxTeamScore = 999;
    public const int WinnerPoints = 200;
    public const int ClosestTotalPoints = 200;
    public const int ExactScorePoints = 300;

    /// <summary>A score of the big game, in the order the teams were named.</summary>
    public readonly record struct TeamScore(int First, int Second)
    {
        public int Total => First + Second;
        public int Winner => Math.Sign(First - Second); // 0 = a draw
        public bool Valid => First is >= 0 and <= MaxTeamScore && Second is >= 0 and <= MaxTeamScore;
    }

    private sealed class PredictionPool
    {
        public required string First { get; init; }
        public required string Second { get; init; }
        public bool Open { get; set; } = true;
        public Dictionary<Guid, TeamScore> Picks { get; } = [];
        public TeamScore? Final { get; set; }

        public int PointsFor(TeamScore pick)
        {
            if (Final is not { } final) return 0;
            var closest = Picks.Values.Min(p => Math.Abs(p.Total - final.Total));
            return (pick.Winner == final.Winner ? WinnerPoints : 0)
                + (Math.Abs(pick.Total - final.Total) == closest ? ClosestTotalPoints : 0)
                + (pick == final ? ExactScorePoints : 0);
        }
    }

    private PredictionPool? _pool;
    /// <summary>The last game is over, but the podium waits for the final whistle.</summary>
    private bool _ending;

    private bool Unsettled => _pool is { Final: null, Picks.Count: > 0 };
    private bool WaitingForWhistle => _ending && Unsettled;

    /// <summary>The host names the two teams and opens the predictions. Returns an error, or null.</summary>
    public string? OpenPredictions(Guid byPlayer, string? first, string? second)
    {
        lock (_sync)
        {
            Touch();
            if (HeadElf()?.Id != byPlayer) return $"Only the {Host} can start the predictions.";
            if (Occasion is not { Predictions: true }) return "Predictions are for a Watch Party.";
            if (!_clock.Stopped) return "Pause the party first.";
            if (_pool is not null) return "This party already has its predictions.";
            var (a, b) = (Clip(first, MaxTeamName), Clip(second, MaxTeamName));
            if (a.Length == 0 || b.Length == 0) return "Name both teams.";
            if (a.Equals(b, StringComparison.OrdinalIgnoreCase)) return "The teams need different names.";
            _pool = new PredictionPool { First = a, Second = b };
            Cue("question");
            MarkDirty();
            Changed();
            return null;
        }
    }

    /// <summary>A player's prediction of the final score. They can change it until predictions lock.</summary>
    public string? Predict(Guid playerId, int first, int second)
    {
        lock (_sync)
        {
            Touch();
            if (_players.All(p => p.Id != playerId)) return "You're not in this party.";
            if (_pool is not { Open: true } pool) return "Predictions are closed.";
            var pick = new TeamScore(first, second);
            if (!pick.Valid) return $"Scores go from 0 to {MaxTeamScore}.";
            pool.Picks[playerId] = pick;
            Cue("lock");
            MarkDirty();
            Changed();
            return null;
        }
    }

    public string? ClosePredictions(Guid byPlayer)
    {
        lock (_sync)
        {
            Touch();
            if (HeadElf()?.Id != byPlayer) return $"Only the {Host} can lock the predictions.";
            LockPicks();
            return null;
        }
    }

    /// <summary>No more changes. Predictions nobody made are forgotten, so they can be started again.</summary>
    private void LockPicks()
    {
        if (_pool is not { Open: true } pool) return;
        pool.Open = false;
        if (pool.Picks.Count == 0) _pool = null;
        MarkDirty();
        Changed();
    }

    /// <summary>The final whistle: the host enters the real score and the points go out. Returns an error, or null.</summary>
    public string? SettlePredictions(Guid byPlayer, int first, int second)
    {
        lock (_sync)
        {
            Touch();
            if (HeadElf()?.Id != byPlayer) return $"Only the {Host} can enter the final score.";
            if (_pool is not { } pool || !Unsettled) return "There are no predictions to score.";
            var final = new TeamScore(first, second);
            if (!final.Valid) return $"Scores go from 0 to {MaxTeamScore}.";
            pool.Open = false;
            pool.Final = final;
            foreach (var (id, pick) in pool.Picks)
            {
                if (_players.FirstOrDefault(p => p.Id == id) is not { } p) continue;
                var points = pool.PointsFor(pick);
                if (points > 0) AwardOutsideGames(p, points, PredictionReason);
                Whisper(p, points > 0 ? $"🏁 Final score {final.First}–{final.Second}. Your prediction earned +{points}!" : $"🏁 Final score {final.First}–{final.Second}. Not your day, fortune teller!");
            }
            AddNews("whistle", $"🏁 FINAL SCORE: {pool.First} {final.First}, {pool.Second} {final.Second}!", null);
            Cue("fanfare");
            FinishSoonIfEnding();
            MarkDirty();
            Changed();
            return null;
        }
    }

    /// <summary>The host calls the predictions off: no points, and the party can finish.</summary>
    public string? CancelPredictions(Guid byPlayer)
    {
        lock (_sync)
        {
            Touch();
            if (HeadElf()?.Id != byPlayer) return $"Only the {Host} can call off the predictions.";
            if (_pool is null || _pool.Final is not null) return "There are no predictions to call off.";
            _pool = null;
            FinishSoonIfEnding();
            MarkDirty();
            Changed();
            return null;
        }
    }

    /// <summary>
    /// Points from outside the current game. The finale doesn't double them, they aren't part of anyone's
    /// score for this game (side bets), and they stay if a restart plays the interrupted game again.
    /// </summary>
    private void AwardOutsideGames(Player p, int points, string reason)
    {
        void Count(Dictionary<Guid, Dictionary<string, (int Count, int Points)>> tally)
        {
            if (!tally.TryGetValue(p.Id, out var t)) tally[p.Id] = t = [];
            var (count, sum) = t.GetValueOrDefault(reason);
            t[reason] = (count + 1, sum + points);
        }
        Count(_tally);
        p.Score += points;
        if (Stage == RoomStage.Playing)
        {
            Count(_roundStartTally);
            _roundStartScores[p.Id] = _roundStartScores.GetValueOrDefault(p.Id) + points;
        }
        _observer.PointsAwarded(this, _roundIndex, "", p, points, reason);
    }

    /// <summary>The party is over: to the podium, or first wait for the final whistle on the scores screen.</summary>
    private void FinishOrWait()
    {
        LockPicks();
        if (!Unsettled) { FinishGame(); return; }
        _ending = true;
        _module = null;
        Stage = RoomStage.RoundResults;
        _stageEndsAt = null; // until the host enters the score, or calls it off
        MarkDirty();
        Changed();
    }

    /// <summary>The wait is over: a moment to read the result, then the podium.</summary>
    private void FinishSoonIfEnding()
    {
        if (_ending) _stageEndsAt = _clock.Now + ResultsDuration;
    }

    /// <summary>Before predictions lock, the TV and other phones learn who's in, not what they said.</summary>
    private object? PredictionsView(Player? me) => _pool is not { } pool ? null : new
    {
        first = pool.First,
        second = pool.Second,
        open = pool.Open,
        waiting = WaitingForWhistle,
        count = pool.Picks.Count,
        mine = me is not null && pool.Picks.TryGetValue(me.Id, out var m) ? Pair(m) : null,
        final = pool.Final is { } f ? Pair(f) : null,
        picks = pool.Open ? null : pool.Picks
            .Select(k => (player: _players.FirstOrDefault(p => p.Id == k.Key), pick: k.Value, points: pool.PointsFor(k.Value)))
            .Where(x => x.player is not null).OrderByDescending(x => x.points)
            .Select(x => new { player = new { id = x.player!.Id, name = x.player.Name, avatar = x.player.Avatar }, pick = Pair(x.pick), x.points }),
    };

    private static int[] Pair(TeamScore s) => [s.First, s.Second];

    private PredictionState? ExportPredictions() => _pool is not { } p ? null
        : new PredictionState(p.First, p.Second, p.Open, p.Picks.Select(k => new PickState(k.Key, k.Value.First, k.Value.Second)).ToList(), p.Final?.First, p.Final?.Second);

    private void RestorePredictions(PredictionState? s)
    {
        if (s is null) return;
        _pool = new PredictionPool { First = s.First, Second = s.Second, Open = s.Open, Final = s.FinalFirst is { } a && s.FinalSecond is { } b ? new TeamScore(a, b) : null };
        foreach (var k in s.Picks) _pool.Picks[k.PlayerId] = new TeamScore(k.First, k.Second);
    }
}
