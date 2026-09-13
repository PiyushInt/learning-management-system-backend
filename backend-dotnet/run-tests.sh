#!/usr/bin/env bash
set -euo pipefail
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$SCRIPT_DIR"
DOTNET_BIN="${DOTNET_BIN:-dotnet}"
if [[ -z "${LMS_TEST_ADMIN_CONNECTION:-}" ]]; then
  docker compose up -d --wait test-db
  export LMS_TEST_ADMIN_CONNECTION='Host=127.0.0.1;Port=5436;Database=postgres;Username=lms_test;Password=lms_test_password'
fi
# Each test fixture creates/drops a unique database; no shared database is truncated.
exec "$DOTNET_BIN" test Lms.Api.Tests/Lms.Api.Tests.csproj "$@"
