#!/usr/bin/env bash
set -Eeuo pipefail

SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
REPO_DIR="$SCRIPT_DIR/wsi-server"
OUT_DIR="$SCRIPT_DIR/test-output"
ARTIFACTS_DIR="$OUT_DIR/artifacts"
RESULTS_DIR="$OUT_DIR/test-results"
LOGS_DIR="$OUT_DIR/logs"

if [[ ! -f "$REPO_DIR/Wsi.slnx" ]]; then
  printf 'Solution not found: %s\n' "$REPO_DIR/Wsi.slnx" >&2
  exit 1
fi

command -v docker >/dev/null
command -v dotnet >/dev/null
docker compose version >/dev/null

mkdir -p "$ARTIFACTS_DIR" "$RESULTS_DIR" "$LOGS_DIR" \
  "$OUT_DIR/nuget-packages" "$OUT_DIR/dotnet-home" "$OUT_DIR/tmp"

cd "$REPO_DIR"
printf 'Using .NET SDK %s\n' "$(dotnet --version)"

export DOTNET_CLI_HOME="$OUT_DIR/dotnet-home"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1
export NUGET_PACKAGES="$OUT_DIR/nuget-packages"
export TMPDIR="$OUT_DIR/tmp"
export WSI_TEST_PG="Host=127.0.0.1;Port=55433;Username=postgres;Password=postgres"

COMPOSE_FILE="$REPO_DIR/tests/compose.tests.yaml"
COMPOSE_PROJECT="wsi-tests-$$"
RUN_ID="$(date -u +%Y%m%dT%H%M%SZ)"

compose() {
  docker compose \
    --project-name "$COMPOSE_PROJECT" \
    --file "$COMPOSE_FILE" \
    "$@"
}

cleanup() {
  local status=$?
  trap - EXIT
  compose down --remove-orphans || true
  exit "$status"
}
trap cleanup EXIT

compose up --detach

database_ready=0
for ((attempt = 1; attempt <= 30; attempt++)); do
  if compose exec -T postgres pg_isready -U postgres >/dev/null 2>&1; then
    database_ready=1
    break
  fi
  sleep 2
done

if [[ "$database_ready" -ne 1 ]]; then
  compose logs --no-color postgres 2>&1 \
    | tee "$LOGS_DIR/postgres-startup-$RUN_ID.txt" || true
  printf 'PostgreSQL did not become ready in 60 seconds.\n' >&2
  exit 1
fi

dotnet restore "$REPO_DIR/Wsi.slnx" \
  --artifacts-path "$ARTIFACTS_DIR" \
  2>&1 | tee "$LOGS_DIR/RESTORE-$RUN_ID.txt"

dotnet test "$REPO_DIR/Wsi.slnx" \
  --artifacts-path "$ARTIFACTS_DIR" \
  --no-restore \
  --results-directory "$RESULTS_DIR" \
  --logger "console;verbosity=normal" \
  --logger "trx;LogFileName=Wsi.Tests-$RUN_ID.trx" \
  2>&1 | tee "$LOGS_DIR/TEST-RUN-$RUN_ID.txt"