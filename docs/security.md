# Security review (Christmas morning, 2026-12-25)

A review of the whole app against the OWASP Top 10 (2021), plus a dependency audit. The app is a small family-party site behind Nginx Proxy Manager (NPM), so the threat model is a stranger who finds the URL, not a determined attacker.

## Fixed in this review

| Risk | OWASP | Finding | Fix |
|---|---|---|---|
| Medium | A05 Security Misconfiguration | No browser security headers. | Every response now carries a strict CSP (own scripts, styles and WebSocket only; `frame-ancestors 'self'`), plus `nosniff`, `X-Frame-Options: SAMEORIGIN`, `Referrer-Policy`, `Permissions-Policy` and `COOP`. HSTS is sent on HTTPS outside development. All pages were loaded under the CSP with no violations. |
| Medium | A07 Identification and Authentication Failures | `X-Forwarded-For` was trusted from any address. The app port is published, so a client reaching it directly could fake its IP and get past the login, PIN and room-creation rate limits. | Forwarded headers are now trusted only from private, Docker and loopback networks, which is where NPM connects from. |
| Medium | A04 Insecure Design | The SignalR hub had no throttling. Room codes (331,776 possibilities) could be guessed through the hub, even though the REST lookup is limited. | At most 20 failed joins per minute per IP (`HubGuard`). |
| Low | A04 Insecure Design | One phone could flood a room with in-game messages. | A token bucket per connection: 40 messages per second, burst 80. Gameplay peaks at about 20 per second (drawing strokes). |

## Reviewed and fine

- **A01 Broken Access Control.** All `/api/admin/*` routes except login need the admin cookie. Head Elf actions check the caller is the Head Elf. A player can only act as their own seat (the hub maps connection → player). The TV needs its 128-bit host token. Extra watch-only screens need a separate 128-bit watch token and can't send commands (see "Watch-only screens" below). Phones rejoin with a 128-bit token compared in constant time.
- **A02 Cryptographic Failures.** Admin passwords and the host PIN use ASP.NET Core's PBKDF2 `PasswordHasher`. The admin cookie is `HttpOnly`, `SameSite=Strict`, and `Secure` over HTTPS. Data-protection keys persist on a volume. Tokens come from `RandomNumberGenerator`.
- **A03 Injection.** There is no raw SQL (EF Core, parameterised everywhere). React escapes all user text (names, notes, clues, answers). The only `dangerouslySetInnerHTML` is the QR code SVG generated locally from the join URL. The admin TV preview accepts messages only from the same origin.
- **A04 Insecure Design.** Input is bounded everywhere: names are 16 characters, notes 80 (with a cooldown), drawings capped in strokes and points, imports at most 2,000 items, SignalR messages at most 64 KB. Reactions are rate-limited.
- **A06 Vulnerable and Outdated Components.** `npm audit`: 0 vulnerabilities. `dotnet list package --vulnerable --include-transitive`: none. Dependabot is enabled; the .NET 11 image bumps (#13, #15) are deliberately on hold until the app targets net11.0.
- **A08 Software and Data Integrity Failures.** CI builds the image from the repository; there is no CDN code (no external scripts or fonts).
- **A09 Security Logging and Monitoring Failures.** Joins, room lifecycle and failures are logged. Game history is kept in Postgres.
- **A10 Server-Side Request Forgery.** The server makes no outbound requests.
- **Container.** The image is the chiseled .NET runtime (no shell, package manager or root user) and runs as the non-root `app` user (UID 1654). See [Chiseled runtime image](#chiseled-runtime-image-2026-12-30-198). Postgres is not published to the host. Compose refuses to start without `POSTGRES_PASSWORD`.

## Google Analytics (optional, added 2026-12-25)

Off unless `GA_MEASUREMENT_ID` is set. When it's on, the CSP adds only Google's documented GA4 hosts: `https://*.googletagmanager.com` for scripts, and `*.google-analytics.com`, `*.analytics.google.com` and `*.googletagmanager.com` for connections and images. The ID must match `^G-[A-Z0-9]{4,20}$` on the server and again on the client before it's used in a script URL. Page paths are scrubbed so room codes never reach Google, and no names or typed text are sent. The snippet is set up from the app's own bundle, not an inline script, so `script-src` still needs no `'unsafe-inline'`. Visitors can switch analytics off on the Privacy page (remembered in local storage), and it never loads for browsers sending Global Privacy Control or Do Not Track.

## Recommendations (not code changes)

1. **Use a host PIN of 6 or more characters.** Even rate-limited (10 tries per minute per IP), a 3-digit PIN falls in under two hours.
2. **Don't expose the app port to the internet.** Only NPM should reach it: firewall port 8080, or bind it to the LAN or Docker network.
3. **Set `ADMIN_PASSWORD` in `.env`.** Otherwise a generated password is printed once to the container console on first start (never to Admin → Logs).
4. **Snapshots hold seat tokens.** `room_snapshots` stores player and host tokens so parties survive restarts. They are only useful while a party is live (rooms expire after 8 hours idle). Keep database backups private.

## OWASP ZAP baseline scan (2026-12-25)

Run against the production Docker image (`docker build`, served on a local port):

```sh
docker run --rm -t ghcr.io/zaproxy/zaproxy:stable zap-baseline.py -t http://host.docker.internal:5081
```

Result: **0 failures, 63 passes, 5 warnings**, all reviewed and accepted:

| Warning | Risk | Decision |
| --- | --- | --- |
| CSP: `style-src 'unsafe-inline'` | Medium | Kept. React sets inline styles for live values (ticker speed, timers, tilts). Injecting a style would first need an HTML injection, which React's escaping prevents, and `script-src` stays strict. |
| Cross-Origin-Embedder/Resource-Policy missing | Low | Not needed: the app uses no cross-origin isolation features (SharedArrayBuffer etc.) and loads nothing from other origins. |
| Suspicious comments | Info | False positive: the `/admin` link text inside minified JavaScript. |
| Storable and cacheable content | Info | Expected for the static client files. |
| Modern web application | Info | Informational only. |

Re-run it against your own host after deploying: `zap-baseline.py -t https://your-party-host`.

## Follow-up scan (2026-12-26): Semgrep, Trivy, gitleaks

Run with the new `Security scan` CI job and `scripts/local-ci.sh`:

| Tool | Result | Action |
|---|---|---|
| Semgrep (`p/default`, `p/csharp`, `p/typescript`, `p/react`) | **CSP allowed unencrypted WebSockets** (`ws://host` next to `wss://host` in `connect-src`) | Fixed: `wss://` only on HTTPS pages, `ws://` only when the page itself is plain HTTP (local development, LAN). Production is HTTPS behind the proxy (`X-Forwarded-Proto` is trusted from private networks), so it never allows plaintext sockets. The remaining `ws://` is marked as a reviewed exception. |
| Semgrep | Dependabot had no **cooldown** (4 ecosystems) | Fixed: 7-day cooldown, so a newly published (possibly hijacked) version isn't proposed on day one. |
| Trivy filesystem (vulnerabilities, secrets, misconfiguration) | Clean at MEDIUM and above | None |
| gitleaks, full history (79 commits) | No leaks | None |

Noted, not changed: the site sends **two HSTS headers**, one from the app (30 days) and one from Nginx Proxy Manager (2 years, `includeSubDomains; preload`). Browsers use the first, so the effective policy is 30 days. **Since fixed:** see [One HSTS header](#one-hsts-header-2026-12-28-197).

## Chiseled runtime image (2026-12-30, #198)

The runtime image moved from `aspnet:10.0` (Ubuntu with a shell and apt) to `aspnet:10.0-noble-chiseled-extra`. "Extra" keeps ICU and tzdata, which the app needs: answer matching normalises accented text, and `TZ` decides which day it is for the edition calendar. The server logs a warning if `TZ` is set but the zone can't be loaded.

Trivy, OS packages, same app build:

| Image | Size | Findings | Packages flagged |
|---|---|---|---|
| `aspnet:10.0` (before) | 356 MB | 35 medium, 5 low | 15 |
| `aspnet:10.0-noble-chiseled-extra` (now) | 253 MB | 27 medium | 7 (libc6, libgcc/libstdc++, openssl, libicu) |

No high or critical findings in either. Three libc6 findings have an Ubuntu fix that Microsoft's base image hasn't picked up yet; the tag floats, so the next build after their rebuild takes it. The CI gate stays at high and critical with fixes available.

With no shell, the container health check is the app itself (`dotnet NorthPole.Api.dll healthcheck`): it calls only `http://127.0.0.1:<port>/api/health`, takes no other input, times out after 3 seconds and exits 0 or 1. Key backups use `docker compose cp` instead of `tar` inside the container ([deployment.md](deployment.md#backups)). Checked for Intel and ARM: the base image is published for both, and the release workflow builds both.

## Wake lock and installable app (2026-12-30, #63)

- **Screen Wake Lock** is requested only from our own pages: `Permissions-Policy` now says `screen-wake-lock=(self)`, so a framed page can't keep a screen on. The TV holds it while a party is open, phones from the first game to the podium; it's released in the lobby, when leaving, and by the browser whenever the tab is hidden. Refusals (battery saver, no HTTPS) are ignored.
- **Web-app manifest** (`/manifest.webmanifest`) and its icons are static files from the app itself. The CSP adds `manifest-src 'self'` and `worker-src 'none'`: there is **no service worker**, so nothing is cached for offline use and `/api` and `/hub` responses can never be served stale. A service worker is left for later in #63.
- Static files other than Vite's fingerprinted `/assets/*` are sent with `Cache-Control: no-cache`, so a new manifest, icon or `index.html` reaches installed apps on their next launch.
- No personal data is involved: the manifest and icons are the same for everyone.

## Rate limits per address (2026-12-27, #89)

One shared limit covered room codes and public content, so ten phones on one Wi-Fi could lock themselves out. While splitting it:

| Finding | Action |
|---|---|
| Room codes shared a budget with public content | Only wrong codes count now, still 60 a minute per address. Once it's used up, right codes are refused too, so the answer gives nothing away. |
| The Hall of Fame, the heaviest public database query, had **no limit** | Fixed: 60 a minute per address, shared with player records |
| Limits counted single IPv6 addresses, and one home has billions | Fixed: every limit, including logins and joins, counts an IPv6 /64 as one address |

## Admin sessions (2026-12-27)

| Finding | Action |
|---|---|
| Sign-in cookies were never checked against the database. A **removed admin kept access** for up to 14 days (longer while active), and changing a password didn't end sessions on other devices. | Fixed: a security stamp per account, checked on every request that carries the cookie. |
| Changing a password had no limit on wrong guesses of the current one | Fixed: shares the login limit (10 a minute per address) |

Everyone has to sign in once more after this update, because older cookies carry no stamp.

## Two-step admin sign-in (2026-12-27, #92)

Optional per admin: TOTP codes (RFC 6238, using Otp.NET) with 10 single-use recovery codes.

- **A password alone never signs in.** It gives a 5-minute cookie with its own encryption purpose, which only the code step accepts.
- **Codes** are 6 digits, one 30-second step early or late at most. The database records the last step used in the same statement that checks it, so a code can't be used twice, even at the same moment.
- **Guessing** is limited to 5 wrong codes per account in 15 minutes, on top of 10 tries a minute per address. Only someone with the password gets that far. The count is in memory, so a restart clears it.
- **Secrets** are encrypted with the Data Protection keys and tied to the account. Recovery codes are 80 random bits, stored as SHA-256 hashes. Neither is logged or shown again.
- **Turning it on or off, or having it reset,** signs that admin out everywhere else, and is in the audit log. So are wrong codes and used recovery codes.
- **The QR code is drawn in the browser.** The secret goes to no other service.

Also fixed: refusing an unknown username was faster than refusing a wrong password, so timing could reveal which admin names exist. Both now do the same work.

## Wrong admin passwords (2026-12-28, #199)

Passwords were limited to 10 tries a minute per address, so someone with many addresses could guess faster. Now there's also a limit per username: 10 wrong passwords in 15 minutes, wherever they come from.

- **It can't be used to lock an admin out.** A browser that has signed in to the account before carries an encrypted cookie, and has its own 10 tries. The cookie never signs anyone in or skips the two-step code.
- **It doesn't say which usernames exist.** Made-up ones are counted and refused the same way, before any password is checked.
- **What's left:** during an attack, a browser that has never signed in to the account has to wait. Counts are in memory, so restarting the app clears them.

## One HSTS header (2026-12-28, #197)

The app sends `Strict-Transport-Security: max-age=63072000` (2 years) on HTTPS, so every host has it whatever proxy is in front. **Turn off HSTS in Nginx Proxy Manager**, or browsers get two headers. It leaves out `includeSubDomains`, which would force HTTPS on a host's unrelated subdomains.

## Watch-only screens (2026-12-29, #10)

A second TV can show the party from a link on the main TV ("Add a screen").

- **Its own secret.** Each room has a random 128-bit watch token, separate from the host token and compared in constant time. A shared watch link never gives control: the hub gives the screen the `Watcher` role, and every command needs a player or the host (`HostAdvance` checks for the host).
- **Kept out of logs.** The link is `/watch/CODE#token`. Browsers never send the `#fragment` to the server, so the token doesn't reach proxy logs or `Referer` headers. The watch page saves it for the tab and then wipes it from the address bar. Only the main TV's join reply carries it; snapshots don't.
- **Limited.** At most 3 extra screens per room, and wrong tokens count toward the per-address failed-join limit (20 a minute), the same as wrong host tokens.
- **What's left:** anyone who has the link can watch until the party ends, so treat it like the room code. Starting a new party makes a new link. Watch tokens are saved in `room_snapshots` with the other seat tokens.
