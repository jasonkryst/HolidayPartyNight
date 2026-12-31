namespace NorthPole.Data.Entities;

/// <summary>Someone who can log into /admin.</summary>
public sealed class AdminUser
{
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>Stored lower-case; unique.</summary>
    public required string Username { get; set; }
    public required string PasswordHash { get; set; }
    /// <summary>Copied into sign-in cookies. Changing it signs the admin out everywhere.</summary>
    public Guid SecurityStamp { get; set; } = Guid.NewGuid();
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastLoginAt { get; set; }
    /// <summary>Two-step sign-in: the authenticator app's secret, encrypted. Set during setup, before it's on.</summary>
    public string? MfaSecret { get; set; }
    /// <summary>When two-step sign-in was turned on; null = off.</summary>
    public DateTimeOffset? MfaEnabledAt { get; set; }
    /// <summary>The time step of the last app code used, so no code works twice.</summary>
    public long? MfaLastStep { get; set; }
}

/// <summary>An unused recovery code (hashed). Using one deletes it.</summary>
public sealed class AdminRecoveryCode
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AdminUserId { get; set; }
    public required string CodeHash { get; set; }
}

/// <summary>Key/value settings editable at runtime (e.g. the host PIN hash).</summary>
public sealed class AppSetting
{
    public required string Key { get; set; }
    public required string Value { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>A question / prompt for one game type. See NorthPole.Core.Content.ContentItem for field meanings.</summary>
public sealed class ContentEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string GameType { get; set; }
    public required string Prompt { get; set; }
    public string? Answer { get; set; }
    public List<string> Alternates { get; set; } = [];
    public string? Note { get; set; }
    public List<string> Tags { get; set; } = [];
    /// <summary>Editions that may use this item ("christmas", "party-night"…). Empty = every edition.</summary>
    public List<string> Editions { get; set; } = [];
    public bool Enabled { get; set; } = true;
    /// <summary>"seed" or "admin".</summary>
    public string Source { get; set; } = "admin";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>One play-through of a party (a room can host several via "play again").</summary>
public sealed class GameRecord
{
    public Guid Id { get; set; }
    public required string RoomCode { get; set; }
    /// <summary>"playing", "finished" or "abandoned".</summary>
    public string Status { get; set; } = "playing";
    public List<string> Playlist { get; set; } = [];
    public string Pace { get; set; } = "normal";
    /// <summary>The party's edition (theme), e.g. "christmas".</summary>
    public string Edition { get; set; } = "christmas";
    /// <summary>What the party was for, e.g. "birthday". Null for editions without occasions and older parties.</summary>
    public string? Occasion { get; set; }
    /// <summary>"podium", or "everyone" for a no-losers party (#247): saved without ranks, and left out of the Hall of Fame.</summary>
    public string Ending { get; set; } = "podium";
    /// <summary>The content items its games drew, so the same players don't get them again soon.</summary>
    public List<Guid> ContentIds { get; set; } = [];
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? EndedAt { get; set; }
    public List<GamePlayerRecord> Players { get; set; } = [];
    public List<GameRoundRecord> Rounds { get; set; } = [];
}

public sealed class GamePlayerRecord
{
    public long Id { get; set; }
    public Guid GameId { get; set; }
    public Guid PlayerId { get; set; }
    public required string Name { get; set; }
    public required string Avatar { get; set; }
    public int Score { get; set; }
    /// <summary>The phone's long-lived profile id (same person across parties), if it sent one.</summary>
    public Guid? ProfileId { get; set; }
    /// <summary>Final placing (1 = winner); null until the game ends.</summary>
    public int? Rank { get; set; }
    public DateTimeOffset JoinedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>An award handed out at a party's end (#239), so its certificate can be printed later from the player's record.</summary>
public sealed class GameAwardRecord
{
    public long Id { get; set; }
    public Guid GameId { get; set; }
    /// <summary>The seat (game_players.PlayerId) it went to; the name is on that seat.</summary>
    public Guid PlayerId { get; set; }
    public required string Icon { get; set; }
    public required string Title { get; set; }
    public required string Why { get; set; }
}

public sealed class GameRoundRecord
{
    public long Id { get; set; }
    public Guid GameId { get; set; }
    public int RoundIndex { get; set; }
    public required string GameType { get; set; }
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? EndedAt { get; set; }
}

/// <summary>Every individual award of points, for history and future stats.</summary>
public sealed class ScoreEventRecord
{
    public long Id { get; set; }
    public Guid GameId { get; set; }
    public Guid PlayerId { get; set; }
    public int RoundIndex { get; set; }
    public required string GameType { get; set; }
    public int Points { get; set; }
    public required string Reason { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>One stored log entry (warnings, errors, admin actions, party events, phone reports). Kept per the log retention setting.</summary>
public sealed class LogRecord
{
    public long Id { get; set; }
    public DateTimeOffset Time { get; set; }
    public required string Level { get; set; }
    public required string Category { get; set; }
    public required string Message { get; set; }
    public string? Exception { get; set; }
}

/// <summary>A live room's saved state (JSON of NorthPole.Core.Rooms.RoomState), so parties survive restarts.</summary>
public sealed class RoomSnapshotRecord
{
    public required string Code { get; set; }
    public required string State { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
