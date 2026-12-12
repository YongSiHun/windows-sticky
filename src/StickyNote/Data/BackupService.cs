using System;
using System.IO;
using System.Linq;
using StickyNote.Models;
using StickyNote.Utilities;

namespace StickyNote.Data
{
    public sealed class BackupService
    {
        private readonly StorageService storage;
        private readonly Func<DateTime> utcNow;
        // BAK: use UTC for automatic backup names.
        public BackupService(StorageService storage) : this(storage, () => DateTime.UtcNow)
        {
        }

        // CLK: deterministic collision regression.
        internal BackupService(StorageService storage, Func<DateTime> utcNow)
        {
            this.storage = storage;
            this.utcNow = utcNow;
        }

        // BAK: validate before exporting to the resolved path.
        public void Export(string path, BackupDocument snapshot)
        {
            string full = Path.GetFullPath(path);
            if (IsLivePath(full)) throw new InvalidOperationException("Cannot export over application data.");
            Write(full, snapshot);
        }

        // BAK: write a validated snapshot to disk.
        private static void Write(string path, BackupDocument snapshot)
        {
            Validation.Notes(snapshot.notes);
            Validation.Settings(snapshot.settings);
            AtomicFile.Write(path, Json.Write(snapshot));
        }

        // PATH: protect managed files including archived originals.
        private bool IsLivePath(string full)
        {
            var root = Path.GetFullPath(storage.Root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return false;
            var relative = full.Substring(root.Length);
            return ManagedPath(relative, "notes.json") || ManagedPath(relative, "settings.json")
                || ManagedPath(relative, "restore.pending.json") || ManagedPath(relative, "logs")
                || ManagedPath(relative, "backups");
        }

        // PATH: match managed names, sidecars and directories.
        private static bool ManagedPath(string relative, string name)
        {
            return relative.Equals(name, StringComparison.OrdinalIgnoreCase)
                || relative.StartsWith(name + ".", StringComparison.OrdinalIgnoreCase)
                || relative.StartsWith(name + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || relative.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase);
        }

        // BAK: bound and validate a backup through the same file handle.
        public BackupDocument Import(string path)
        {
            return StorageService.ReadBackupFile(path);
        }

        // BAK: unique names; retain latest ten.
        public void AutomaticBackup(BackupDocument current)
        {
            string directory = Path.Combine(storage.Root, "backups");
            Directory.CreateDirectory(directory);
            Write(Path.Combine(directory, "backup-" + utcNow().ToString("yyyyMMdd-HHmmss-fffffff") + "-" + Guid.NewGuid().ToString("N") + ".json"), current);
            foreach (var file in Directory.GetFiles(directory, "backup-*.json").OrderByDescending(File.GetLastWriteTimeUtc).Skip(10))
            {
                File.Delete(file);
            }
        }
    }
}
