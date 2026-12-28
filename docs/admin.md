# Admin guide

Open `/admin` and log in. The first admin is created from `ADMIN_USERNAME` / `ADMIN_PASSWORD` in `.env` the first time the app starts.

## Questions

Every game except Snowball Showdown, Chimney Drop and Countdown Freeze draws its content from the database, and so does the TV's news ticker. Pick a game (the list on the left, or the dropdown on a phone) to see its items. On a computer the games and the questions scroll separately. Filter by edition and search from the bar above the list; the line under it counts how many items match and how many are on.

- **+ Add**: the form's labels change per game and explain each field (for example, quiz questions need a correct answer plus at least 3 wrong answers, and Fibbing Elves facts need a `___` blank).
- **The switch** on each row turns an item on or off in games without deleting it. It saves straight away.
- **Edit** (or tap the question) opens the item. **Delete** is inside the edit form and removes it for good.
- **More → Export JSON / Import JSON**: back up a game's content, or bulk-load your own. When importing you choose between *replace all* and *add to existing*. The format is an array of:
  ```json
  { "prompt": "…", "answer": "…", "alternates": ["…"], "note": "…", "tags": ["…"], "editions": ["christmas"], "enabled": true }
  ```
- **More → Restore starter items**: re-adds any built-in items you deleted.

Inside a party, content isn't repeated until a game runs out of unseen items, and items a player saw at their last 3 parties are kept for last. Edits take effect for the *next* game that starts.

**Only for an occasion?** in the form ties an item to Birthday, Reunion, Watch Party or Snow Day. Those parties use it first and no other party sees it. Leave everything unticked for general questions. In JSON it's a tag: `"tags": ["occasion:birthday"]`. See [editions.md](editions.md#occasions).

### Field meanings by game

| Game | Prompt | Answer | Alternates | Note | Tags |
|---|---|---|---|---|---|
| Reindeer Quiz | Question or emoji puzzle | Correct choice | Wrong choices (3+) | Fun fact at reveal | `emoji` for emoji puzzles |
| Naughty or Nice | "Most likely to…" | | | | `naughty` or `nice` (sets the list theme) |
| Fibbing Elves | Fact with `___` | The truth | House fibs (pad options) | Extra detail | |
| Merry Minds | Category | | | | |
| Cocoa Estimates | Question | Number | | Explanation | |
| Sketchy Santa | Thing to draw | | Other accepted guesses | | |
| Sleigh Sort | Sorting rule | Labels, one per item, separated by `\|` (optional) | The items **in the correct order** (3–6) | Fun fact | |
| Secret Santa | A personal question | | | | |
| Odd Elf Out | Word A | Word B (similar but different) | | | |
| Gift Auction | Hint on the wrapping | What's inside | | Points value (whole number; negative for duds) | |
| Charades Relay | Thing to act out | | Other accepted guesses | | `easy`, `medium` or `hard` (100, 150 or 200 points) |
| TV Ticker Facts | A fun fact for the TV ticker | | | | |
| TV Ticker Interviews | What the character told our reporter | Who is being interviewed (required) | | Film or song (optional) | |

Snowball Showdown, Chimney Drop and Countdown Freeze don't use questions, so they aren't listed. Neither is Family Tree: its questions are typed by a Reunion's host and stay in that party.

Typed answers are matched forgivingly: case, accents, punctuation, a leading "the", plurals and small typos are all ignored.

### TV preview
While editing a question, the **TV preview** below the fields shows the real TV screen with your text on it, at 1080p, 1440p or 4K (and "4K @300%", which is what a 4K TV with Windows scaling at 300% reports). For games with a reveal, switch between **Question** and **Answer**. Players and their answers are samples.

## Editions

Which theme new parties get. The top shows today's edition and why ("calendar", "forced by an admin", "pinned by SEASON"), plus the next change.

- **Preview a date:** which edition a party on that date would get. Nothing changes.
- **Hosts can switch theme in the lobby:** to any enabled edition, only between editions in season, or not at all.
- **Fallback:** the edition for dates outside every holiday window (Party Night).
- **Force every new party to:** an edition, optionally until a date and time. Handy for testing or a themed weekend.
- **Per edition:** enable or disable it, edit its season window (with the computed dates for this year and next), and choose its default games.

If the `SEASON` environment variable is set, the page is read-only. See [editions.md](editions.md).

## Game rules
Set how many rounds each game plays and how long players get, within sensible limits. Changes apply from the next game started. The room's "Relaxed" pace still adds 50% on top. **Reset to defaults** clears your changes for that game.

## Game history

Every party that started is listed with its room code, status (`playing`, `finished` or `abandoned` if the server restarted mid-party), players and final scores. **Details** shows each round and a points-by-round table. History also feeds the public **Hall of Fame** page.

### What's stored about players

Each party keeps the display names and avatars players chose, their points, and a random profile id per phone. There are no accounts, emails or real names.

- **Players can delete their own record:** **See my record → Delete my record** on the phone they played with. Their name becomes "Former player" in every past party, and they leave the Hall of Fame's lists. The party and everyone else's scores and places stay. The log notes that a record was deleted, but not whose.
- **If someone asks you to delete theirs** and no longer has that phone, delete the parties they were in from this page. That removes those parties for everyone.
- **What deleting doesn't reach:** nicknames in [logs](logging.md) until they expire, and database backups made earlier. If you restore an old backup, deleted records come back.

## Live parties

Shows the rooms currently open on the server: stage, whether the TV is connected, and who's in. It refreshes every 3 seconds.

## Logs

Warnings, errors, admin actions, party events and phone reports, newest first, stored in the database. Filter by category (admin actions, parties, connections, phones & TVs, requests), level, date range or text, then **Load older** to page back. Error entries have a **Details** section with the stack.

- **⬇️ CSV / ⬇️ JSON** downloads everything matching the current filters.
- **Retention** sets how long to keep logs (default: forever) and an optional cap on entries.

See [logging.md](logging.md).

## Admins

Add or remove admins and change your own password (8+ characters). Removing an admin signs them out right away, and changing your password signs you out on your other devices. You can't delete yourself or the last admin.

After 10 wrong passwords for a username, sign-in is refused for 15 minutes. A browser you've signed in with before has its own count, so nobody else's guesses can lock you out of it.

### Two-step sign-in

Ask for a 6-digit code from your phone after your password. It's optional, and each admin turns it on for their own account:

1. Under **Two-step sign-in**, enter your password and choose **Set it up**.
2. Scan the QR code with any authenticator app, then type the code it shows.
3. Save the 10 recovery codes. Each signs you in once if you don't have your phone, and they're only shown this one time.

Turning it on or off signs you out on your other devices. Turning it off, or making new recovery codes, needs your password and a code. After 5 wrong codes, wait 15 minutes.

**Lost your phone and your recovery codes?** Another admin can choose **Reset two-step** next to your name. If you're the only admin, run this on the server:

```sh
docker compose exec app dotnet NorthPole.Api.dll reset-mfa USERNAME
```

## Settings: host PIN

When a PIN is set, starting a party on a TV asks for it. Players never need it. Remove it to let anyone host.
