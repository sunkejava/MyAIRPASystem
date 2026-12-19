# SQLite schema upgrade process

The API currently uses SQLite as its default database. Startup runs EF Core `EnsureCreatedAsync` for a brand-new empty database, then `SqliteSchemaUpgrade.ApplyAsync` on every startup.

## Current baseline

- `SchemaMigrations` records the applied schema baseline (`Version = 1`).
- The upgrade is additive and idempotent: missing support tables, columns and indexes are created with `IF NOT EXISTS` / metadata checks.
- Legacy tenant/company/system rows without codes receive stable `legacy-<Id>` codes.
- Legacy task rows receive a TraceId and safe defaults for retry and approval fields.
- Existing task, company and tenant records are preserved; no destructive table rebuild is performed.

## Deployment rule

1. Stop the API/Worker before upgrading.
2. Back up the SQLite database and verify the backup file.
3. Deploy the new application version and start it once; schema upgrades run during startup.
4. Check `/health/ready`, application logs and the task/tenant data before reopening traffic.

The current implementation does not provide schema downgrade scripts. Rollback means stopping the new version and restoring the pre-upgrade database backup. PostgreSQL/MySQL migration support is not implemented yet; do not point this SQLite migration runner at another provider.
