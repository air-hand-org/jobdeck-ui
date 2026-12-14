#!/usr/bin/env bash
set -euo pipefail

MIGRATOR_EXECUTE=true ConnectionStrings__Postgres="$UI_TEST_POSTGRES" src/bff/bin/migrator

tbls doc --config .tbls.yml --dsn "postgres://postgres@127.0.0.1:${POSTGRES_PORT}/ui_test?sslmode=disable" --rm-dist
# The server build and architecture vary across machines.
jq 'del(.driver.database_version)' docs/schema/schema.json > docs/schema/schema.json.tmp
mv docs/schema/schema.json.tmp docs/schema/schema.json
