#!/usr/bin/env bash
set -euo pipefail
umask 077

backup_file="${1:-}"
if [[ -z "${backup_file}" || ! -f "${backup_file}" ]]; then
  echo "Usage: bash scripts/restore-sqlite.sh <backup-file>" >&2
  exit 2
fi

echo "This replaces /app/data/myairpa.db. A pre-restore snapshot will be retained. Type RESTORE to continue."
read -r confirmation
if [[ "${confirmation}" != "RESTORE" ]]; then
  echo "Restore cancelled."
  exit 1
fi

timestamp="$(date -u +%Y%m%dT%H%M%SZ)-$"
docker compose exec -T backend sqlite3 /app/data/myairpa.db ".backup '/app/data/pre-restore-${timestamp}.db'"
docker compose stop backend
restart_backend() { docker compose start backend >/dev/null 2>&1 || true; }
trap restart_backend EXIT

docker compose cp "${backup_file}" backend:/app/data/restore.db
docker compose run --rm --no-deps --entrypoint sh backend -c \
  'sqlite3 /app/data/restore.db "PRAGMA integrity_check;" | grep -qx ok && cp /app/data/restore.db /app/data/myairpa.db && rm -f /app/data/restore.db'

docker compose start backend
trap - EXIT
echo "Restore completed. Verify /health/ready and application data before reopening traffic."
