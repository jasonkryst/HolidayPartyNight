#!/usr/bin/env bash
# Browser tests against a production image: starts the image with a throwaway Postgres, runs the
# Playwright suite in e2e/, then removes the containers. Used by CI (the "E2E" job) and locally:
#
#   docker build -t christmas2026:e2e .
#   scripts/e2e.sh                      # image christmas2026:e2e on port 18080
#   IMAGE=christmas2026:ci scripts/e2e.sh -g "party"   # extra args go to `playwright test`
#
# Needs Docker and Node 24. Installs the e2e packages and Chromium on first run.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
IMAGE="${IMAGE:-christmas2026:e2e}"
PORT="${E2E_PORT:-18080}"
NET=e2e-net DB=e2e-db APP=e2e-app
# Throwaway credentials for a database and admin that live only as long as this run (random, never printed).
rand() { head -c 24 /dev/urandom | od -An -tx1 | tr -d ' \n'; }
DB_PASSWORD="$(rand)"
export ADMIN_USERNAME=e2e-admin
export ADMIN_PASSWORD="$(rand)"
export BASE_URL="http://127.0.0.1:$PORT"
export E2E_APP="$APP" E2E_DB="$DB" # lets a test run a command inside the containers

cleanup() {
  if [ "${E2E_KEEP:-}" != 1 ]; then
    docker rm -f "$APP" "$DB" >/dev/null 2>&1 || true
    docker network rm "$NET" >/dev/null 2>&1 || true
  fi
}
trap cleanup EXIT
cleanup

docker network create "$NET" >/dev/null
docker run -d --name "$DB" --network "$NET" -e POSTGRES_DB=northpole -e POSTGRES_USER=northpole \
  -e POSTGRES_PASSWORD="$DB_PASSWORD" postgres:17-alpine >/dev/null
for _ in $(seq 1 30); do docker exec "$DB" pg_isready -h 127.0.0.1 -U northpole -d northpole >/dev/null 2>&1 && break; sleep 2; done

docker run -d --name "$APP" --network "$NET" -p "127.0.0.1:$PORT:8080" \
  -e ConnectionStrings__Default="Host=$DB;Port=5432;Database=northpole;Username=northpole;Password=$DB_PASSWORD" \
  -e Admin__Username="$ADMIN_USERNAME" -e Admin__Password="$ADMIN_PASSWORD" "$IMAGE" >/dev/null
for i in $(seq 1 45); do
  curl -fsS "$BASE_URL/api/health" >/dev/null 2>&1 && break
  [ "$i" = 45 ] && { echo "app did not become healthy" >&2; docker logs "$APP" >&2; exit 1; }
  sleep 2
done

cd "$ROOT/e2e"
[ -d node_modules/@playwright/test ] || npm ci
# Chromium (with its Linux system libraries in CI, which come from the job's cache when it has them).
started=$(date +%s)
if [ -n "${CI:-}" ]; then npx playwright install --with-deps chromium; else npx playwright install chromium; fi
echo "Browser setup took $(( $(date +%s) - started ))s (CI cache hit: ${PLAYWRIGHT_CACHE_HIT:-n/a})"

status=0
npx playwright test "$@" || status=$?
if [ "$status" != 0 ]; then echo "--- app logs (last 80 lines)"; docker logs --tail 80 "$APP" 2>&1 || true; fi
exit "$status"
