# Adding a game

A game is **one C# class** (the rules) and **one TSX file** (its TV and phone views), plus optional starter content. Nothing else in the engine changes.

## 1. Server: the rules

Create `src/server/NorthPole.Core/Games/<Name>/<Name>Game.cs`:

```csharp
public sealed class IcicleRaceGame : GameModule
{
    public const string GameId = "icicle-race";

    public override GameInfo Info { get; } = new(
        GameId, "Icicle Race", "🧊", "One-line tagline.",
        ["Step one shown on the intro screen.", "Step two.", "Step three."],
        MinPlayers: 2, ApproxMinutes: 3);

    public override void Start()
    {
        var items = Ctx.DrawContent(GameId, 5);   // from the DB, or built-in seed as fallback
        SetPhase("answer", 20);                   // seconds, scaled by the room's pace
        Ctx.Cue("question");                      // TV sound cue (see client lib/sound.ts)
    }

    public override void OnAction(Player player, string action, JsonElement data)
    {
        if (action != "answer" || Phase != "answer") return;   // validate everything
        // ... record the input, then:
        Ctx.MarkDirty();
        if (Ctx.ConnectedPlayers.All(HasAnswered)) EndPhaseEarly();
    }

    protected override void OnPhaseTimeout()
    {
        if (Phase == "answer") { /* score with Ctx.Award(p, points, "reason") */ SetPhaseExact("reveal", 8); }
        else Finish();   // or start the next question
    }

    public override object HostView() => new { /* everything the TV shows */ };
    public override object PlayerView(Player p) => new { /* only what THIS phone may see */ };
}
```

Register it in `GameCatalog.CreateDefault()`:

```csharp
.Register<IcicleRace.IcicleRaceGame>()
```

Rules of thumb:
- Never trust input. Clamp numbers, cap string lengths (`GetString(data, "text", 40)`), and ignore actions in the wrong phase.
- Every phase has a deadline, so a party can never get stuck if someone wanders off.
- Call `EndPhaseEarly()` once every *connected* player has acted.
- Award points with `Ctx.Award`. It updates totals, the round tally and the score history.
- If the game draws content, override `ContentNeeded` to say how much. Occasions use it to check they have enough questions, and a test checks it matches.
- Take the time from `Ctx.Now`, never the system clock, or your game won't stop when the host pauses the party.
- If timing matters, have the phone send `serverTime()` as `at` and read it with `TapTime(data)`, so slow Wi-Fi is fair and made-up times gain little.
- A game about the guest of honor sets `NeedsGuest: true`. It's only offered while there is one; use `Ctx.Guest`, and pick a stand-in if they're gone (see Know the Guest). One about the host's family facts sets `NeedsFacts: true` and reads `Ctx.FamilyFacts` (see Family Tree).

## 2. Tests

Add a test class in `tests/NorthPole.Core.Tests/Games/`. The `Harness` runs a real room with a fake clock:

```csharp
var h = new Harness().WithPlayers("Ann", "Ben", "Cy").StartGame(IcicleRaceGame.GameId);
h.Act(h.P("Ann"), "answer", new { text = "icicle" });
h.Wait(20.5);                         // advance the fake clock
Assert.Equal("reveal", h.Phase);
Assert.Equal(300, h.P("Ann").Score);
```

## 3. Starter content (optional)

Add `src/server/NorthPole.Core/Content/Seed/icicle-race.json`, an array of `{ prompt, answer?, alternates?, note?, tags? }`. It's embedded automatically and seeded into the database on the next start. Each item is offered to a database once: items you add later arrive on the next start, and items an admin deleted stay deleted. **Only add items at the end of a pack** (an item's id comes from its position and prompt, so reordering or editing one makes it a new item). Also add the field labels to `src/client/src/admin/contentFields.ts` and any per-game validation to `AdminEndpoints.Validate`.

## 4. Client: the views

Create `src/client/src/games/IcicleRace.tsx`:

```tsx
function Host({ view, round }: HostGameProps) { /* TV: big, readable from the couch */ }
function Player({ view, round, act }: PlayerGameProps) { /* phone: thumbs-first */ }
export const IcicleRace: GameUi = { Host, Player, music: 0.5 }
```

and add it to `GAMES` in `src/client/src/games/index.ts` under the same id. `view.phase` and `view.phaseEndsAt` come from the module, and the TV header (game name and timer ring) is drawn for you.

Shared helpers live in `games/shared.tsx` (`Counter`, `Faces`, `Waiting`, `Verdict`, `Blanked`) and the stylesheet blocks in `styles/games.css`.

Check the phone view at 320×568 as the host and as a regular player, before and after answering: every control must be on screen without scrolling. `styles/short-phone.css` tightens screens up to 700px tall, and a `Waiting` card with controls below it shrinks to one row there. If your game has a tall screen, add it to `e2e/tests/phone-fit.spec.ts`.
