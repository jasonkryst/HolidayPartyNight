# Deployment

How to run Holiday Party Night (currently the Christmas edition, North Pole Party Night) on your own Docker host.

The app is two containers: **app** (ASP.NET Core serving the API, WebSockets and the React app on port 8080) and **db** (Postgres 17 with a named volume). Nginx Proxy Manager (NPM) terminates HTTPS in front of it.

## 1. Get the files onto the Docker host

You only need `docker-compose.yml` and a `.env` file. The image comes from GitHub Container Registry.

```bash
mkdir -p ~/northpole && cd ~/northpole
curl -O https://raw.githubusercontent.com/jasonkryst/HolidayPartyNight/main/docker-compose.yml
curl -o .env https://raw.githubusercontent.com/jasonkryst/HolidayPartyNight/main/.env.example
nano .env   # set POSTGRES_PASSWORD, ADMIN_PASSWORD, optionally HOST_PIN, APP_PORT, GA_MEASUREMENT_ID, SEASON and the LEGAL_* values
```

> The image is published as `ghcr.io/jasonkryst/christmas2026`. It kept that name when the repo was renamed to HolidayPartyNight, so existing hosts keep working. The package is private by default if the repository is private. Either make the package public (GitHub → your profile → Packages → christmas2026 → Package settings → Change visibility), or log in on the host first:
> `echo <a PAT with read:packages> | docker login ghcr.io -u jasonkryst --password-stdin`

To build on the host instead of pulling, clone the repo and run `docker compose up -d --build`.

## 2. Start it

```bash
docker compose pull
docker compose up -d
docker compose logs -f app     # watch for "Seeded … starter content items" and "Now listening on: http://[::]:8080"
```

Check it with `curl http://localhost:8080/api/health`, which should return `{"status":"ok"}`.

If you left `ADMIN_PASSWORD` empty, the container output shows a generated admin password once (`docker compose logs app | grep 'First admin'`). It is printed straight to the console and is never kept in Admin → Logs. Sign in and change it.

## 3. Nginx Proxy Manager

Add a **Proxy Host**:

| Setting | Value |
|---|---|
| Domain Names | `party.yourdomain.com` (your subdomain) |
| Scheme | `http` |
| Forward Hostname / IP | IP of the Docker host (or the container name if NPM shares a Docker network with it) |
| Forward Port | `8080` (or your `APP_PORT`) |
| **Websockets Support** | **ON**. This is required, because the game runs over SignalR WebSockets. |
| Block Common Exploits | On |
| SSL tab | Request a new Let's Encrypt certificate, then turn on **Force SSL** and **HTTP/2 Support**. Leave **HSTS Enabled** off: the app sends that header itself. |

Optional, under **Advanced → Custom Nginx Configuration**, which helps phones keep long-lived sockets open:

```nginx
proxy_read_timeout 3600s;
proxy_send_timeout 3600s;
```

The app trusts `X-Forwarded-For` and `X-Forwarded-Proto` from the proxy, so rate limits see real client IPs and links use `https`.

On HTTPS the app tells browsers to use only HTTPS for this address for the next 2 years (HSTS). To check that it's sent once, and not by the proxy too, run this and expect a single line:

```bash
curl -sI https://party.yourdomain.com | grep -i strict-transport-security
```

## 4. Before the party

- Open `https://party.yourdomain.com/admin`, log in, and set a **host PIN** under Settings if the URL is public.
- On the TV: open `/host`, click **Start a party** (this click also turns on sound), and use the **Full screen** button. Use the TV's own browser, or cast/HDMI from a laptop. Turn the volume up: every sound is synthesized live.
- Ask everyone to join the same Wi-Fi. Phones on mobile data work too; only the TV needs to see the room code.

## Updating

```bash
docker compose pull && docker compose up -d
```

Database migrations run automatically on startup. Note that restarting the app ends any party in progress, so don't update mid-game.

`latest` is the newest **release**. To pin or roll back, set `APP_TAG=1.2.3` (or `1.2`, which follows patch releases) in `.env`. `main` follows every merge, before it's released. See [ci-cd.md](ci-cd.md#image-tags-for-app_tag-in-env) for all the tags and how releases are cut.

## Backups

```bash
# backup
docker compose exec -T db pg_dump -U northpole northpole | gzip > northpole-$(date +%F).sql.gz
# restore into a fresh volume
gunzip -c northpole-2026-12-25.sql.gz | docker compose exec -T db psql -U northpole northpole
```

If any admin uses two-step sign-in, back up the encryption keys too. Without them, authenticator codes stop working (recovery codes still do) and everyone has to sign in again.

```bash
# backup (into a folder; the app image has no shell or tar, so Docker copies them out)
docker compose cp app:/app/keys/. ./northpole-keys
# restore, then restart so they're used
docker compose cp ./northpole-keys/. app:/app/keys && docker compose restart app
```

Keep the keys private, and away from the database backup: anyone with both could make admins' codes.

## Troubleshooting

The app runs on a **chiseled** image: there is no shell, so `docker compose exec app sh` doesn't work. Use `docker compose logs app`, the admin Logs page, and the app's own commands (`docker compose exec app dotnet NorthPole.Api.dll healthcheck`, or `reset-mfa` from [admin.md](admin.md)). `docker compose ps` shows the health check's result.


| Symptom | Fix |
|---|---|
| Phones show "Reconnecting…" forever | Websockets Support is off in NPM, or a proxy is buffering. Turn it on, then reload the page. |
| TV is silent | Browsers block audio until a click. Click anywhere on the TV page once; a hint is shown until you do. Check "Music on/off" in the footer. |
| "That's not the right host PIN" | An admin can change or remove the PIN in /admin → Settings. |
| An admin lost their phone and recovery codes | Another admin can reset it in /admin → Admins. For a sole admin: `docker compose exec app dotnet NorthPole.Api.dll reset-mfa USERNAME`. |
| "Too many wrong passwords" when signing in | Someone has tried 10 wrong passwords for that username. Use a browser you've signed in with before, or wait 15 minutes. Restarting the app also clears it. |
| Authenticator codes stopped working after moving servers | The `keys` volume wasn't moved with the database. Sign in with a recovery code, then turn two-step sign-in off and on again. |
| Admin keeps getting logged out after updates | The `keys` volume must persist. Don't `docker compose down -v`. |
| Something went wrong at the party | Open /admin → Logs, or run `docker compose logs app`. See [logging.md](logging.md). |
| App container restarts in a loop | `docker compose logs app`. The usual cause is a wrong `POSTGRES_PASSWORD` after the db volume was already created with a different one. |

## Google Analytics (optional)

Set `GA_MEASUREMENT_ID=G-XXXXXXXXXX` in `.env` (from GA4: Admin → Data streams → your web stream), then `docker compose up -d` to recreate the app container. Leave it empty to turn analytics off. With it empty, no Google script loads and the CSP stays self-only.

What gets sent: page views with room codes removed (`/join/ABCD` becomes `/join`), and the events `party_created`, `player_joined`, `game_started` (game id, round, player count) and `party_finished` (games, player count). Names, notes, drawings and anything players type are never sent, and Google Signals and ad personalisation are off. An ID that doesn't look like `G-…` is ignored, and the app logs a warning.


## Privacy Policy and Terms

The site has a **Privacy Policy** (`/privacy`) and **Terms and Conditions** (`/terms`), linked from the footer of the home, join and Hall of Fame pages. The join form also says that joining means accepting the Terms. Set these in `.env` so the pages name you:

| Variable | Shown as | Example |
|---|---|---|
| `LEGAL_OPERATOR` | Who runs the site (the data "controller") | `The Smith family` |
| `LEGAL_CONTACT` | Where to send privacy questions and Hall of Fame removal requests. An email address or an `https://` link; anything else is ignored. | `party@example.com` |
| `LEGAL_JURISDICTION` | Whose laws govern the Terms | `the State of Texas, USA` |

All three are optional. Without them the pages say "the person or group who runs this site", and players are told to ask their host. The pages also read the live settings, so they always say whether Google Analytics is on and how long logs are kept (Admin → Logs → Retention). Visitors can turn analytics off from the Privacy page, and browsers that send Global Privacy Control or Do Not Track never load it.

The text is a plain-language starting point, not legal advice. Have it reviewed before any commercial or public launch. If you add a new outside service, list it in the Privacy page's third-party table (`src/client/src/pages/Legal.tsx`) and bump `LEGAL_UPDATED`.

## Pinning an edition (optional)

Leave `SEASON` empty and the app picks the edition from the calendar (Christmas from late November to Jan 6, Party Night the rest of the year), managed in Admin → Editions. Set `SEASON=party-night` (or `christmas`) to pin every new party to one edition, for a staging server or a test; the Editions page then becomes read-only. An unknown value is logged and ignored. See [editions.md](editions.md).
