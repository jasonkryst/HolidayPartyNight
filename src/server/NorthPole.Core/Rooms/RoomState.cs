namespace NorthPole.Core.Rooms;

/// <summary>
/// A room's durable state, saved so a party survives a server restart. A round that was
/// mid-game is saved as its intro with the scores from before it started, so on restore
/// that game simply starts over and nobody is double-counted.
/// </summary>
public sealed record RoomState
{
    public required string Code { get; init; }
    public required string HostToken { get; init; }
    /// <summary>The extra screens' token. Older saves lack it: the restored room makes a new one.</summary>
    public string? WatchToken { get; init; }
    public required Guid GameId { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public required RoomStage Stage { get; init; }
    public required Pace Pace { get; init; }
    public required bool DoubleFinale { get; init; }
    /// <summary>Podium, or an award for everyone (#247). Older saves have none, so a podium.</summary>
    public NorthPole.Core.Rooms.Ending PartyEnding { get; init; } = NorthPole.Core.Rooms.Ending.Podium;
    /// <summary>Mystery gifts, side bets and secret missions. Older saves lack it: default on.</summary>
    public bool Surprises { get; init; } = true;
    /// <summary>The party's edition. Saves from before editions existed are Christmas.</summary>
    public string Edition { get; init; } = Editions.EditionCatalog.Christmas;
    /// <summary>The party's occasion. Null for editions without them and older saves (which get the default).</summary>
    public string? Occasion { get; init; }
    /// <summary>Whether the edition is fixed (the first game has started).</summary>
    public bool EditionLocked { get; init; }
    public required List<string> Playlist { get; init; }
    public required int RoundIndex { get; init; }
    public required int JoinCounter { get; init; }
    public required List<PlayerState> Players { get; init; }
    public List<NewsState> News { get; init; } = [];
    public long NewsSeq { get; init; }
    public List<TallyState> Tally { get; init; } = [];
    public List<Guid> UsedContent { get; init; } = [];
    /// <summary>The guest of honor's player id, if there is one.</summary>
    public Guid? Guest { get; init; }
    /// <summary>Past winners found for this party (the defending champion), one per edition.</summary>
    public List<Champion> Champions { get; init; } = [];
    public List<ShoutoutState> Spotlight { get; init; } = [];
    /// <summary>The Reunion host's family facts, and who wrote them.</summary>
    public List<Games.FamilyTree.FamilyFact> FamilyFacts { get; init; } = [];
    public Guid? FactsAuthor { get; init; }
    public bool Paused { get; init; }
    /// <summary>The games are over and the podium is waiting for the final whistle.</summary>
    public bool Ending { get; init; }
    public PredictionState? Predictions { get; init; }
}

public sealed record PlayerState(Guid Id, string Token, string Name, string Avatar, int JoinOrder, int Score, DateTimeOffset JoinedAt, Guid? ProfileId = null);

public sealed record NewsState(long Id, string Kind, string Text, string? Avatar);

public sealed record ShoutoutState(long Id, string? From, string? Avatar, string Text);

public sealed record PredictionState(string First, string Second, bool Open, List<PickState> Picks, int? FinalFirst, int? FinalSecond);

public sealed record PickState(Guid PlayerId, int First, int Second);

public sealed record TallyState(Guid PlayerId, string Reason, int Count, int Points);
