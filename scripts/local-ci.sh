#!/usr/bin/env bash
# Runs the CI gate on this machine: the same checks as .github/workflows/ci.yml, using Docker for the
# scanners. Useful before pushing, when GitHub Actions is unavailable, and if the repo goes private.
#
#   scripts/local-ci.sh                       all steps
#   scripts/local-ci.sh --only semgrep,trivy-fs
#   scripts/local-ci.sh --skip docker,trivy-image
#
# Steps: actionlint gitleaks semgrep trivy-fs server client docker e2e trivy-image
# Image versions come from the local CI kit's kit.env when it's present ($LOCAL_CI_KIT, default
# ../local-ci-kit), otherwise the defaults below. Trivy reuses the kit's "trivy-cache" volume.
# A local pass is evidence, not a merge gate: GitHub's required checks still decide.
set -uo pipefail
export MSYS_NO_PATHCONV=1   # Git Bash: don't rewrite container paths like /src

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
KIT="${LOCAL_CI_KIT:-$ROOT/../local-ci-kit}"
# shellcheck disable=SC1091
[ -f "$KIT/kit.env" ] && . "$KIT/kit.env"
GITLEAKS_IMAGE="${GITLEAKS_IMAGE:-zricethezav/gitleaks:latest}"
TRIVY_IMAGE="${TRIVY_IMAGE:-aquasec/trivy:latest}"
ACTIONLINT_IMAGE="${ACTIONLINT_IMAGE:-rhysd/actionlint:1.7.12}"
TRIVY_CACHE_VOLUME="${TRIVY_CACHE_VOLUME:-trivy-cache}"
# Keep in step with the "Security scan" job in ci.yml.
SEMGREP_IMAGE="${SEMGREP_IMAGE:-semgrep/semgrep:1.189.0}"
SEMGREP_CONFIGS=(--config p/default --config p/csharp --config p/typescript --config p/react)

# Windows path (C:/...) for Docker Desktop volume mounts; a normal path elsewhere.
W="$(cd "$ROOT" && (pwd -W 2>/dev/null || pwd))"

ONLY="" SKIP=""
while [ $# -gt 0 ]; do
  case "$1" in
    --only) ONLY=",$2,"; shift 2 ;;
    --skip) SKIP=",$2,"; shift 2 ;;
    -h|--help) sed -n '2,14p' "$0"; exit 0 ;;
    *) echo "unknown option: $1" >&2; exit 2 ;;
  esac
done

want() { [ -n "$ONLY" ] && [[ "$ONLY" != *",$1,"* ]] && return 1; [[ "$SKIP" == *",$1,"* ]] && return 1; return 0; }
PASSED=() FAILED=()
run() {
  local name="$1"; shift
  want "$name" || return 0
  printf '\n== %s\n' "$name"
  if "$@"; then PASSED+=("$name"); else FAILED+=("$name"); fi
}

s_actionlint() { docker run --rm -v "$W:/repo" -w /repo "$ACTIONLINT_IMAGE" -color; }
s_gitleaks()   { docker run --rm -v "$W:/repo:ro" "$GITLEAKS_IMAGE" detect --source /repo --no-banner --redact --log-opts=--all; }
# Streams the files git knows about (committed, changed and new, not ignored) to a scanner: the same
# files CI checks out. Reading them through a Windows folder mount takes many times longer.
sources()      {
  (cd "$ROOT" && git ls-files -co --exclude-standard -z | while IFS= read -r -d '' f; do [ -e "$f" ] && printf '%s\0' "$f"; done | tar --null -T - -cf -)
}
s_semgrep()    {
  # On a busy computer rules can time out, and Semgrep then skips the file but still passes. Allow more
  # time than its default 5 seconds a rule, and fail if any rule still didn't finish.
  sources | docker run --rm -i -w /src "$SEMGREP_IMAGE" sh -c 'tar xf - && git init -q . && git add -A && { semgrep scan "$@" --metrics=off --error --timeout 60 2>&1; echo $? > /tmp/code; } | tee /tmp/out
    if grep -q "timeout error" /tmp/out; then echo "Semgrep rules timed out, so the scan is incomplete. Run it again with less running."; exit 1; fi
    exit "$(cat /tmp/code)"' _ "${SEMGREP_CONFIGS[@]}"
}
s_trivy_fs()   {
  sources | docker run --rm -i -v "$TRIVY_CACHE_VOLUME:/root/.cache/trivy" -w /src --entrypoint sh "$TRIVY_IMAGE" -c 'tar xf - && trivy fs "$@" .' _ \
    --scanners vuln,secret,misconfig --severity CRITICAL,HIGH --ignore-unfixed --exit-code 1 --quiet
}
s_server() {
  (cd "$ROOT" && dotnet restore && dotnet build --no-restore -c Release && dotnet test --no-build -c Release) || return 1
  local out; out="$(cd "$ROOT" && dotnet list package --vulnerable --include-transitive 2>&1)"; echo "$out"
  if grep -qiE '\b(High|Critical)\b' <<<"$out"; then echo "A NuGet package has a known High/Critical vulnerability."; return 1; fi
}
s_client() { (cd "$ROOT/src/client" && npm ci --no-fund && npm run lint && npm run build && npm audit --omit=dev --audit-level=high); }
s_docker() { (cd "$ROOT" && docker build -t christmas2026:localci .); }
# Browser tests (Playwright) against the image the docker step built.
s_e2e() { IMAGE=christmas2026:localci "$ROOT/scripts/e2e.sh"; }
s_trivy_image() {
  docker run --rm -v "$TRIVY_CACHE_VOLUME:/root/.cache/trivy" -v /var/run/docker.sock:/var/run/docker.sock "$TRIVY_IMAGE" image \
    --severity CRITICAL,HIGH --ignore-unfixed --exit-code 1 --quiet christmas2026:localci
}

run actionlint  s_actionlint
run gitleaks    s_gitleaks
run semgrep     s_semgrep
run trivy-fs    s_trivy_fs
run server      s_server
run client      s_client
run docker      s_docker
run e2e         s_e2e
run trivy-image s_trivy_image

printf '\n== summary\n'
for s in "${PASSED[@]}"; do printf '   PASS  %s\n' "$s"; done
for s in "${FAILED[@]}"; do printf '   FAIL  %s\n' "$s"; done
[ ${#FAILED[@]} -eq 0 ]
