#!/usr/bin/env bash
set -euo pipefail
ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
LMS_BACKEND="${LMS_BACKEND:-dotnet}"
BACKEND_PID=''
FRONTEND_PID=''
cleanup() {
  trap - EXIT INT TERM
  [[ -z "$BACKEND_PID" ]] || kill "$BACKEND_PID" 2>/dev/null || true
  [[ -z "$FRONTEND_PID" ]] || kill "$FRONTEND_PID" 2>/dev/null || true
  wait 2>/dev/null || true
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

if [[ "$LMS_BACKEND" == dotnet ]]; then
  if ! command -v "${DOTNET_BIN:-dotnet}" >/dev/null 2>&1; then
    echo "Install .NET 10 SDK or set DOTNET_BIN. See backend-dotnet/README.md." >&2
    exit 1
  fi
  export VITE_API_PROXY_TARGET="${VITE_API_PROXY_TARGET:-http://localhost:5050}"
elif [[ "$LMS_BACKEND" == node ]]; then
  export VITE_API_PROXY_TARGET="${VITE_API_PROXY_TARGET:-http://localhost:3000}"
  if [[ ! -d "$ROOT_DIR/backend/node_modules" ]]; then
    (cd "$ROOT_DIR/backend" && npm ci && npm run prisma:generate)
  fi
else
  echo "LMS_BACKEND must be dotnet or node." >&2
  exit 1
fi
if [[ ! -d "$ROOT_DIR/frontend/node_modules" ]]; then
  (cd "$ROOT_DIR/frontend" && npm ci)
fi

if [[ "$LMS_BACKEND" == dotnet ]]; then
  bash "$ROOT_DIR/backend-dotnet/run.sh" &
else
  (cd "$ROOT_DIR/backend" && exec node src/server.js) &
fi
BACKEND_PID=$!
(cd "$ROOT_DIR/frontend" && exec node node_modules/vite/bin/vite.js --host 127.0.0.1) &
FRONTEND_PID=$!
echo "Starting React with the $LMS_BACKEND backend. API proxy: $VITE_API_PROXY_TARGET"
echo "Press Ctrl+C to stop both servers."
# Portable to macOS Bash 3.2, which has no wait -n.
while kill -0 "$BACKEND_PID" 2>/dev/null && kill -0 "$FRONTEND_PID" 2>/dev/null; do
  sleep 1
done
if ! kill -0 "$BACKEND_PID" 2>/dev/null; then wait "$BACKEND_PID"; else wait "$FRONTEND_PID"; fi
