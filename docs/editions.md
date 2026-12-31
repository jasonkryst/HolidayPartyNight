# Editions

An **edition** is a theme for the whole party: name, look, music, words, avatars, awards, missions, quick notes, reactions, default games and starter content. Everything runs on one engine; an edition is data.

| Edition | Id | When |
|---|---|---|
| 🎄 Christmas: North Pole Party Night | `christmas` | Calendar: 4th Thursday of November + 1 day, through Jan 6 (Twelfth Night) |
| 🎉 Party Night | `party-night` | Year-round fallback: every date outside a holiday window |

## How a party gets its edition

When the TV starts a party, the server decides, in this order:

1. **`SEASON` env var** (`Party__Season`): pins every party to one edition and locks the admin page. For staging or testing.
2. **Forced by an admin** (Admin → Editions), optionally until a date and time.
3. **Calendar**: an edition whose window contains today. If windows overlap, the nearest holiday wins; a holiday that has already passed counts double the distance, so the upcoming one takes over sooner.
4. **Fallback** (default: Party Night).

Then, in the lobby, the **host can switch theme** before the first game starts (Admin → Editions → "Hosts can switch theme": any enabled edition, only between editions in season, or not at all). The other in-season edition is shown as "Also in season". Switching resets the game line-up to that edition's defaults. Once the first game starts, the edition is fixed (it is saved with the room, so a server restart keeps it).

## Games

Each edition has a **default line-up** (editable in Admin → Editions). Hosts can still add any game: games from another edition are behind "+ N more from other themes" and show a badge such as "🎄 Christmas". The lobby has quick picks (Recommended, Quick ~20 min, Surprise me, Everything) and orders (A–Z, Shuffle, Most played).

An edition can **skin** a game (name, icon, tagline, how-to), so "Reindeer Quiz" is "Quick Quiz ⚡" at Party Night. The game logic is identical.

## Content

Every content item has an `editions` list; empty means every edition. A game draws items for the party's edition first, then the built-in starter items for that edition, then anything (so a Christmas-only game added to a Party Night still works).

**No repeats.** A party never repeats an item until a game runs out of new ones. It also skips anything a player here saw at their **last 3 parties**, in any edition. If there isn't enough new content, the items the fewest players saw come next, so a round is never short. This uses the party history (`games.ContentIds` and the phone's profile id), starting with parties played after this was added.

- Starter content: `src/server/NorthPole.Core/Content/Seed/<game>.json` is the Christmas pack (items default to `["christmas"]`; neutral items say `"editions": []`). `Content/Seed/<edition>/<game>.json` is an edition's own pack.
- Admin → Questions has an edition filter, and each item has "Which editions use it?".

## Occasions

An edition can list **occasions**: what the party is for. Party Night has Game Night (the default), Birthday, Reunion, Watch Party and Snow Day / Kids. The host picks one in the lobby, and it shows on the TV. It's saved with the room and with the finished party (Hall of Fame).

```jsonc
"occasions": [
  { "id": "game-night", "label": "Game Night", "emoji": "🎲", "blurb": "A bit of everything." },  // first = the default; changes nothing
  { "id": "birthday", "label": "Birthday", "emoji": "🎂", "blurb": "…", "finaleSong": { "title": "…", "bpm": 112, "notes": "…" } },
  { "id": "snow-day", "label": "Snow Day / Kids", "emoji": "❄️", "blurb": "…", "relaxed": true, "games": ["shelf-shuffle", …] }
]
```

- **Content:** an item tagged `occasion:birthday` is used first at a Birthday party and never at any other. Items without an occasion tag fill the rest. An item can have several occasion tags.
- **Optional extras:** `games` (its own line-up, from the edition's games), `relaxed` (longer timers), `finaleSong` (played once at the podium), `familyFacts` and `predictions` (both below), and `pauseTitle` (what the pause screen says, instead of the edition's own `pauseTitle`).
- **Enough content:** an occasion can be picked only if it has questions of its own and could fill 10 different games for a full room without repeating. Otherwise the button is off and says so. Turning items off in the admin counts.

**Family facts** (`"familyFacts": true`, used by Reunion). The host's lobby gets a form for up to 12 facts: a question, the right answer and two wrong ones. With 3 or more, the **Family Tree** quiz joins the line-up.

- **Private to the party.** Facts are kept with the room (and its saved copy, which goes when the party does), never in the shared questions. Only the author's phone is sent them until the quiz asks one. The server never logs them.
- **Write them early.** The author's phone keeps its own copy and offers it at the next Reunion.
- **The author is the quizmaster.** They know the answers, so they don't play; they earn up to 200 points a question, by the share of people who got it right. If they've left, everyone else still plays.

A game that needs them sets `NeedsFacts: true`, as one about the guest of honor sets `NeedsGuest`. New Year's Eve's Year in Review can use the same form.

**Halftime predictions** (`"predictions": true`, used by Watch Party). While the party is paused, the host names the two teams and everyone predicts the final score.

- Predictions can be changed until the host closes them or resumes the party. Until then other screens only show how many are in.
- At the final whistle the host enters the real score: 200 points for the right winner, 200 for the closest total (ties share it), and 300 more for the exact score. These points aren't doubled by the finale and don't count towards side bets.
- If the games finish first, the TV stays on the scores until the host enters the score or calls the predictions off. **End party** a second time also skips the wait.

To add an occasion, add it to the edition's file and tag some items at the **end** of its packs in `Content/Seed/<edition>/`.

## Look and sound

An edition's file picks its presentation from a small built-in library, so a new edition needs no client code:

```jsonc
"avatars": [ { "id": "balloon", "emoji": "🎈", "label": "Balloon", "color": "#FF6B6B" }, … ],
"look": {
  "colors": { "pine": "#1b1f4a", "gilt": "#ffd166", … },  // overrides for tokens.css; omit for the defaults
  "backdrop": "confetti",   // snow | confetti | leaves | petals | stars | none
  "scoreRail": "balloons",  // ornaments | balloons
  "sounds": "pops"          // bells (sleigh bells, chimes) | pops (marimba, shaker)
},
"music": [ { "title": "Ode to Joy", "bpm": 132, "notes": "E4:1 E4:1 F4:1 G4:1 … -:2" } ]
```

- **Colours** are the palette roles in `src/client/src/styles/tokens.css` (`pine`, `pine-deep`, `pine-lit`, `cranberry`, `cranberry-deep`, `gilt`, `gilt-deep`, `frost`, `ice`, `ice-deep`, `kraft`, `kraft-deep`, `ink`, `leaf`, `leaf-deep`). The names are Christmassy but they're just roles: background, accent, highlight. Hex values only.
- **Music** is a music-box tune per song: each note is a pitch (`C4`, `F#5`) or `-` for a rest, then `:` and its length in beats (0.25–8). 1–12 songs, 40–240 bpm.
- **Avatars:** at least 10 (one per player). The art for every edition's avatars is sent to every page, so old games in the Hall of Fame keep their faces after the season changes.
- Everything here becomes CSS or audio in browsers, so the server checks it strictly at startup and in the tests: unknown names, non-hex colours and malformed notes are rejected.

### Game art

Most games are words and emoji, so a skin (`name`, `icon`, `tagline`, `howTo`) and the edition's words re-theme them. Four action games also draw a scene; the skin picks one of the drawings with `"art"`:

| Game | `art` values (first is the default) | Words it uses |
|---|---|---|
| `snowball-showdown` | `snowman`, `balloon` (grows in each player's colour) | `blow*` |
| `chimney-drop` | `chimney`, `hoop` | `drop*` |
| `cookie-jar` | `jar`, `piggy` | `dare*` (jar and coin emoji, the catcher, the warning) |
| `shelf-shuffle` | n/a: what's on the shelf is the `shelfItems` word, at least 19 different emoji separated by spaces | `shelfNight` |

```jsonc
"skins": { "chimney-drop": { "name": "Hoop Shot", "icon": "🏀", "art": "hoop", "howTo": [ … ] } }
```

An unknown `art` name, or too few `shelfItems`, fails validation. A new drawing is a code change (the game's component in `src/client/src/games/` and `GameCatalog.ArtStyles`).

A new backdrop, score rail or sound pack is a code change (`components/Backdrop.tsx`, `styles/editions.css`, `lib/sound.ts`); then any edition can name it.

## Adding an edition

Only files, no code changes:

1. Copy `src/server/NorthPole.Core/Editions/Data/party-night.json` to `<id>.json` and fill it in. It must define **every word and award** Christmas does, a name for every game it includes (in `skins`), at least 16 avatars (one per seat, `Room.MaxPlayers`), at least 16 `cheers` (friendly awards for a party where everyone gets one, #247; distinct titles, none the same as an award's), missions, 4–10 reactions and at least one song; startup logs anything missing (and the tests fail).
2. Add date rules for `calendar` (`12-25`, `easter-21d`, `nov-thu-4`, `nov-thu-4+1d`, `mon-dow-last`), or `null` for a year-round edition.
3. Pick its `look` and `music` (above).
4. Add starter packs as `src/server/NorthPole.Core/Content/Seed/<id>/<game>.json` (picked up automatically).
5. Run the tests. `EditionDataTests.A_new_edition_needs_only_its_file` shows the pattern for checking a new file with `EditionCatalog.FromJson`.

The Hall of Fame can be filtered by edition (`/hall-of-fame?edition=<id>`); the filter appears once more than one edition has finished parties.

## Where it lives

| Piece | File |
|---|---|
| Definitions | `NorthPole.Core/Editions/Data/*.json` |
| Model, date rules, resolver | `NorthPole.Core/Editions/` |
| Room integration (words, lobby switch, catalog) | `NorthPole.Core/Rooms/Room.Editions.cs` |
| Occasions (picker, content, checks) | `NorthPole.Core/Editions/Occasion.cs`, `NorthPole.Core/Rooms/Room.Occasions.cs` |
| Settings (admin), today's decision | `NorthPole.Api/Persistence/EditionService.cs` |
| Client store, words hook, applying the look | `src/client/src/lib/edition.ts` (`useWords()`) |
| Avatar art, backdrops, sound packs | `src/client/src/lib/avatars.ts`, `components/Backdrop.tsx`, `lib/sound.ts` |
| Admin page | `src/client/src/admin/EditionsAdmin.tsx` |
