#!/usr/bin/env python3
"""Safe online backup, verification, and restore for MyAIRPASystem SQLite databases."""
from __future__ import annotations
import argparse, os, sqlite3, sys, tempfile
from contextlib import closing
from datetime import datetime, timedelta, timezone
from pathlib import Path
from urllib.parse import quote

BACKUP_PREFIX = "myairpa-"
BACKUP_SUFFIX = ".sqlite3"

def connect_readonly(path: Path) -> sqlite3.Connection:
    uri = f"file:{quote(str(path.resolve()).replace(os.sep, '/'))}?mode=ro"
    return sqlite3.connect(uri, uri=True, timeout=30)

def check_integrity(connection: sqlite3.Connection) -> None:
    rows = connection.execute("PRAGMA integrity_check").fetchall()
    if rows != [("ok",)]:
        details = "; ".join(str(row[0]) for row in rows[:10])
        raise ValueError(f"SQLite integrity check failed: {details}")

def create_snapshot(source: Path, destination: Path) -> None:
    if not source.is_file():
        raise FileNotFoundError(f"Database file does not exist: {source}")
    destination.parent.mkdir(parents=True, exist_ok=True)
    with closing(connect_readonly(source)) as src:
        check_integrity(src)
        with closing(sqlite3.connect(destination, timeout=30)) as dst:
            src.backup(dst, pages=256, sleep=0.05)
            check_integrity(dst)
            dst.execute("PRAGMA journal_mode=DELETE")
            dst.commit()
    try:
        os.chmod(destination, 0o600)
    except OSError:
        pass  # Windows ACLs are managed by the deployment account.

def backup(database: Path, output_dir: Path, keep_days: int) -> Path:
    if keep_days < 1:
        raise ValueError("--keep-days must be at least 1")
    output_dir.mkdir(parents=True, exist_ok=True)
    stamp = datetime.now(timezone.utc).strftime("%Y%m%dT%H%M%S%fZ")
    target = output_dir / f"{BACKUP_PREFIX}{stamp}{BACKUP_SUFFIX}"
    fd, temp_name = tempfile.mkstemp(prefix=".myairpa-backup-", suffix=".tmp", dir=output_dir)
    os.close(fd)
    temp_path = Path(temp_name)
    try:
        create_snapshot(database, temp_path)
        os.replace(temp_path, target)
    finally:
        temp_path.unlink(missing_ok=True)
    cutoff = datetime.now(timezone.utc) - timedelta(days=keep_days)
    for candidate in output_dir.glob(f"{BACKUP_PREFIX}*{BACKUP_SUFFIX}"):
        try:
            modified = datetime.fromtimestamp(candidate.stat().st_mtime, timezone.utc)
            if candidate != target and modified < cutoff:
                candidate.unlink()
        except FileNotFoundError:
            continue
    return target

def verify(backup_file: Path) -> None:
    if not backup_file.is_file():
        raise FileNotFoundError(f"Backup file does not exist: {backup_file}")
    with closing(connect_readonly(backup_file)) as connection:
        check_integrity(connection)
        tables = connection.execute(
            "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'"
        ).fetchone()[0]
        if tables < 1:
            raise ValueError("Backup contains no application tables")

def restore(backup_file: Path, database: Path, force: bool) -> None:
    if backup_file.resolve() == database.resolve():
        raise ValueError("Backup and destination must be different files")
    verify(backup_file)
    if database.exists() and not force:
        raise FileExistsError("Destination exists; pass --force to replace it")
    database.parent.mkdir(parents=True, exist_ok=True)
    fd, temp_name = tempfile.mkstemp(prefix=".myairpa-restore-", suffix=".tmp", dir=database.parent)
    os.close(fd)
    temp_path = Path(temp_name)
    try:
        create_snapshot(backup_file, temp_path)
        if database.exists():
            stamp = datetime.now(timezone.utc).strftime("%Y%m%dT%H%M%SZ")
            preserved = database.with_name(f"{database.name}.pre-restore-{stamp}")
            os.replace(database, preserved)
            try:
                os.replace(temp_path, database)
            except Exception:
                os.replace(preserved, database)
                raise
        else:
            os.replace(temp_path, database)
    finally:
        temp_path.unlink(missing_ok=True)

def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    p = commands.add_parser("backup", help="Create an online consistent backup")
    p.add_argument("--database", type=Path, required=True)
    p.add_argument("--output-dir", type=Path, required=True)
    p.add_argument("--keep-days", type=int, default=30)
    p = commands.add_parser("verify", help="Verify a backup file")
    p.add_argument("--backup-file", type=Path, required=True)
    p = commands.add_parser("restore", help="Restore a verified backup")
    p.add_argument("--backup-file", type=Path, required=True)
    p.add_argument("--database", type=Path, required=True)
    p.add_argument("--force", action="store_true")
    return parser

def main(argv: list[str] | None = None) -> int:
    args = build_parser().parse_args(argv)
    try:
        if args.command == "backup":
            result = backup(args.database, args.output_dir, args.keep_days)
            print(f"Backup created and verified: {result}")
        elif args.command == "verify":
            verify(args.backup_file)
            print(f"Backup integrity OK: {args.backup_file}")
        else:
            restore(args.backup_file, args.database, args.force)
            print(f"Restore completed and verified: {args.database}")
        return 0
    except (OSError, sqlite3.Error, ValueError) as exc:
        print(f"ERROR: {exc}", file=sys.stderr)
        return 2

if __name__ == "__main__":
    raise SystemExit(main())
