# Logging

The server logs what happens at a party, what admins change, and what goes wrong: on the server, on the phones and on the TV. There are two places to look:

- **Admin → Logs**: warnings and errors from anywhere, plus admin actions, party events, connections and phone reports, **stored in the database** and kept for as long as the [retention setting](#retention) says (default: forever). Filter by category, level, date range or text, page back with **Load older**, export what you're looking at, and leave **Live** on to refresh every 10 seconds.
- **The container log**: everything, including Debug detail if enabled, as one JSON object per line.

```bash
docker compose logs -f app                       # follow live
docker compose logs --since 2h app               # the last two hours
docker compose logs app | grep '"LogLevel":"Error"'
docker compose logs app | grep NorthPole.Audit   # admin actions only
```

## What gets logged

| Category | What | Level |
|---|---|---|
| `NorthPole.Audit` | Admin logins (success, wrong password, unknown username, with the IP address) and logouts. Every admin change (anything that isn't a read), with who did it, the route, its ids, and whether it was refused. | Info / Warning |
| `NorthPole.Games` | A party created (code, edition, how many are open). Wrong host PINs (IP). Games starting (players, playlist), rounds starting and ending, the winner. Host commands such as start, end, play again, edition and kick, and commands the room refused. | Info / Warning |
| `NorthPole.Connections` | The TV joining, players leaving or dropping (with the reason), refused joins, and hub calls that threw (with the stack). | Info / Warning / Error |
| `NorthPole.Client` | Reports from phones and TVs: uncaught errors, screen crashes (with the component stack), connections that keep failing or close, and how long a device was offline once it reconnects. | Warning / Info |
| `NorthPole.Http` | Requests that failed (5xx, with a trace id), were slow (over 2 s), were bad (malformed body) or were refused (401/403/429, with the IP address). Successful requests are logged only at Debug. | Error / Warning / Info |

Points and mid-party joins are logged at Debug.

### Server errors and trace ids

When something throws, the browser gets `{ "error": "Something went wrong on the server.", "traceId": "…" }` and nothing more. The log line for it has the same trace id and the full stack, so search for the id to find it.

### What phones send (and don't)

Phones and TVs report to `POST /api/client-log`. A report holds the kind of problem, the error message and stack, the page path with the room code masked (`/join/····`) and the kind of device (Phone, TV, Admin). It never includes names, notes, answers or anything else a player typed. The endpoint is anonymous, limited to 30 reports a minute per IP address, and capped in size. Every outside value (reports, request paths, route ids, hub commands) goes through `LogSafe`, which turns line breaks into ⏎ and drops control characters, so nothing can forge a log line. Admin → Logs shows the ⏎ as line breaks again. Each page load sends at most 25 reports and skips repeats of the same error for a minute.

## Tuning

Levels come from `appsettings.json` and can be overridden with environment variables in `.env` / `docker-compose.yml` (`__` separates the levels of the key):

```bash
Logging__LogLevel__Default=Warning              # quieter: warnings and errors only
Logging__LogLevel__NorthPole=Debug              # more detail from the app: points, mid-party joins, every request
Logging__LogLevel__NorthPole.Http=Debug         # every request, with its timing
Logging__Console__FormatterName=simple          # plain text instead of JSON
```

Development uses readable single-line text instead of JSON. Admin → Logs is not affected by these levels: it always stores warnings and errors, plus the app's own Info entries.

## What's stored, privately

Stored entries can include **player names** (who joined, left or won), **admin usernames** and **IP addresses** (admin logins, refused requests, wrong PINs). They stay in your own database and are only visible to admins. But with the default of keeping everything forever, they accumulate. Exports and database backups contain them too, so handle those files like the database itself. If that matters for your guests, set a retention period. No passwords, PINs, notes, answers or drawings are ever logged.

## Retention

**Admin → Logs → Retention** sets how much stored logging to keep:

- **Keep for**: Forever (the default), 7 days to 2 years, or a custom number of days.
- **At most (entries)**: an optional cap, at least 1,000. The newest entries are kept.

Both limits can be set at once, and whichever removes more wins. Old entries are deleted once an hour, and within a minute of a change. Shortening retention asks for confirmation first, because deleted entries can't be recovered: export them first if you need them. Changing retention is itself recorded in the audit log.

The summary line above the filters shows how many entries are stored, since when, and how much disk they use. Above 200,000 entries it shows Postgres's estimate ("about …"), so the page stays fast with years of logs. Database backups (`pg_dump`, see deployment.md) include the stored logs.

If the database is unreachable, entries wait in memory (up to 50,000) and are saved when it's back. If even that fills up, the oldest unsaved entries are dropped, and the summary says how many.

## Export

The **⬇️ CSV** and **⬇️ JSON** buttons download every stored entry matching the current filters (category, level, search, dates), oldest first, streamed so any size works:

- **CSV** (`party-logs-YYYYMMDD-HHmm.csv`): `time_utc, level, category, message, exception`. It opens in Excel or Sheets. Every cell is quoted, and a cell starting with `=`, `+`, `-` or `@` gets a leading `'`, so a logged value can never run as a spreadsheet formula.
- **JSON** (`.jsonl`, JSON Lines): one object per line, for `jq`, scripts or a log tool.

Exports need an admin sign-in, and each one is recorded in the audit log with who ran it and the filters used.

## The container log

Docker keeps the container log (`docker compose logs`) for as long as the container exists, with no size limit. Deleting or recreating the container (`docker compose down`, or an update with `up -d`) starts a new one, so **stored logs in Admin → Logs are the permanent record**. To cap the container log instead, create `docker-compose.override.yml` next to `docker-compose.yml`; Compose picks it up automatically:

```yaml
services:
  app:
    logging: { driver: json-file, options: { max-size: "20m", max-file: "5" } }   # about 100 MB
  db:
    logging: { driver: json-file, options: { max-size: "20m", max-file: "5" } }
```
