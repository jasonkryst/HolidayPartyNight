# CI/CD, branch protection and releases

For the Holiday Party Night repository ([jasonkryst/HolidayPartyNight](https://github.com/jasonkryst/HolidayPartyNight), renamed from Christmas2026 in December 2026; GitHub redirects the old URLs). The container image keeps its original name, `ghcr.io/jasonkryst/christmas2026`.

Matches the setup in BookWheel and MyFinances.

## Branch protection: the "Protect main" ruleset

The repository ruleset (Settings → Rules → Rulesets) applies to the default branch:

- **No deleting `main` and no force pushes.**
- **Changes arrive by pull request only.** Squash merge only; stale approvals are dismissed on push. No approving review is required, because this is a solo project, the same as MyFinances.
- **Required status checks, and the branch must be up to date with `main`:**
  - `PR title`
  - `actionlint`
  - `secret-scan`
  - `Server (build + tests)`
  - `Client (typecheck + lint + build)`
  - `Docker image`
  - `E2E (Playwright)` (browser tests against the production image)
  - `Security scan` (Semgrep code scan + Trivy dependencies, secrets and config)
- **Code scanning gate:** CodeQL and Trivy results in the Security tab must have no errors and no high-or-higher security alerts. (Public repos only; see [Going private](#going-private).)
- **Copilot code review** on each push to a PR.
- **Bypass:** repository admins, through a pull request only. That's for emergencies; nobody can push straight to `main`.

The ruleset is stored as code in [`.github/rulesets/protect-main.json`](../.github/rulesets/protect-main.json). To re-apply it after editing:

```bash
gh api -X PUT repos/jasonkryst/HolidayPartyNight/rulesets/<id> --input .github/rulesets/protect-main.json
```

To create it from scratch, use `-X POST repos/jasonkryst/HolidayPartyNight/rulesets`.

## Workflows

| Workflow | When | What |
|---|---|---|
| `ci.yml` | PRs, pushes to main | Conventional PR title; actionlint; gitleaks (full history); server build, tests and vulnerable-NuGet check; client typecheck, lint, build and `npm audit`; Docker image build → **container smoke test** (starts against Postgres, checks `/api/health` reports the right version and the client is served) → **Trivy gate** (fixable CRITICAL/HIGH fail) → SARIF to the Security tab. On `main`, pushes the multi-arch image as `:main` and `:sha-<commit>`. |
| `ci.yml` → `E2E (Playwright)` | PRs, pushes to main | Builds the production image (sharing the image job's cache), starts it with a throwaway Postgres and admin, and runs the Playwright suite in `e2e/` with Chromium: security headers and no CSP violations, a TV and three phones joining, a lobby theme switch (Party Night's colours apply and clear again), starting the first game, the tallest phone screens at 320×568 (no control hidden behind the bottom bar), and Admin → Editions → Preview a date. On failure the HTML report and traces are uploaded as the `playwright-report` artifact (7 days). |
| `ci.yml` → `Security scan` | PRs, pushes to main | **Semgrep** (`p/default`, `p/csharp`, `p/typescript`, `p/react`; any finding fails) and **Trivy filesystem** (vulnerable dependencies, secrets, Dockerfile misconfiguration; fixable CRITICAL/HIGH fail). Free and identical in a private repo. Paths to skip are in `.semgrepignore`; a reviewed false positive gets a `// nosemgrep: <rule> -- reason` comment. |
| `codeql.yml` | PRs, main, weekly | CodeQL `security-extended` for C# and TypeScript. **Optional extra while the repo is public**; skips itself in a private repo. |
| `dependency-review.yml` | PRs | Blocks new dependencies with high-severity advisories. **Public only**, like CodeQL; Trivy is the required dependency gate. |
| `release.yml` | Pushes to main | release-please (see below), then publishes the release images |

Every job runs on every PR, with no path filters, so a required check is never left pending.

## Running the checks locally

`scripts/local-ci.sh` runs the same gate on your machine with Docker: actionlint, gitleaks (full history), Semgrep, Trivy filesystem, the server build/tests/NuGet audit, the client lint/build/`npm audit`, the Docker build, the Playwright browser tests against that image, and a Trivy image scan.

```bash
scripts/local-ci.sh                          # everything
scripts/local-ci.sh --only semgrep,trivy-fs  # just the security scans
scripts/local-ci.sh --skip docker,trivy-image
```

### Browser tests (Playwright)

The suite lives in `e2e/` (its own `package.json`, so test tooling never reaches the app's dependencies). `scripts/e2e.sh` starts a built image with a throwaway Postgres and random admin credentials on `127.0.0.1:18080`, runs the tests and removes the containers:

```bash
docker build -t christmas2026:e2e . && scripts/e2e.sh   # same as CI
scripts/e2e.sh -g party                                   # extra args go to `playwright test`
E2E_KEEP=1 scripts/e2e.sh                                 # leave the containers running to poke at
cd e2e && npx playwright show-report                      # after a failure: steps, screenshots, traces
```

To run against a dev server instead: `cd e2e && BASE_URL=http://localhost:5173 ADMIN_PASSWORD=… npx playwright test`.

The suite runs on one worker with every browser on one IP (like a family on one Wi-Fi), so the app's real rate limits apply: keep it to a few new parties and logins per minute rather than loosening the limits for tests. Tests fail on any console error, which includes CSP violations.

It reads image versions from the local CI kit's `kit.env` when present (`$LOCAL_CI_KIT`, default `../local-ci-kit`) and reuses its `trivy-cache` volume, so refresh the kit's databases monthly (`bin/pull-all.sh`). A local pass is evidence, not a merge gate.

## Going private

The required checks already work in a private repository. When you switch (Settings → General → Danger Zone → Change visibility):

1. **Upgrade to GitHub Pro** first, or the "Protect main" ruleset stops being enforced on a private repo.
2. **Remove the `code_scanning` rule** from `.github/rulesets/protect-main.json` and re-apply it (it needs GitHub Advanced Security). Semgrep and Trivy still gate every PR through the `Security scan` check.
3. CodeQL and dependency-review skip themselves; Security-tab uploads are skipped quietly.
4. **Make the container package private** (Packages → christmas2026 → settings), run `docker login ghcr.io` on the server with a read-only packages token, and add a retention job that deletes old image versions (private package storage is limited).
5. Note: existing public forks stay public as separate copies.

## Automatic versioning

Versions follow [SemVer](https://semver.org/), driven by **conventional commit titles**. A squash merge uses the PR title, and the `PR title` check enforces the format:

| Title | Effect |
|---|---|
| `feat: Cookie Jar Dare` | Minor release (1.0.0 → 1.1.0) |
| `fix(phone): toast covers buttons` | Patch release (1.1.0 → 1.1.1) |
| `perf: …` | Patch release |
| `feat!: …`, or `BREAKING CHANGE:` in the body | Major release |
| `docs:`, `chore:`, `ci:`, `test:`, `refactor:`, `build:`, `style:` | No release (hidden from the changelog) |

The flow:

1. A merge to `main` runs `release.yml`. release-please opens or updates a **release PR** (`chore(main): release X.Y.Z`). That PR bumps `Directory.Build.props`, `src/client/package.json` and its lock file, and writes `CHANGELOG.md`.
2. The workflow turns on **auto-merge** for the release PR, so it merges by itself once CI passes.
3. When it merges, release-please tags `vX.Y.Z` and creates the GitHub release. The `publish` job then builds the image, runs the Trivy gate, and pushes `ghcr.io/jasonkryst/christmas2026:X.Y.Z`, `:X.Y`, `:X` and **`:latest`**.

The running version shows at `/api/health` and at the bottom of the home page. CI builds report `X.Y.Z-ci.<run>+<sha>`.

**History:** v1.0.0 to v1.2.0 were released by hand on Christmas Day. release-please continues from v1.2.0 (`bootstrap-sha` in `release-please-config.json`).

**Republishing a release's images:** Actions → Release → Run workflow → tag `vX.Y.Z`.

**Secret needed:** `RELEASE_PLEASE_TOKEN`, a fine-grained PAT with *Contents* and *Pull requests* read/write on this repo. A PR opened with the default `GITHUB_TOKEN` gets no CI runs, so it could never pass the required checks.

## Image tags (for `APP_TAG` in `.env`)

| Tag | Moves when | Use it for |
|---|---|---|
| `latest` | A release is published | Production (the default) |
| `1`, `1.2` | A matching release is published | Production, staying within a major or minor version |
| `1.2.3` | Never (fixed) | Pinning and rollback |
| `main` | Every merge to main | Trying unreleased changes |
| `sha-<commit>` | Never (fixed) | Debugging one build |

To roll back, set `APP_TAG=1.2.2`, then run `docker compose up -d`.
