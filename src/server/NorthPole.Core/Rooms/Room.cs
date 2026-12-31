using System.Security.Cryptography;
using System.Text.Json;
using NorthPole.Core.Abstractions;
using NorthPole.Core.Content;
using NorthPole.Core.Editions;
using NorthPole.Core.Games;
using NorthPole.Core.Players;

namespace NorthPole.Core.Rooms;

/// <summary>
/// One party. Holds players and runs the playlist of mini-games. All public members
/// are thread-safe (single lock); the ticker drives time and collects snapshots.
/// </summary>
public sealed partial class Room
{
    /// <summary>Seats in one party. Every edition needs at least this many avatars; the TV goes dense past 10.</summary>
    public const int MaxPlayers = 16;
    public const int MaxNameLength = 16;
    /// <summary>Longest playlist accepted. Must stay above the number of games: the default playlist is every game.</summary>
    public const int MaxRounds = 30;
    /// <summary>The rules screen's length when the admin hasn't changed a game's "intro" setting.</summary>
    public static readonly TimeSpan IntroDuration = TimeSpan.FromSeconds(Games.GameCatalog.IntroSetting.Default);
    public static readonly TimeSpan ResultsDuration = TimeSpan.FromSeconds(16);

    private readonly object _sync = new();
    private readonly List<Player> _players = [];
    private readonly GameCatalog _catalog;
    private readonly IContentSource _content;
    private readonly IRoomObserver _observer;
    private readonly Random _random;
    private readonly IGameSettingsSource _settings;
    private readonly HashSet<Guid> _usedContent = [];
    private readonly List<RoomEvent> _pendingHostEvents = [];
    private readonly Dictionary<Guid, int> _roundPoints = [];

    private List<string> _playlist = [];
    private int _roundIndex = -1;
    private GameModule? _module;
    private RoundContext? _ctx;
    private DateTimeOffset? _stageEndsAt;
    private bool _dirty = true;
    private long _version;
    private int _joinCounter;

    /// <summary>Bumped whenever something worth saving changes (players, settings, stage).</summary>
    public long StateVersion { get { lock (_sync) return _stateVersion; } }
    private long _stateVersion;
    private Dictionary<Guid, int> _roundStartScores = [];
    private Dictionary<Guid, Dictionary<string, (int Count, int Points)>> _roundStartTally = [];

    public Room(string code, GameCatalog catalog, IClock clock, IContentSource content, IRoomObserver? observer = null, Random? random = null, IGameSettingsSource? settings = null, Edition? edition = null)
    {
        Code = code;
        HostToken = NewToken();
        WatchToken = NewToken();
        _catalog = catalog;
        _wall = clock;
        _clock = new PausableClock(clock);
        _content = content;
        _observer = observer ?? NullRoomObserver.Instance;
        _random = random ?? new Random();
        _settings = settings ?? DefaultGameSettings.Instance;
        CreatedAt = LastActivity = clock.Now;
        GameId = Guid.NewGuid();
        Edition = edition ?? EditionCatalog.Shared.Default;
        Occasion = Edition.Occasions.FirstOrDefault();
        _playlist = LineUp();
    }

    public string Code { get; }
    public string HostToken { get; private set; }
    /// <summary>
    /// Lets an extra screen (a second TV) show the party without controlling it. Separate from
    /// <see cref="HostToken"/> so sharing a watch link never hands over the party.
    /// </summary>
    public string WatchToken { get; private set; }
    /// <summary>Most extra screens at once, beside the TV itself.</summary>
    public const int MaxWatchScreens = 3;
    private int _watchScreens;
    /// <summary>Extra screens connected now.</summary>
    public int WatchScreens { get { lock (_sync) return _watchScreens; } }

    /// <summary>Takes a seat for an extra screen; false when <see cref="MaxWatchScreens"/> are already watching.</summary>
    public bool TryAddWatchScreen()
    {
        lock (_sync)
        {
            if (_watchScreens >= MaxWatchScreens) return false;
            _watchScreens++;
            return true;
        }
    }

    /// <summary>An extra screen left (never goes below zero).</summary>
    public void RemoveWatchScreen()
    {
        lock (_sync) _watchScreens = Math.Max(0, _watchScreens - 1);
    }

    /// <summary>True when <paramref name="given"/> is this room's host token (constant-time).</summary>
    public bool IsHostToken(string? given) => SameToken(HostToken, given);

    /// <summary>True when <paramref name="given"/> is this room's watch token (constant-time).</summary>
    public bool IsWatchToken(string? given) => SameToken(WatchToken, given);

    private static bool SameToken(string expected, string? given) =>
        CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(expected), System.Text.Encoding.UTF8.GetBytes(given ?? ""));
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset LastActivity { get; private set; }
    /// <summary>Identifies one play-through; "play again" starts a new one in the same room.</summary>
    public Guid GameId { get; private set; }
    public RoomStage Stage { get; private set; } = RoomStage.Lobby;
    public Pace Pace { get; private set; } = Pace.Normal;
    public int HostConnections { get; set; }

    public IReadOnlyList<Player> Players { get { lock (_sync) return _players.ToList(); } }

    public IReadOnlyList<string> Playlist { get { lock (_sync) return _playlist.ToList(); } }

    public int RoundIndex { get { lock (_sync) return _roundIndex; } }

    internal GameModule? CurrentModule => _module;

    // ---------------------------------------------------------------- players

    public JoinResult Join(string? name, string? avatar, string? token = null)
    {
        lock (_sync)
        {
            Touch();
            if (!string.IsNullOrEmpty(token))
            {
                var existing = _players.FirstOrDefault(p => CryptographicOperations.FixedTimeEquals(
                    System.Text.Encoding.UTF8.GetBytes(p.Token), System.Text.Encoding.UTF8.GetBytes(token)));
                if (existing is not null)
                {
                    existing.Connected = true;
                    MarkDirty();
                    return new JoinResult(true, null, existing);
                }
            }

            var clean = CleanName(name);
            if (clean.Length == 0) return JoinResult.Fail("Please enter a name.");
            if (_players.Count >= MaxPlayers) return JoinResult.Fail($"This party is full ({MaxPlayers} {Edition.Word("players")} max).");

            var player = new Player
            {
                Id = Guid.NewGuid(),
                Token = NewToken(),
                Name = UniqueName(clean),
                Avatar = PickAvatar(avatar),
                JoinOrder = ++_joinCounter,
                JoinedAt = _wall.Now,
            };
            _players.Add(player);
            Changed();
            _observer.PlayerJoined(this, player);
            AddNews("join", Edition.Say("news.join", ("name", player.Name)), player.Avatar);
            MarkDirty();
            return new JoinResult(true, null, player);
        }
    }

    /// <summary>
    /// Someone deleted their record: their seat here no longer belongs to that profile. They keep playing.
    /// Returns the id of the game they're in the middle of, if any.
    /// </summary>
    public Guid? ForgetProfile(Guid profileId)
    {
        lock (_sync)
        {
            var seats = _players.Where(p => p.ProfileId == profileId).ToList();
            if (seats.Count == 0) return null;
            foreach (var p in seats) p.ProfileId = null;
            MarkDirty();
            Changed();
            return Stage is RoomStage.Lobby or RoomStage.Finished ? null : GameId;
        }
    }

    /// <summary>Remembers which long-lived phone profile owns a seat.</summary>
    public void SetProfile(Guid playerId, Guid profileId)
    {
        lock (_sync)
        {
            var p = _players.FirstOrDefault(x => x.Id == playerId);
            if (p is null || p.ProfileId == profileId) return;
            p.ProfileId = profileId;
            _observer.ProfileLinked(this, p);
            Changed();
        }
    }

    public Player? FindPlayer(Guid id)
    {
        lock (_sync) return _players.FirstOrDefault(p => p.Id == id);
    }

    public void SetConnected(Guid playerId, bool connected)
    {
        lock (_sync)
        {
            var p = _players.FirstOrDefault(x => x.Id == playerId);
            if (p is null || p.Connected == connected) return;
            p.Connected = connected;
            MarkDirty();
        }
    }

    /// <summary>The Head Elf runs the show from their phone: the earliest-joined connected player.</summary>
    public Guid? HeadElfId
    {
        get { lock (_sync) return HeadElf()?.Id; }
    }

    private Player? HeadElf() => _players.Where(p => p.Connected).MinBy(p => p.JoinOrder);

    public bool Kick(Guid byPlayer, Guid target)
    {
        lock (_sync)
        {
            if (HeadElf()?.Id != byPlayer || byPlayer == target) return false;
            if (Stage is not (RoomStage.Lobby or RoomStage.Finished)) return false;
            var untouched = _playlist.SequenceEqual(LineUp());
            var removed = _players.RemoveAll(p => p.Id == target) > 0;
            if (removed) ForgetFactsOf(target);
            GamesFollowParty(untouched);
            if (removed) { MarkDirty(); Changed(); }
            return removed;
        }
    }

    public bool Rename(Guid playerId, string? name, string? avatar)
    {
        lock (_sync)
        {
            var p = _players.FirstOrDefault(x => x.Id == playerId);
            if (p is null || Stage != RoomStage.Lobby) return false;
            var clean = CleanName(name);
            if (clean.Length > 0 && !clean.Equals(p.Name, StringComparison.OrdinalIgnoreCase)) p.Name = UniqueName(clean, p);
            if (Edition.IsAvatar(avatar) && avatar != p.Avatar && _players.All(x => x.Avatar != avatar)) p.Avatar = avatar!;
            MarkDirty();
            Changed();
            return true;
        }
    }

    public IReadOnlyList<string> TakenAvatars()
    {
        lock (_sync) return _players.Select(p => p.Avatar).ToList();
    }

    // ---------------------------------------------------------------- flow

    public string? Configure(Guid byPlayer, IReadOnlyList<string>? playlist, Pace? pace, bool? doubleFinale = null, bool? surprises = null, Ending? ending = null)
    {
        lock (_sync)
        {
            if (HeadElf()?.Id != byPlayer) return $"Only the {Host} can change the party.";
            if (Stage != RoomStage.Lobby) return "The party has already started.";
            if (playlist is not null)
            {
                var valid = playlist.Where(_catalog.Contains).Where(Offered).Take(MaxRounds).ToList();
                if (valid.Count == 0) return "Pick at least one game.";
                _playlist = valid;
            }
            if (pace is not null) Pace = pace.Value;
            if (doubleFinale is not null) DoubleFinale = doubleFinale.Value;
            if (surprises is not null) Surprises = surprises.Value;
            if (ending is not null) Ending = ending.Value;
            MarkDirty();
            Changed();
            return null;
        }
    }

    public string? StartGame(Guid byPlayer)
    {
        lock (_sync)
        {
            Touch();
            if (HeadElf()?.Id != byPlayer) return $"Only the {Host} can start the party.";
            if (Stage != RoomStage.Lobby) return "Already started.";
            if (_playlist.Count == 0) return "Pick at least one game.";
            foreach (var p in _players) p.Score = 0;
            _tally.Clear();
            _awards = [];
            EditionLocked = true;
            _observer.GameStarted(this, _players.ToList(), _playlist.ToList());
            _roundIndex = -1;
            BeginNextRound();
            return null;
        }
    }

    /// <summary>Head Elf's big "Next" button: skips intro/results, or skips the current game phase.</summary>
    public string? Advance(Guid byPlayer)
    {
        lock (_sync)
        {
            Touch();
            if (HeadElf()?.Id != byPlayer) return $"Only the {Host} can do that.";
            if (_clock.Stopped) return "The party is paused.";
            if (WaitingForWhistle) return "Enter the final score first, or call off the predictions.";
            AdvanceCore();
            return null;
        }
    }

    /// <summary>The TV can also press "Next" (handy with a keyboard or remote).</summary>
    public void HostAdvance()
    {
        lock (_sync) { Touch(); AdvanceCore(); }
    }

    private void AdvanceCore()
    {
        if (_clock.Stopped) return; // the TV's own Next button
        switch (Stage)
        {
            case RoomStage.RoundIntro: StartModule(); break;
            case RoomStage.Playing: _module?.Skip(); AfterModuleChange(); break;
            case RoomStage.RoundResults: BeginNextRound(); break;
        }
    }

    public string? PlayAgain(Guid byPlayer)
    {
        lock (_sync)
        {
            if (HeadElf()?.Id != byPlayer) return $"Only the {Host} can do that.";
            if (Stage != RoomStage.Finished) return "The party is still going!";
            ResetToLobby();
            return null;
        }
    }

    /// <summary>Head Elf ends the party early (everyone to the podium).</summary>
    public string? EndGame(Guid byPlayer)
    {
        lock (_sync)
        {
            if (HeadElf()?.Id != byPlayer) return $"Only the {Host} can do that.";
            if (Stage is RoomStage.Lobby or RoomStage.Finished) return null;
            if (_clock.Stopped) Resume();
            // Ending it again while it waits for the final whistle means: don't wait.
            if (WaitingForWhistle) { _pool = null; FinishGame(); return null; }
            if (Stage == RoomStage.Playing) EndRound();
            FinishOrWait();
            return null;
        }
    }

    private void ResetToLobby()
    {
        Stage = RoomStage.Lobby;
        GameId = Guid.NewGuid();
        _roundIndex = -1;
        _module = null;
        _ctx = null;
        _stageEndsAt = null;
        _roundPoints.Clear();
        foreach (var p in _players) p.Score = 0;
        _tally.Clear();
        ResetSurprises();
        _spotlight.Clear();
        _pool = null;
        _ending = false;
        GamesFollowParty(untouched: false); // the crown may have been taken away mid-party
        _awards = [];
        MarkDirty();
        Changed();
    }

    public void PlayerAction(Guid playerId, string action, JsonElement data)
    {
        lock (_sync)
        {
            Touch();
            var p = _players.FirstOrDefault(x => x.Id == playerId);
            if (p is null || Stage != RoomStage.Playing || _clock.Stopped || _module is null || _ctx is null) return;
            if (!_ctx.IsParticipant(p)) return;
            _module.OnAction(p, action, data);
            AfterModuleChange();
        }
    }

    // ---------------------------------------------------------------- party awards

    private sealed record PartyAward(string Icon, string Title, string Why, Player Player);
    /// <summary>An award as it was given, for saving with the party (#239).</summary>
    public sealed record GivenAward(Guid PlayerId, string Icon, string Title, string Why);

    /// <summary>The awards handed out at the end (empty until the party is finished).</summary>
    public IReadOnlyList<GivenAward> GivenAwards
    {
        get { lock (_sync) return Stage == RoomStage.Finished ? _awards.Select(a => new GivenAward(a.Player.Id, a.Icon, a.Title, a.Why)).ToList() : []; }
    }
    /// <summary>Id = the award's key in the edition's "awards" (its icon, title and why).</summary>
    private sealed record AwardRule(string Id, string[] Reasons, bool ByPoints);

    /// <summary>Superlatives handed out at the podium, from how each player actually scored. One per player.</summary>
    private static readonly AwardRule[] AwardRules =
    [
        new("disguise", ["fooled-someone", "fooled", "escaped", "dodged"], true),
        new("sleuth", ["spotted", "found-truth"], false),
        new("encyclopedia", ["quiz-correct"], false),
        new("picasso", ["drawing-guessed"], false),
        new("herd", ["herd", "with-the-crowd", "pack"], false),
        new("deadeye", ["drop"], true),
        new("saver", ["savings"], true),
        new("tapper", ["snowball"], true),
        new("sorter", ["sort"], true),
        new("estimator", ["estimate"], true),
        new("dud", ["coal"], false),
    ];

    private const int MaxAwards = 6;
    private readonly Dictionary<Guid, Dictionary<string, (int Count, int Points)>> _tally = [];
    private List<PartyAward> _awards = [];

    private List<PartyAward> ComputeAwards()
    {
        var given = new List<PartyAward>();
        var taken = new HashSet<Guid>();
        // The guest's award is on top of any they earn, so it never costs them one.
        if (Guest is { } guest) given.Add(Superlative("guest", guest));
        foreach (var rule in AwardRules)
        {
            if (given.Count >= MaxAwards) break;
            var best = _players
                .Where(p => !taken.Contains(p.Id) && _tally.ContainsKey(p.Id))
                .Select(p => (p, score: rule.Reasons.Sum(r => _tally[p.Id].TryGetValue(r, out var v) ? (rule.ByPoints ? v.Points : v.Count) : 0)))
                .Where(x => rule.Id == "dud" ? _tally[x.p.Id].ContainsKey("coal") : x.score > 0)
                .OrderByDescending(x => Math.Abs(x.score)).ThenBy(x => x.p.JoinOrder)
                .FirstOrDefault();
            if (best.p is null) continue;
            given.Add(Superlative(rule.Id, best.p));
            taken.Add(best.p.Id);
        }
        return given;
    }

    private PartyAward Superlative(string id, Player player)
    {
        var text = Edition.Awards.TryGetValue(id, out var t) ? t : EditionCatalog.Shared.Default.Awards[id];
        return new PartyAward(text.Icon, text.Title, text.Why, player);
    }

    private object? AwardsView() => Stage == RoomStage.Finished
        ? _awards.Select(a => new { icon = a.Icon, title = a.Title, why = a.Why, player = new { id = a.Player.Id, name = a.Player.Name, avatar = a.Player.Avatar } })
        : null;

    // ---------------------------------------------------------------- news & notes

    public const int MaxNoteLength = 80;
    public static readonly TimeSpan NoteCooldown = TimeSpan.FromSeconds(8);
    private const int NewsKept = 14;
    private const int InboxKept = 6;

    private sealed record NewsItem(long Id, string Kind, string Text, string? Avatar);
    private sealed record Note(long Id, object? From, string Text, bool ToAll);

    private readonly List<NewsItem> _news = [];
    private readonly Dictionary<Guid, List<Note>> _inbox = [];
    private readonly Dictionary<Guid, DateTimeOffset> _lastNote = [];
    private Dictionary<Guid, int> _ranksBeforeRound = [];
    private long _newsSeq;

    private void AddNews(string kind, string text, string? avatar)
    {
        _news.Add(new NewsItem(++_newsSeq, kind, text, avatar));
        if (_news.Count > NewsKept) _news.RemoveAt(0);
        PingOnNews(kind, text, avatar);
        MarkDirty();
    }

    private Dictionary<Guid, int> RankMap() => Ranking().Select((p, i) => (p, i)).ToDictionary(x => x.p.Id, x => x.i + 1);

    /// <summary>Live "North Pole News" headlines about how the round changed the standings.</summary>
    private void RoundHeadlines()
    {
        if (ScoresHidden) return; // leads, climbs, hauls and shutouts are all standings
        var gameName = _module is null ? "that game" : Edition.Skin(_module.Info).Name;
        var after = RankMap();
        var leader = Ranking().FirstOrDefault();
        var prevLeader = _ranksBeforeRound.FirstOrDefault(kv => kv.Value == 1).Key;
        if (leader is { Score: > 0 } && leader.Id != prevLeader && _roundIndex > 0)
            AddNews("lead", $"👑 {leader.Name} takes the lead after {gameName}!", leader.Avatar);

        var climber = _players
            .Where(p => _ranksBeforeRound.ContainsKey(p.Id) && after.ContainsKey(p.Id))
            .Select(p => (p, jump: _ranksBeforeRound[p.Id] - after[p.Id]))
            .Where(x => x.jump >= 2)
            .OrderByDescending(x => x.jump).FirstOrDefault();
        if (climber.p is { } c)
            AddNews("climb", $"⬆️ {c.Name} rockets from #{_ranksBeforeRound[c.Id]} to #{after[c.Id]}!", c.Avatar);

        var haul = _players.Select(p => (p, pts: _roundPoints.GetValueOrDefault(p.Id))).OrderByDescending(x => x.pts).FirstOrDefault();
        if (haul.p is { } h && haul.pts > 0)
            AddNews("haul", $"💰 {h.Name} bagged {haul.pts:N0} points in {gameName}", h.Avatar);

        var shutout = _players.Where(p => p.Connected && _ranksBeforeRound.ContainsKey(p.Id) && _roundPoints.GetValueOrDefault(p.Id) == 0).ToList();
        if (shutout.Count == 1 && _players.Count >= 3)
            AddNews("oops", Edition.Say("news.oops", ("name", shutout[0].Name), ("game", gameName)), shutout[0].Avatar);
    }

    /// <summary>
    /// A Holiday Note: to one player (null = everyone), optionally anonymous. Notes to everyone
    /// become breaking news on the TV ticker; private notes land in the recipient's phone inbox.
    /// Returns an error message, or null on success.
    /// </summary>
    public string? SendNote(Guid fromId, Guid? toId, string? text, bool anonymous)
    {
        lock (_sync)
        {
            Touch();
            if (CheckNote(fromId, ref text, out var from) is { } error) return error;
            var sender = Sender(from!, anonymous);

            if (toId is null)
            {
                AddNews(anonymous ? "anon" : "note", anonymous ? Edition.Say("news.anon", ("text", text)) : $"{Edition.Word("notesIcon")} {from!.Name}: {text}", anonymous ? null : from!.Avatar);
                _pendingHostEvents.Add(new RoomEvent("cue", "pop"));
                foreach (var p in _players.Where(p => p.Id != fromId)) Deliver(p.Id, new Note(_newsSeq, sender, text!, true));
            }
            else
            {
                var to = _players.FirstOrDefault(p => p.Id == toId);
                if (to is null || to.Id == fromId) return "Pick someone else to send it to.";
                Deliver(to.Id, new Note(++_newsSeq, sender, text!, false));
            }
            _lastNote[fromId] = _wall.Now;
            MarkDirty();
            return null;
        }
    }

    /// <summary>The rules every note follows: from a player, not empty, cut to length, and not too soon after their last.</summary>
    private string? CheckNote(Guid fromId, ref string? text, out Player? from)
    {
        from = _players.FirstOrDefault(p => p.Id == fromId);
        if (from is null) return "You're not in this party.";
        text = (text ?? "").Trim();
        if (text.Length == 0) return "Write something first!";
        if (text.Length > MaxNoteLength) text = text[..MaxNoteLength];
        return _lastNote.TryGetValue(fromId, out var last) && _wall.Now - last < NoteCooldown ? Edition.Word("noteSlow") : null;
    }

    private static object? Sender(Player from, bool anonymous) => anonymous ? null : new { id = from.Id, name = from.Name, avatar = from.Avatar };

    private void Deliver(Guid to, Note note)
    {
        if (!_inbox.TryGetValue(to, out var list)) _inbox[to] = list = [];
        list.Add(note);
        if (list.Count > InboxKept) list.RemoveAt(0);
    }

    /// <summary>Emoji a player can float up the TV at any time (the edition's set).</summary>
    public IReadOnlyList<string> Reactions => Edition.Reactions;
    private static readonly TimeSpan ReactionCooldown = TimeSpan.FromMilliseconds(600);
    private readonly Dictionary<Guid, DateTimeOffset> _lastReaction = [];

    /// <summary>Relays a reaction to the TV as an ephemeral event. Rate-limited per player; not stored.</summary>
    public bool React(Guid playerId, string emoji)
    {
        lock (_sync)
        {
            if (!Reactions.Contains(emoji)) return false;
            var p = _players.FirstOrDefault(x => x.Id == playerId);
            if (p is null) return false;
            var now = _wall.Now;
            if (_lastReaction.TryGetValue(p.Id, out var last) && now - last < ReactionCooldown) return false;
            _lastReaction[p.Id] = now;
            _pendingHostEvents.Add(new RoomEvent("react", new { emoji, avatar = p.Avatar, name = p.Name }));
            return true;
        }
    }

    public void Tick()
    {
        lock (_sync)
        {
            if (_clock.Stopped) return;
            var now = _clock.Now;
            switch (Stage)
            {
                case RoomStage.RoundIntro when _stageEndsAt <= now:
                    StartModule();
                    break;
                case RoomStage.Playing:
                    _module?.Tick();
                    AfterModuleChange();
                    break;
                case RoomStage.RoundResults when _stageEndsAt <= now:
                    BeginNextRound();
                    break;
            }
        }
    }

    /// <summary>How long this game's rules stay up: the admin's setting for it, or the default.</summary>
    private TimeSpan IntroFor(string gameId)
    {
        var s = Games.GameCatalog.IntroSetting;
        return TimeSpan.FromSeconds(_settings.For(gameId).TryGetValue(s.Key, out var v) ? Math.Clamp(v, s.Min, s.Max) : s.Default);
    }

    private void BeginNextRound()
    {
        if (_ending || _roundIndex + 1 >= _playlist.Count && Unsettled)
        {
            FinishOrWait();
            return;
        }
        _roundIndex++;
        if (_roundIndex >= _playlist.Count)
        {
            FinishGame();
            return;
        }
        Stage = RoomStage.RoundIntro;
        _stageEndsAt = _clock.Now + IntroFor(_playlist[_roundIndex]);
        _module = null;
        _roundPoints.Clear();
        if (IsFinaleRound) AddNews("double", "🔥 FINAL GAME: every point counts DOUBLE! Anything can happen…", null);
        SurprisesAtIntro();
        Cue("intro");
        MarkDirty();
        Changed();
    }

    private void StartModule()
    {
        var gameId = _playlist[_roundIndex];
        var participants = _players.ToList();
        _module = _catalog.Create(gameId);
        _ctx = new RoundContext(
            participants,
            _clock,
            _random,
            Pace == Pace.Relaxed || Occasion is { Relaxed: true } ? 1.5 : 1.0,
            award: (p, pts, reason) => Award(p, pts, reason),
            hostEvent: (name, payload) => _pendingHostEvents.Add(new RoomEvent(name, payload)),
            markDirty: MarkDirty,
            drawContent: DrawContent,
            settings: _settings.For(gameId),
            word: Edition.Word,
            guest: Guest,
            familyFacts: _facts,
            factsAuthor: FactsAuthor);
        _module.Attach(_ctx);
        _ranksBeforeRound = RankMap();
        _roundStartScores = _players.ToDictionary(p => p.Id, p => p.Score);
        _roundStartTally = _tally.ToDictionary(kv => kv.Key, kv => new Dictionary<string, (int, int)>(kv.Value));
        Stage = RoomStage.Playing;
        Changed();
        _stageEndsAt = null;
        _observer.RoundStarted(this, _roundIndex, gameId);
        _module.Start();
        MarkDirty();
        AfterModuleChange();
    }

    private void AfterModuleChange()
    {
        if (Stage == RoomStage.Playing && _module is { IsFinished: true }) EndRound();
    }

    private void EndRound()
    {
        if (_module is not null) _observer.RoundEnded(this, _roundIndex, _module.Info.Id);
        Stage = RoomStage.RoundResults;
        _stageEndsAt = _clock.Now + ResultsDuration;
        BatchWhispers();
        RoundHeadlines();
        SurprisesAfterRound(_ranksBeforeRound);
        FlushWhispers();
        Cue("results");
        MarkDirty();
        Changed();
    }

    private void FinishGame()
    {
        Stage = RoomStage.Finished;
        _ending = false;
        _stageEndsAt = null;
        _module = null;
        Cue("finale");
        _awards = ScoresHidden ? AwardsForEveryone() : ComputeAwards();
        _mission = null;
        BatchWhispers();
        foreach (var a in _awards) AddNews("award", $"{a.Icon} {a.Title}: {a.Player.Name}! {a.Why}", a.Player.Avatar);
        if (!ScoresHidden && Ranking().FirstOrDefault() is { Score: > 0 } champ) AddNews("win", Edition.Say("news.win", ("name", champ.Name), ("score", champ.Score.ToString("N0", System.Globalization.CultureInfo.InvariantCulture))), champ.Avatar);
        FlushWhispers();
        _observer.GameEnded(this, Ranking());
        MarkDirty();
        Changed();
    }

    /// <summary>When on, the last game of a multi-game party scores double.</summary>
    public bool DoubleFinale { get; private set; } = true;

    // An everyone-wins party has no standings to shake up, so no double-points finale.
    private bool IsFinaleRound => DoubleFinale && !ScoresHidden && _playlist.Count > 1 && _roundIndex == _playlist.Count - 1;

    private const string SideBetReason = "side-bet", GiftReason = "mystery-gift", MissionReason = "mission", PredictionReason = "prediction";

    /// <summary>Points that aren't from playing the game they arrived during, so records don't credit them to it.</summary>
    public static readonly string[] BonusReasons = [SideBetReason, GiftReason, MissionReason, PredictionReason];

    private void Award(Player p, int points, string reason)
    {
        if (IsFinaleRound) points *= 2;
        if (!_tally.TryGetValue(p.Id, out var t)) _tally[p.Id] = t = [];
        var (count, sum) = t.GetValueOrDefault(reason);
        t[reason] = (count + 1, sum + points);
        p.Score += points;
        _roundPoints[p.Id] = _roundPoints.GetValueOrDefault(p.Id) + points;
        _observer.PointsAwarded(this, _roundIndex, _module?.Info.Id ?? "", p, points, reason);
        MarkDirty();
    }

    private IReadOnlyList<ContentItem> DrawContent(string gameType, int count)
    {
        // This edition's content first; a game added from another edition falls back to its own content.
        var pool = ContentPool(gameType, Occasion);
        var fresh = pool.Where(i => !_usedContent.Contains(i.Id)).ToList();
        if (fresh.Count < count)
        {
            // Out of unseen content: allow repeats rather than run short.
            foreach (var i in pool) _usedContent.Remove(i.Id);
            fresh = pool.ToList();
        }
        var picked = Pick(fresh, count);
        foreach (var i in picked) _usedContent.Add(i.Id);
        if (picked.Count > 0) _observer.ContentDrawn(this, picked.Select(i => i.Id).ToList());
        return picked;
    }

    private IReadOnlyList<Player> Ranking() => _players.OrderByDescending(p => p.Score).ThenBy(p => p.JoinOrder).ToList();

    // ---------------------------------------------------------------- views

    /// <summary>Returns a snapshot if anything changed since the last call (or if forced).</summary>
    public RoomSnapshot? TakeSnapshot(bool force = false)
    {
        lock (_sync)
        {
            if (!_dirty && !force && _pendingHostEvents.Count == 0) return null;
            var events = _pendingHostEvents.ToList();
            _pendingHostEvents.Clear();
            if (!_dirty && !force) return new RoomSnapshot(_version, null, new Dictionary<Guid, object>(), events);
            _dirty = false;
            _version++;
            var views = _players.ToDictionary(p => p.Id, p => BuildPlayerView(p));
            return new RoomSnapshot(_version, BuildHostView(), views, events);
        }
    }

    public object HostView() { lock (_sync) return BuildHostView(); }

    /// <summary>On-demand data from the running game (e.g. "strokes" for a reconnecting TV).</summary>
    public object? QueryRound(string what)
    {
        lock (_sync) return Stage == RoomStage.Playing ? _module?.Query(what) : null;
    }

    public object? PlayerView(Guid playerId)
    {
        lock (_sync)
        {
            var p = _players.FirstOrDefault(x => x.Id == playerId);
            return p is null ? null : BuildPlayerView(p);
        }
    }

    private object BuildHostView()
    {
        var headElf = HeadElf();
        return new
        {
            roomCode = Code,
            gameId = GameId,
            stage = Stage.ToString().ToLowerInvariant(),
            version = _version,
            serverNow = _clock.Now.ToUnixTimeMilliseconds(),
            stageEndsAt = _stageEndsAt?.ToUnixTimeMilliseconds() ?? 0,
            // The full length of the rules screen, for the TV's progress bar.
            introSeconds = Stage == RoomStage.RoundIntro && _roundIndex >= 0 && _roundIndex < _playlist.Count ? IntroFor(_playlist[_roundIndex]).TotalSeconds : 0,
            pace = Pace.ToString().ToLowerInvariant(),
            doubleFinale = DoubleFinale,
            finale = IsFinaleRound,
            ending = Ending.ToString().ToLowerInvariant(),
            maxPlayers = MaxPlayers,
            players = _players.OrderBy(p => p.JoinOrder).Select(p => new
            {
                id = p.Id,
                name = p.Name,
                avatar = p.Avatar,
                score = ScoresHidden ? 0 : p.Score,
                roundPoints = ScoresHidden ? 0 : _roundPoints.GetValueOrDefault(p.Id),
                connected = p.Connected,
                isHeadElf = headElf?.Id == p.Id,
            }),
            ranking = ScoresHidden ? _players.OrderBy(p => p.JoinOrder).Select(p => p.Id) : Ranking().Select(p => p.Id),
            playlist = _playlist.Select(Info),
            edition = Edition.Id,
            occasion = OccasionView(),
            roundIndex = _roundIndex,
            game = CurrentGameInfo(),
            phase = _module?.Phase,
            phaseEndsAt = _module?.VisiblePhaseEndsAt?.ToUnixTimeMilliseconds() ?? 0,
            round = Stage == RoomStage.Playing ? _module?.HostView() : null,
            news = _news.Select(n => new { id = n.Id, kind = n.Kind, text = n.Text, avatar = n.Avatar }),
            awards = AwardsView(),
            guestId = Guest?.Id,
            champion = ChampionView(),
            spotlight = SpotlightView(),
            paused = PausedView(),
            predictions = PredictionsView(null),
            surprises = SurprisesHostView(),
        };
    }

    private object BuildPlayerView(Player p)
    {
        var headElf = HeadElf();
        var isHeadElf = headElf?.Id == p.Id;
        var participant = _ctx?.IsParticipant(p) ?? false;
        var rank = ScoresHidden ? 0 : Ranking().ToList().IndexOf(p) + 1;
        return new
        {
            roomCode = Code,
            stage = Stage.ToString().ToLowerInvariant(),
            version = _version,
            serverNow = _clock.Now.ToUnixTimeMilliseconds(),
            stageEndsAt = _stageEndsAt?.ToUnixTimeMilliseconds() ?? 0,
            pace = Pace.ToString().ToLowerInvariant(),
            doubleFinale = DoubleFinale,
            finale = IsFinaleRound,
            ending = Ending.ToString().ToLowerInvariant(),
            you = new { id = p.Id, name = p.Name, avatar = p.Avatar, score = ScoresHidden ? 0 : p.Score, rank, roundPoints = ScoresHidden ? 0 : _roundPoints.GetValueOrDefault(p.Id), isHeadElf },
            headElfName = headElf?.Name,
            playerCount = _players.Count,
            players = _players.OrderBy(x => x.JoinOrder).Select(x => new { id = x.Id, name = x.Name, avatar = x.Avatar, connected = x.Connected }),
            playlist = _playlist,
            catalog = isHeadElf && Stage == RoomStage.Lobby ? LobbyCatalog() : null,
            edition = Edition.Id,
            editionChoice = isHeadElf && Stage == RoomStage.Lobby ? EditionChoiceView() : null,
            occasion = OccasionView(),
            occasionChoice = isHeadElf && Stage == RoomStage.Lobby ? OccasionChoiceView() : null,
            familyFacts = isHeadElf && Stage == RoomStage.Lobby ? FamilyFactsView(p) : null,
            roundIndex = _roundIndex,
            roundCount = _playlist.Count,
            game = CurrentGameInfo(),
            phase = _module?.Phase,
            phaseEndsAt = _module?.VisiblePhaseEndsAt?.ToUnixTimeMilliseconds() ?? 0,
            spectating = Stage == RoomStage.Playing && !participant,
            round = Stage == RoomStage.Playing && participant ? _module?.PlayerView(p) : null,
            inbox = _inbox.TryGetValue(p.Id, out var inbox) ? inbox.Select(n => new { id = n.Id, from = n.From, text = n.Text, toAll = n.ToAll }) : null,
            awards = AwardsView(),
            guestId = Guest?.Id,
            champion = ChampionView(),
            paused = PausedView(),
            predictions = PredictionsView(p),
            canPredict = isHeadElf && _clock.Stopped && _pool is null && Occasion is { Predictions: true },
            // Phones count by the party's clock, which stands still in a pause; the server checks real time anyway.
            noteCooldownUntil = !_clock.Stopped && _lastNote.TryGetValue(p.Id, out var ln) ? (_clock.Now + (ln + NoteCooldown - _wall.Now)).ToUnixTimeMilliseconds() : 0,
            surprises = SurprisesPlayerView(p, isHeadElf),
        };
    }

    private GameInfo? CurrentGameInfo() =>
        _roundIndex >= 0 && _roundIndex < _playlist.Count ? Info(_playlist[_roundIndex]) : null;

    // ---------------------------------------------------------------- save & restore

    /// <summary>The state to save. Mid-game rounds are saved as their intro with pre-round scores.</summary>
    public RoomState ExportState()
    {
        lock (_sync)
        {
            var midRound = Stage == RoomStage.Playing;
            var tally = midRound ? _roundStartTally : _tally;
            return new RoomState
            {
                Code = Code,
                HostToken = HostToken,
                WatchToken = WatchToken,
                GameId = GameId,
                CreatedAt = CreatedAt,
                Stage = midRound ? RoomStage.RoundIntro : Stage,
                Pace = Pace,
                PartyEnding = Ending,
                DoubleFinale = DoubleFinale,
                Surprises = Surprises,
                Edition = Edition.Id,
                Occasion = Occasion?.Id,
                EditionLocked = EditionLocked,
                Playlist = _playlist.ToList(),
                RoundIndex = _roundIndex,
                JoinCounter = _joinCounter,
                Players = _players.Select(p => new PlayerState(p.Id, p.Token, p.Name, p.Avatar, p.JoinOrder,
                    midRound ? _roundStartScores.GetValueOrDefault(p.Id) : p.Score, p.JoinedAt, p.ProfileId)).ToList(),
                News = _news.Select(n => new NewsState(n.Id, n.Kind, n.Text, n.Avatar)).ToList(),
                NewsSeq = _newsSeq,
                Tally = tally.SelectMany(kv => kv.Value.Select(r => new TallyState(kv.Key, r.Key, r.Value.Count, r.Value.Points))).ToList(),
                UsedContent = _usedContent.ToList(),
                Guest = Guest?.Id,
                Champions = _champions.Values.ToList(),
                FamilyFacts = _facts.ToList(),
                FactsAuthor = _factsAuthor,
                Paused = _clock.Stopped,
                Ending = _ending,
                Predictions = ExportPredictions(),
                Spotlight = _spotlight.Select(s => new ShoutoutState(s.Id, s.From, s.Avatar, s.Text)).ToList(),
            };
        }
    }

    /// <summary>Rebuilds a saved room. Everyone starts disconnected and rejoins with their saved tokens.</summary>
    public static Room Restore(RoomState state, GameCatalog catalog, IClock clock, IContentSource content, IRoomObserver? observer = null, IGameSettingsSource? settings = null)
    {
        var room = new Room(state.Code, catalog, clock, content, observer, settings: settings, edition: EditionCatalog.Shared.Get(state.Edition));
        lock (room._sync)
        {
            room.HostToken = state.HostToken;
            if (!string.IsNullOrEmpty(state.WatchToken)) room.WatchToken = state.WatchToken; // older saves keep the new one
            room.GameId = state.GameId;
            room.CreatedAt = state.CreatedAt;
            room.Pace = state.Pace;
            room.DoubleFinale = state.DoubleFinale;
            room.Ending = state.PartyEnding;
            room.Surprises = state.Surprises;
            room.Occasion = room.Edition.Occasions.FirstOrDefault(o => o.Id == state.Occasion) ?? room.Occasion;
            // Saves from before editions are Christmas parties, already under way unless still in the lobby.
            room.EditionLocked = state.EditionLocked || state.Stage != RoomStage.Lobby;
            var playlist = state.Playlist.Where(catalog.Contains).ToList();
            room._playlist = playlist.Count > 0 ? playlist : room.LineUp();
            room._joinCounter = state.JoinCounter;
            foreach (var p in state.Players.OrderBy(p => p.JoinOrder).Take(MaxPlayers))
                room._players.Add(new Player
                {
                    Id = p.Id, Token = p.Token, Name = p.Name, Avatar = p.Avatar, JoinOrder = p.JoinOrder,
                    Score = p.Score, JoinedAt = p.JoinedAt, ProfileId = p.ProfileId, Connected = false,
                });
            room._guestId = state.Guest;
            foreach (var c in state.Champions) room._champions[c.Edition] = c;
            room._facts = state.FamilyFacts.Take(MaxFacts).ToList();
            room._factsAuthor = state.FactsAuthor;
            room.RestorePredictions(state.Predictions);
            foreach (var s in state.Spotlight) room._spotlight.Add(new Shoutout(s.Id, s.From, s.Avatar, s.Text));
            foreach (var n in state.News) room._news.Add(new NewsItem(n.Id, n.Kind, n.Text, n.Avatar));
            room._newsSeq = state.NewsSeq;
            foreach (var t in state.Tally)
            {
                if (!room._tally.TryGetValue(t.PlayerId, out var d)) room._tally[t.PlayerId] = d = [];
                d[t.Reason] = (t.Count, t.Points);
            }
            foreach (var id in state.UsedContent) room._usedContent.Add(id);

            // Changes to the playlist (a game removed) could leave the index past the end.
            room._roundIndex = Math.Min(state.RoundIndex, room._playlist.Count - 1);
            var now = clock.Now;
            switch (state.Stage)
            {
                case RoomStage.RoundIntro or RoomStage.Playing when room._roundIndex >= 0:
                    room.Stage = RoomStage.RoundIntro;
                    room._stageEndsAt = now + room.IntroFor(room._playlist[room._roundIndex]) + TimeSpan.FromSeconds(20); // time for phones to reconnect
                    break;
                case RoomStage.RoundResults when room._roundIndex >= 0:
                    room.Stage = RoomStage.RoundResults;
                    room._ending = state.Ending;
                    room._stageEndsAt = room.WaitingForWhistle ? null : now + ResultsDuration + TimeSpan.FromSeconds(20);
                    break;
                case RoomStage.Finished:
                    room.Stage = RoomStage.Finished;
                    room._awards = room.ComputeAwards();
                    break;
                default:
                    room.Stage = RoomStage.Lobby;
                    room._roundIndex = -1;
                    break;
            }
            if (room.Stage != RoomStage.Lobby && room.Stage != RoomStage.Finished)
                room.AddNews("restored", room.Edition.Word("news.restored"), null);
            if (state.Paused && room.Stage is RoomStage.RoundIntro or RoomStage.RoundResults) room._clock.Stop();
            room.LastActivity = now;
            room._stateVersion = 0;
            room.MarkDirty();
        }
        return room;
    }

    // ---------------------------------------------------------------- helpers

    private void Cue(string sound) => _pendingHostEvents.Add(new RoomEvent("cue", sound));

    private void MarkDirty() => _dirty = true;

    private void Changed() => _stateVersion++;

    private void Touch() => LastActivity = _wall.Now;

    private static string CleanName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var chars = name.Trim().Where(c => !char.IsControl(c)).ToArray();
        var s = System.Text.RegularExpressions.Regex.Replace(new string(chars), @"\s+", " ");
        var info = new System.Globalization.StringInfo(s);
        return info.LengthInTextElements > MaxNameLength ? info.SubstringByTextElements(0, MaxNameLength).Trim() : s;
    }

    private string UniqueName(string name, Player? self = null)
    {
        var candidate = name;
        for (var n = 2; _players.Any(p => p != self && p.Name.Equals(candidate, StringComparison.OrdinalIgnoreCase)); n++)
            candidate = $"{name} {n}";
        return candidate;
    }

    private string PickAvatar(string? requested)
    {
        var taken = _players.Select(p => p.Avatar).ToHashSet();
        if (Edition.IsAvatar(requested) && !taken.Contains(requested!)) return requested!;
        return Edition.Avatars.FirstOrDefault(a => !taken.Contains(a)) ?? Edition.Avatars[0];
    }

    private static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
}
