namespace NorthPole.Core.Games;

/// <summary>Registry of available mini-games. Add a game by adding a factory here (see docs/adding-a-game.md).</summary>
public sealed class GameCatalog
{
    private readonly Dictionary<string, (GameInfo Info, IReadOnlyList<GameSetting> Settings, Func<GameModule> Create, GameModule Proto)> _games = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _order = [];

    public GameCatalog Register<T>() where T : GameModule, new()
    {
        var proto = new T();
        var info = proto.Info;
        if (Kinds.TryGetValue(info.Id, out var kind)) info = info with { Kind = kind };
        _games[info.Id] = (info, proto.Settings, () => new T(), proto);
        _order.Add(info.Id);
        return this;
    }

    /// <summary>
    /// Edition-neutral names for the built-in games (admin pages that span editions). A game with
    /// no entry here is called by its own name. Ids stay Christmassy for old saves and links.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, GameKind> Kinds = new Dictionary<string, GameKind>
    {
        ["reindeer-quiz"] = new("Trivia quiz", "❓"),
        ["naughty-or-nice"] = new("Who's most likely", "🙋"),
        ["fibbing-elves"] = new("Bluffing", "🤥"),
        ["merry-minds"] = new("Match the crowd", "🧠"),
        ["sketchy-santa"] = new("Draw and guess", "✏️"),
        ["cocoa-estimates"] = new("Estimates", "📏"),
        ["sleigh-sort"] = new("Put in order", "📊"),
        ["secret-santa"] = new("Who wrote it?", "🤫"),
        ["odd-elf-out"] = new("Odd one out", "🕵️"),
        ["gift-auction"] = new("Mystery auction", "📦"),
        ["elf-telephone"] = new("Drawing telephone", "📞"),
        ["chimney-drop"] = new("Timing drop", "🎯"),
        ["cookie-jar"] = new("Push your luck", "🎲"),
        ["shelf-shuffle"] = new("What's missing?", "🔍"),
        ["snowball-showdown"] = new("Tap race", "👆"),
        ["hot-take"] = new("Rate and predict", "🌶️"),
        ["would-you-rather"] = new("Pick a side", "⚖️"),
        ["countdown-freeze"] = new("Count in your head", "⏱️"),
        ["know-the-guest"] = new("Know the guest", "👑"),
        ["charades-relay"] = new("Act it out", "🎭"),
        ["family-tree"] = new("Family quiz", "🌳"),
    };

    /// <summary>
    /// The art styles a game can be drawn in (client: games/*.tsx). The first is the default.
    /// An edition's skin picks one with "art"; games not listed have a single look.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string[]> ArtStyles = new Dictionary<string, string[]>
    {
        ["snowball-showdown"] = ["snowman", "balloon"],
        ["chimney-drop"] = ["chimney", "hoop"],
        ["cookie-jar"] = ["jar", "piggy"],
    };

    /// <summary>
    /// How long the game's name and rules stay on the TV before it starts. Every game has it, so the
    /// admin can give a complicated game longer (the host can always skip ahead).
    /// </summary>
    public static readonly GameSetting IntroSetting = new("intro", "Seconds the rules are shown", 10, 5, 60, "s");

    public IReadOnlyList<GameInfo> All => _order.Select(id => _games[id].Info).ToList();

    public bool Contains(string id) => _games.ContainsKey(id);

    /// <summary>Extra admin-editable content that isn't a game: facts for the TV's news ticker.</summary>
    public static readonly GameInfo TickerFacts = new(
        "ticker-facts", "TV Ticker Facts", "📰", "Fun facts that scroll along the bottom of the TV between rounds.",
        ["Shown in the North Pole News ticker on the TV."]) { Kind = new("TV ticker: facts", "📰") };

    /// <summary>"On the scene" interviews for the ticker: Prompt = the quote, Answer = who said it, Note = the film or song.</summary>
    public static readonly GameInfo TickerInterviews = new(
        "ticker-interviews", "TV Ticker Interviews", "🎤", "Characters \"interviewed\" on the TV's news ticker: Christmas film and song characters, and Party Night's own party guests.",
        ["Shown in the North Pole News ticker on the TV, with a LIVE tab."]) { Kind = new("TV ticker: interviews", "🎤") };

    /// <summary>Every content type an admin can edit: games that use content, plus the ticker facts and interviews.</summary>
    public IReadOnlyList<GameInfo> ContentTypes => All.Where(g => g.UsesContent).Append(TickerFacts).Append(TickerInterviews).ToList();

    public GameInfo Info(string id) => _games[id].Info;

    /// <summary>The admin-tunable settings a game declares.</summary>
    public IReadOnlyList<GameSetting> Settings(string id) => [.. _games[id].Settings, IntroSetting];

    /// <summary>What one play of a game draws, with the admin's settings (see <see cref="GameModule.ContentNeeded"/>).</summary>
    public ContentNeed? ContentNeeded(string id, int players, IReadOnlyDictionary<string, int> overrides)
    {
        var (_, settings, _, proto) = _games[id];
        return proto.ContentNeeded(players, key =>
        {
            var s = settings.First(x => x.Key == key);
            return overrides.TryGetValue(key, out var v) ? Math.Clamp(v, s.Min, s.Max) : s.Default;
        });
    }

    public GameModule Create(string id) => _games[id].Create();

    /// <summary>The default party: every registered game, in registration order.</summary>
    public static GameCatalog CreateDefault() => new GameCatalog()
        .Register<ReindeerQuiz.ReindeerQuizGame>()
        .Register<NaughtyOrNice.NaughtyOrNiceGame>()
        .Register<FibbingElves.FibbingElvesGame>()
        .Register<SnowballShowdown.SnowballShowdownGame>()
        .Register<MerryMinds.MerryMindsGame>()
        .Register<SketchySanta.SketchySantaGame>()
        .Register<CocoaEstimates.CocoaEstimatesGame>()
        .Register<SleighSort.SleighSortGame>()
        .Register<ChimneyDrop.ChimneyDropGame>()
        .Register<SecretSanta.SecretSantaGame>()
        .Register<OddElfOut.OddElfOutGame>()
        .Register<GiftAuction.GiftAuctionGame>()
        .Register<ElfTelephone.ElfTelephoneGame>()
        .Register<ShelfShuffle.ShelfShuffleGame>()
        .Register<CookieJar.CookieJarGame>()
        .Register<HotTake.HotTakeGame>()
        .Register<WouldYouRather.WouldYouRatherGame>()
        .Register<CountdownFreeze.CountdownFreezeGame>()
        .Register<KnowTheGuest.KnowTheGuestGame>()
        .Register<CharadesRelay.CharadesRelayGame>()
        .Register<FamilyTree.FamilyTreeGame>();
}
