# Logging

The server logs what happens at a party, what admins change, and what goes wrong: on the server, on the phones and on the TV. There are two places to look:

- **Admin → Logs**: the most recent 1,000 interesting entries, kept in memory since the server last started. It covers warnings and errors from anywhere, plus admin actions, party events, connections and phone reports. Filter by category or level, search, and leave **Live** on to refresh every 10 seconds.
- **The container log**: everything, as one JSON object per line.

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

Development uses readable single-line text instead of JSON. Admin → Logs is not affected by these levels: it always keeps warnings and errors, plus the app's own Info entries.

`docker-compose.yml` rotates the logs: each container keeps at most five 20 MB files, about the last few weeks of a busy server. Change `max-size` / `max-file` on the `logging:` line to keep more.
