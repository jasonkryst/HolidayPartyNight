using System.Text.Json;
using NorthPole.Core.Content;
using NorthPole.Core.Players;

namespace NorthPole.Core.Games.HotTake;

/// <summary>
/// Rate a thing from 0 (😖) to 10 (😍), and predict the room's average rating.
/// Content: Prompt = the thing to rate ("Pineapple on pizza"), Note = optional aside shown at the reveal.
/// Scoring: 500 for predicting the average exactly, 100 less per point off (0 from 5 off), rounded to 10;
/// the closest prediction(s) get +200. Nobody scores for their own opinion: there are no wrong opinions.
/// </summary>
public sealed class HotTakeGame : GameModule
{
    public const string GameId = "hot-take";
    public const int MaxRating = 10;
    public const int ExactPoints = 500;
    public const int PointsPerStepOff = 100;
    public const int ClosestPoints = 200;
    public const double RevealSeconds = 11;

    public static readonly GameSetting[] Tunables =
    [
        new("questions", "Takes", 5, 3, 10),
        new("seconds", "Seconds to rate and predict", 25, 10, 60, "s"),
    ];

    public override IReadOnlyList<GameSetting> Settings => Tunables;

    public override GameInfo Info { get; } = new(
        GameId, "Hot Take", "🌶️", "Rate it. Then guess the room.",
        [
            "Rate each thing from 😖 to 😍. There are no wrong opinions!",
            "Then guess the room's average rating.",
            "The closer your guess, the more points.",
        ],
        MinPlayers: 2, ApproxMinutes: 3);

    private sealed record Take(int Rating, double Prediction);
    public sealed record Result(Guid PlayerId, int Rating, double Prediction, double Error, int Points, bool Closest);

    private List<ContentItem> _items = [];
    private int _index = -1;
    private readonly Dictionary<Guid, Take> _takes = [];
    private List<Result> _results = [];
    private double? _average;

    public override ContentNeed? ContentNeeded(int players, Func<string, int> setting) => new(GameId, setting("questions"));

    public override void Start()
    {
        _items = Ctx.DrawContent(GameId, Setting("questions")).ToList();
        Next();
    }

    private void Next()
    {
        _index++;
        _takes.Clear();
        _results = [];
        _average = null;
        if (_index >= _items.Count) { Finish(); return; }
        SetPhase("rate", Setting("seconds"));
        Ctx.Cue("question");
    }

    public override void OnAction(Player player, string action, JsonElement data)
    {
        if (action != "take" || Phase != "rate") return;
        var rating = GetInt(data, "rating");
        var prediction = GetDouble(data, "prediction");
        if (rating is null or < 0 or > MaxRating || prediction is null || double.IsNaN(prediction.Value) || prediction is < 0 or > MaxRating) return;
        var first = !_takes.ContainsKey(player.Id);
        _takes[player.Id] = new Take(rating.Value, Math.Round(prediction.Value, 1));
        if (first) Ctx.Cue("lock");
        Ctx.MarkDirty();
        if (Ctx.ConnectedPlayers.All(p => _takes.ContainsKey(p.Id))) EndPhaseEarly();
    }

    protected override void OnPhaseTimeout()
    {
        if (Phase == "rate") Reveal();
        else Next();
    }

    /// <summary>Points for a prediction this far from the average.</summary>
    public static int PointsFor(double error) =>
        (int)Math.Max(0, Math.Round((ExactPoints - PointsPerStepOff * error) / 10, MidpointRounding.AwayFromZero) * 10);

    private void Reveal()
    {
        if (_takes.Count > 0)
        {
            var average = Math.Round(_takes.Values.Average(t => t.Rating), 1);
            _average = average;
            var best = _takes.Values.Min(t => Math.Abs(t.Prediction - average));
            _results = _takes
                .Select(kv =>
                {
                    var error = Math.Round(Math.Abs(kv.Value.Prediction - average), 1);
                    var closest = error <= Math.Round(best, 1) + 1e-9;
                    return new Result(kv.Key, kv.Value.Rating, kv.Value.Prediction, error, PointsFor(error) + (closest ? ClosestPoints : 0), closest);
                })
                .OrderBy(r => r.Error)
                .ToList();
            foreach (var r in _results) Ctx.Award(Ctx.Players.First(p => p.Id == r.PlayerId), r.Points, "hot-take");
        }
        SetPhaseExact("reveal", RevealSeconds);
        Ctx.Cue("drumroll");
    }

    /// <summary>Who's furthest from the room (only when someone really stands out: 3+ away from the average).</summary>
    private Result? Hottest() =>
        _average is { } avg && _results.Count >= 3
            ? _results.OrderByDescending(r => Math.Abs(r.Rating - avg)).FirstOrDefault(r => Math.Abs(r.Rating - avg) >= 3)
            : null;

    public override object HostView()
    {
        if (_index < 0 || _index >= _items.Count) return new { };
        var item = _items[_index];
        var revealing = Phase == "reveal";
        var hottest = revealing ? Hottest() : null;
        return new
        {
            index = _index,
            total = _items.Count,
            prompt = item.Prompt,
            answered = _takes.Keys,
            average = revealing ? _average : null,
            note = revealing ? item.Note : null,
            results = revealing
                ? _results.Select(r => new { player = Who(Ctx.Players.First(p => p.Id == r.PlayerId)), rating = r.Rating, prediction = r.Prediction, error = r.Error, points = r.Points, closest = r.Closest })
                : null,
            hottest = hottest is null ? null : Who(Ctx.Players.First(p => p.Id == hottest.PlayerId)),
        };
    }

    public override object PlayerView(Player player)
    {
        if (_index < 0 || _index >= _items.Count) return new { };
        var revealing = Phase == "reveal";
        var mine = _results.FirstOrDefault(r => r.PlayerId == player.Id);
        var take = _takes.GetValueOrDefault(player.Id);
        return new
        {
            index = _index,
            total = _items.Count,
            prompt = _items[_index].Prompt,
            myRating = take?.Rating,
            myPrediction = take?.Prediction,
            average = revealing ? _average : null,
            points = mine?.Points ?? 0,
            closest = mine?.Closest ?? false,
            error = mine?.Error,
        };
    }
}
