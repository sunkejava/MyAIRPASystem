#!/usr/bin/env bash
set -euo pipefail
umask 077

timestamp="$(date -u +%Y%m%dT%H%M%SZ)-$"
mkdir -p backups
container_file="/app/data/backup-${timestamp}.db"
output_file="backups/myairpa-${timestamp}.db"

docker compose exec -T backend sqlite3 /app/data/myairpa.db ".backup '${container_file}'"
docker compose cp "backend:${container_file}" "${output_file}"
docker compose exec -T backend rm -f "${container_file}"
sha256sum "${output_file}"
echo "Backup created: ${output_file}"
