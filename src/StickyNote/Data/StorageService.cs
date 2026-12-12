using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using StickyNote.Models;
using StickyNote.Services;
using StickyNote.Utilities;

namespace StickyNote.Data
{
    public sealed class StorageService : IDisposable
    {
        private const string NotesFile = "notes.json";
        private const string SettingsFile = "settings.json";
        private const string JournalFile = "restore.pending.json";
        private readonly LogService log;
        private readonly SemaphoreSlim gate = new SemaphoreSlim(1, 1);
        private long savedRevision = -1;
        private volatile bool recoveryBlocked;
        public string Root { get; private set; }
        public bool RecoveryBlocked { get { return recoveryBlocked; } }
        public bool IsFirstRun { get; private set; }
        public bool Recovered { get; private set; }
        // INIT: prepare the data directory.
        public StorageService(string root, LogService log)
        {
            Root = Path.GetFullPath(root);
            this.log = log;
            Directory.CreateDirectory(Root);
        }

        // LOAD: validate the primary document and recover from its backup if possible.
        private T Load<T>(string file, Func<T> empty, Action<T> validate)
        {
            string path = Path.Combine(Root, file);
            try
            {
                var data = Json.ReadFile<T>(path);
                validate(data);
                return data;
            }
            catch (FileNotFoundException)
            {
                return Recover(path, empty, validate, true);
            }
            catch (NotSupportedException e)
            {
                log.Write("schema-" + file, e);
                recoveryBlocked = true;
                return empty();
            }
            catch (Exception e)
            {
                log.Write("load-" + file, e);
                return Recover(path, empty, validate, false);
            }
        }

        // BAK: preserve the original bytes and keep the known-good backup.
        private T Recover<T>(string path, Func<T> empty, Action<T> validate, bool primaryMissing)
        {
            if (RecoveryBlocked) return empty();
            try
            {
                var backup = Json.ReadFile<T>(path + ".bak");
                validate(backup);
                AtomicFile.Write(path, Json.Write(backup), ArchivePath(path, ".corrupt-"));
                Recovered = true;
                return backup;
            }
            catch (FileNotFoundException)
            {
                recoveryBlocked = !primaryMissing;
            }
            catch (Exception failure)
            {
                log.Write("recovery-" + Path.GetFileName(path), failure);
                recoveryBlocked = true;
            }
            return empty();
        }

        // LOAD: read both versioned documents under the storage gate.
        public BackupDocument Load()
        {
            gate.Wait();
            try
            {
                ReplayPendingRestore();
                IsFirstRun = !DocumentExists(NotesFile) && !DocumentExists(SettingsFile);
                return new BackupDocument
                {
                    notes = Load(NotesFile, () => new NoteDocument(), Validation.Notes),
                    settings = Load(SettingsFile, () => new Settings(), Validation.Settings)
                };
            }
            finally
            {
                gate.Release();
            }
        }

        // IO: detect a primary document or its previous good copy.
        private bool DocumentExists(string name)
        {
            var path = Path.Combine(Root, name);
            return File.Exists(path) || File.Exists(path + ".bak");
        }

        // REC: finish the journal before loading live documents.
        private void ReplayPendingRestore()
        {
            string journal = Path.Combine(Root, JournalFile);
            try
            {
                var pending = ReadBackupFile(journal);
                WriteRestoredPair(pending);
                File.Delete(journal);
                Recovered = true;
            }
            catch (Exception e)
            {
                if (e is FileNotFoundException && !File.Exists(journal)) return;
                log.Write("restore-replay", e);
                recoveryBlocked = true;
            }
        }

        // SAVE: persist a full snapshot at session shutdown.
        public Task SaveAsync(BackupDocument snapshot, long revision)
        {
            return WriteAsync(() => SaveSnapshot(snapshot.notes, revision, () => SerializeSettings(snapshot.settings)));
        }

        // SAVE: persist notes independently of settings.
        internal Task SaveNotesAsync(NoteDocument snapshot, long revision)
        {
            return WriteAsync(() => SaveSnapshot(snapshot, revision, null));
        }

        // CFG: persist settings independently of notes.
        internal Task SaveSettingsAsync(Settings settings)
        {
            return WriteAsync(() =>
            {
                EnsureWritable();
                AtomicFile.Write(Path.Combine(Root, SettingsFile), SerializeSettings(settings));
            });
        }

        // IO: queue durable writes behind the same gate.
        private async Task WriteAsync(Action write)
        {
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                await Task.Run(write).ConfigureAwait(false);
            }
            finally
            {
                gate.Release();
            }
        }

        // SAVE: check revisions before validating or replacing files.
        private void SaveSnapshot(NoteDocument notes, long revision, Func<string> serializeSettings)
        {
            EnsureWritable();
            if (revision <= savedRevision) return;
            Validation.Notes(notes);
            var settingsJson = serializeSettings == null ? null : serializeSettings();
            AtomicFile.Write(Path.Combine(Root, NotesFile), Json.Write(notes));
            if (settingsJson != null) AtomicFile.Write(Path.Combine(Root, SettingsFile), settingsJson);
            savedRevision = revision;
        }

        // CFG: validate and serialize a detached settings object.
        private static string SerializeSettings(Settings settings)
        {
            Validation.Settings(settings);
            return Json.Write(settings);
        }

        // SAFE: block ordinary writes until protected data is restored.
        private void EnsureWritable()
        {
            if (RecoveryBlocked) throw new InvalidOperationException("Storage is protected pending recovery.");
        }

        // BAK: validate both documents.
        public static BackupDocument ReadBackup(string json)
        {
            return ValidateBackup(Json.Read<BackupDocument>(json));
        }

        // BAK: read a bounded backup from disk.
        internal static BackupDocument ReadBackupFile(string path)
        {
            return ValidateBackup(Json.ReadFile<BackupDocument>(path));
        }

        // BAK: check both payloads before accepting the backup.
        private static BackupDocument ValidateBackup(BackupDocument data)
        {
            if (data.schemaVersion != 1) throw new NotSupportedException("Unsupported backup version.");
            Validation.Notes(data.notes);
            Validation.Settings(data.settings);
            return data;
        }

        // REC: commit a validated restore under the storage gate.
        public Task RestoreAsync(BackupDocument incoming, BackupDocument current, long revision)
        {
            return WriteAsync(() => RestoreSnapshot(incoming, current, revision));
        }

        // REC: archive originals and journal both documents before replacing them.
        private void RestoreSnapshot(BackupDocument incoming, BackupDocument current, long revision)
        {
            if (revision <= savedRevision) throw new InvalidOperationException("Restore revision is out of date.");
            var journalText = Json.Write(ValidateBackup(incoming));
            new BackupService(this).AutomaticBackup(current);
            ArchiveOriginals();
            var journal = Path.Combine(Root, JournalFile);
            AtomicFile.Write(journal, journalText, ArchivePath(journal, ".replaced-"));
            recoveryBlocked = true;
            WriteRestoredPair(incoming);
            File.Delete(journal);
            savedRevision = revision;
            recoveryBlocked = false;
        }

        // REC: replay both documents independently and idempotently.
        private void WriteRestoredPair(BackupDocument data)
        {
            WriteRestored(NotesFile, data.notes, Validation.Notes);
            WriteRestored(SettingsFile, data.settings, Validation.Settings);
        }

        // REC: keep the previous good copy even if the primary is damaged.
        private void WriteRestored<T>(string name, T data, Action<T> validate)
        {
            var path = Path.Combine(Root, name);
            var replacement = Json.Write(data);
            var previous = ReadPrevious(path, validate);
            if (previous == replacement) return;
            var previousPath = previous == null && File.Exists(path) ? ArchivePath(path, ".corrupt-") : null;
            AtomicFile.Write(path, replacement, previousPath);
        }

        // IO: distinguish a usable previous document from damaged data.
        private string ReadPrevious<T>(string path, Action<T> validate)
        {
            try
            {
                var contents = Json.ReadText(path);
                validate(Json.Read<T>(contents));
                return contents;
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (Exception error)
            {
                log.Write("restore-previous", error);
                return null;
            }
        }

        // ARCH: retain the live files and any prior journal.
        private void ArchiveOriginals()
        {
            foreach (var name in new[] { NotesFile, SettingsFile, JournalFile })
            {
                ArchiveOriginal(name);
            }
        }

        // ARCH: copy the source bytes including any damaged data.
        private void ArchiveOriginal(string name)
        {
            var path = Path.Combine(Root, name);
            if (!File.Exists(path)) return;
            AtomicFile.Copy(path, ArchivePath(path, ".before-restore-"));
        }

        // ARCH: allocate a unique name beside the original.
        private static string ArchivePath(string path, string suffix)
        {
            return path + suffix + Guid.NewGuid().ToString("N");
        }

        // FREE: release owned resources.
        public void Dispose()
        {
            gate.Dispose();
        }
    }
}
