import sqlite3
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from sqlite_backup import backup, restore, verify

class SqliteBackupTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
        self.database = self.root / "live.db"
        with sqlite3.connect(self.database) as db:
            db.execute("CREATE TABLE records (id INTEGER PRIMARY KEY, value TEXT NOT NULL)")
            db.execute("INSERT INTO records(value) VALUES ('before-backup')")

    def tearDown(self):
        self.temp.cleanup()

    def test_backup_is_consistent_and_verifiable(self):
        backup_file = backup(self.database, self.root / "backups", keep_days=30)
        verify(backup_file)
        with sqlite3.connect(self.database) as db:
            db.execute("UPDATE records SET value='after-backup'")
        with sqlite3.connect(backup_file) as db:
            value = db.execute("SELECT value FROM records").fetchone()[0]
        self.assertEqual(value, "before-backup")

    def test_restore_requires_force_before_replacing_existing_database(self):
        backup_file = backup(self.database, self.root / "backups", keep_days=30)
        with sqlite3.connect(self.database) as db:
            db.execute("UPDATE records SET value='changed'")
        with self.assertRaises(FileExistsError):
            restore(backup_file, self.database, force=False)
        restore(backup_file, self.database, force=True)
        with sqlite3.connect(self.database) as db:
            value = db.execute("SELECT value FROM records").fetchone()[0]
        self.assertEqual(value, "before-backup")
        self.assertTrue(list(self.root.glob("live.db.pre-restore-*")))

    def test_restore_refuses_same_file(self):
        backup_file = backup(self.database, self.root / "backups", keep_days=30)
        with self.assertRaises(ValueError):
            restore(backup_file, backup_file, force=True)

    def test_corrupt_backup_is_rejected(self):
        backup_file = self.root / "corrupt.sqlite3"
        backup_file.write_bytes(b"not a sqlite database")
        with self.assertRaises(sqlite3.DatabaseError):
            verify(backup_file)

if __name__ == "__main__":
    unittest.main()
