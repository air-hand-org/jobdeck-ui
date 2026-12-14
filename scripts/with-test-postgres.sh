#!/usr/bin/env bash
set -euo pipefail

workdir=$(mktemp -d "${TMPDIR:-/tmp}/ui-test.XXXXXXXXXX")
project="ui-test-$(printf '%s' "${workdir##*.}" | tr '[:upper:]' '[:lower:]')"
compose=(docker compose --project-name "$project" --file scripts/test-postgres.compose.yaml)
cleanup() {
  local status=$?
  if (( status != 0 )); then
    "${compose[@]}" logs postgres || true
  fi
  "${compose[@]}" down --volumes || true
  rmdir "$workdir"
}
trap cleanup EXIT

"${compose[@]}" up --detach --wait --wait-timeout 90 postgres
address=$("${compose[@]}" port postgres 5432)
export POSTGRES_PORT="${address##*:}"
export UI_TEST_POSTGRES="Host=127.0.0.1;Port=$POSTGRES_PORT;Database=ui_test;Username=postgres"
"$@"
