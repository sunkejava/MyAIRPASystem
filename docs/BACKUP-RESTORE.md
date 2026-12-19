# SQLite backup and restore runbook

The API may keep SQLite in WAL mode and the Worker may write while requests are active. Do not copy only the .db file with Copy-Item/cp: uncheckpointed WAL content can be missed. Use the SQLite online backup API through scripts/sqlite_backup.py.

## Requirements

- Python 3.10 or later on the operations host.
- Read/write access to the database and backup directory.
- Enough free space for at least one complete database snapshot.

## Create and verify a backup

PowerShell:

    py -3 scripts/sqlite_backup.py backup --database E:\MyAIRPA\data\myairpa.db --output-dir E:\MyAIRPA\backups --keep-days 30

Linux/container host:

    python3 scripts/sqlite_backup.py backup --database /srv/myairpa/data/myairpa.db --output-dir /srv/myairpa/backups --keep-days 30

The command uses SQLite's online backup API, checks the source and snapshot with PRAGMA integrity_check, writes to a temporary file, and atomically publishes the completed snapshot. Old files matching myairpa-*.sqlite3 are pruned according to the retention window. Store backups on a separate encrypted volume and restrict access to the service/operations accounts.

Verify a backup before moving it off-host or restoring it:

    py -3 scripts/sqlite_backup.py verify --backup-file E:\MyAIRPA\backups\myairpa-YYYYMMDDTHHMMSSZ.sqlite3

## Restore

1. Stop API and Worker traffic, or restore to a new database path and validate it before switching traffic.
2. Verify the backup file.
3. Restore to a destination that does not exist, or explicitly pass --force to replace an existing database.
4. With --force, the existing destination is renamed to .pre-restore-<UTC timestamp> before the verified snapshot is atomically moved into place.
5. Start the application and check /health/ready, authentication, tenant/company listings, recent task history and audit records.

Example:

    py -3 scripts/sqlite_backup.py restore --backup-file E:\MyAIRPA\backups\myairpa-YYYYMMDDTHHMMSSZ.sqlite3 --database E:\MyAIRPA\restore-test\myairpa.db

Do not restore over a live production database. A backup is not considered operationally proven until a restore drill has been completed against an isolated destination and application-level checks pass.

## Limitations

- This utility is for SQLite only; it does not back up PostgreSQL/MySQL.
- It validates SQLite structural integrity, not application-level business invariants or external files.
- Database backups do not include downloaded reports, screenshots or other files in the artifacts volume. Back up that volume separately and keep its retention policy aligned with the database.
- Retention is based on file modification time. Replicate backups to a separate failure domain; local retention alone does not protect against disk loss or ransomware.
