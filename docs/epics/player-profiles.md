# Epic: Player profiles, stats and rivalries 🏅

**Goal:** give players a reason to come back (their record, rivalries, badges and a year-end recap) without adding a single step to joining. Joining stays *scan, type your name, play*.

**Not in this epic:** player logins (email, passwords). They add friction at a party, password resets, security work and children's-privacy duties (COPPA) for little gain over what's below. See [Later](#later-only-if-this-goes-commercial) for when accounts would make sense.

## What exists today

- **A private profile per phone:** a random id that only that phone knows (`profileId()` in `lib/storage.ts`). Nothing personal is attached to it.
- **"Your North Pole record"** (`MyRecord.tsx`, `GET /api/stats/me`): story 1 below.
- **Hall of Fame** and **Admin → Game history**: every finished party, its players, rounds and score events (`games`, `game_players`, `game_rounds`, `score_events`).

Everything below builds on that data. Most stories need no new tables.

## Stories

### 1. Player page (M)
**Shipped.** Places compare people you've been at a party with, by average, after 3 plays.

A "My record" page on the phone (from the lobby, the end screen and the home page if this phone has played).
- Lifetime: parties, wins, podiums, total points, best party score, win rate.
- **Per game:** rounds played, average and best score, rank among the family ("2nd best at Sketchy Santa").
- **Per edition:** Christmas vs Party Night records side by side.
- Recent parties: date, edition, placing, top moment.
- Works offline-friendly: one request, cached for the session.

### 2. Family rivalries (M)
- **Head-to-head:** for any two profiles that have played together, wins and average placing against each other ("Grandma 7 – 4 Uncle Bob").
- **Champions by season:** each Christmas (and each edition season) gets a champion, shown in the Hall of Fame as a timeline.
- **Nemesis and best buddy:** the player who most often finishes just above you; the one you most often match in Merry Minds.
- **Most improved:** biggest jump in average placing season over season.

### 3. Badges (M)
Earned automatically, shown on the player page and announced on the TV ("🏅 Bo earned Master Fibber!"). Badge text lives in the edition files, like awards, so each edition can theme it.
- Milestones: first party, first win, 10 parties, 5 seasons.
- Skill: a perfect quiz round, fooled 3+ people with one fib, guessed a drawing in under 5 seconds, sorted a perfect sleigh.
- Social: sent 10 notes, won a side bet, completed a secret mission.
- Streaks: won two parties in a row, played every Christmas for 3 years.
- Needs a small `profile_badges` table (profile id, badge id, earned at, game id) so badges are earned once and never recomputed differently.

### 4. Year-end recap, "Party Night Wrapped" (M)
On the TV at the end of the season (and on demand from the admin): a short animated sequence.
- Family totals: parties, rounds, points, most-played game.
- Each player's highlight: best moment, badge of the year, most-used reaction.
- Superlatives from the data: Most Fooled, Fastest Fingers, Best Artist (most guessed drawings).
- A **shareable card** per player (an image generated in the browser, no upload), safe by design: first names only, no room codes.

### 5. Carry my profile (S–M)
Keep your record on a new phone or after clearing the browser. No email, no password.
- **Move:** the old phone shows a short code and QR ("valid 10 minutes"); the new phone scans or types it and takes over the profile.
- **Recovery word:** optionally, the player page shows a 3-word recovery phrase to write down ("candle-otter-maple") that restores the profile on any phone.
- Codes are single-use, rate-limited and expire.

### 6. Merge duplicates (S)
Admin → Players: a list of profiles by name with their last party. Merge two (Grandma on her phone and on the tablet) into one; history and badges combine. Rename a profile. Delete a profile and all its stats (on request).

### 7. Privacy and data controls (S)
**Shipped.** Deleting replaces the name with "Former player" in past parties, so other players' results stay right.

- Profiles hold only the display names a player typed, and their game results.
- A player can **delete their own record** from their phone (with confirmation).
- Stats endpoints only answer for a profile id the caller already knows, apart from the public Hall of Fame (names and scores only, as today).
- Nothing new goes to analytics: never names, profile ids or room codes.
- The admin docs say what is stored and how to delete it.

## Order and size

| # | Story | Size | Depends on |
|---|---|---|---|
| 1 | Player page | M | |
| 7 | Privacy and data controls | S | 1 |
| 2 | Family rivalries | M | 1 |
| 3 | Badges | M | 1 |
| 5 | Carry my profile | S–M | 1 |
| 6 | Merge duplicates | S | 5 |
| 4 | Year-end recap | M | 2, 3 |

About **2–3 weeks of evenings** in total; stories 1 and 7 alone (about 3–4 evenings) already deliver most of the value. A good target is to ship 1–3 and 7 before Christmas 2027 so the first Wrapped recap has a full year of data.

## Later: only if this goes commercial

- **Host accounts, not player accounts.** The person who buys or hosts signs in (an emailed sign-in link or a passkey, no password) for purchases, season passes, saved settings and custom question packs. Guests never sign up.
- **Optional player sign-in** to keep stats across households, linked to an existing phone profile.
- This brings real obligations: account security, data export and deletion, and children's-privacy rules if kids have accounts. Plan a privacy policy and terms before it ships.

## Risks

- **Stats that shame.** Keep the tone celebratory: "Most Fooled" is played for laughs, and there's no "worst player" anywhere.
- **Name collisions.** Two "Mom"s across households: profiles are per phone, so this only affects display; merging is admin-only.
- **Profile id leaks.** The id is the only key to a record. Never show it, log it, or send it anywhere but our own API.
