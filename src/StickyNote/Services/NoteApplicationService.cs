using System;
using System.Linq;
using System.Threading.Tasks;
using StickyNote.Data;
using StickyNote.Models;

namespace StickyNote.Services
{
    internal sealed class NoteApplicationService : IDisposable
    {
        private readonly StorageService storage;
        private readonly BackupService backups;
        private readonly AutosaveService autosave;
        private readonly LogService log;
        private Task<bool> startup = Task.FromResult(true);
        private Task<bool> settingsWrite = Task.FromResult(true);
        public NoteService Notes { get; private set; }
        public bool RecoveryBlocked { get { return storage.RecoveryBlocked; } }
        public bool Recovered { get { return storage.Recovered; } }
        public bool SavingSettings { get { return !startup.IsCompleted || !settingsWrite.IsCompleted; } }
        public bool IsWriting { get { return SavingSettings || autosave.IsWriting; } }

        // INIT: load and track notes before attaching any windows.
        internal NoteApplicationService(StorageService storage, LogService log, Action<Exception> saveFailed)
        {
            this.storage = storage;
            this.log = log;
            backups = new BackupService(storage);
            var loaded = storage.Load();
            Notes = new NoteService(loaded.settings, RequestSave);
            autosave = new AutosaveService(storage, Notes.SnapshotNotes, saveFailed);
            Notes.Load(loaded.notes.notes);
        }

        // UI: open existing notes or place the first note on a fresh launch.
        internal void OpenOnLaunch(bool login, Action<Note> position)
        {
            if (RecoveryBlocked) return;
            if (storage.IsFirstRun && Notes.Notes.Count == 0)
            {
                Notes.Create(position: position);
                return;
            }
            if (!login || Notes.Notes.Count > 0) OpenNotes();
        }

        // UI: open the collection or start a new note when it is empty.
        internal void OpenNotes()
        {
            if (Notes.Notes.Count == 0) NewNote();
            else Notes.ShowAll();
        }

        // NOTE: place a new note near the most recent visible note.
        internal void NewNote()
        {
            Notes.Create(anchor: Notes.Notes.LastOrDefault(note => note.isVisible));
        }

        // SAVE: debounce edits while the data directory is writable.
        private void RequestSave()
        {
            if (!RecoveryBlocked) autosave.Request();
        }

        // START: apply an installer preference once or refresh the saved login choice.
        internal Task<bool> InitializeStartupAsync()
        {
            startup = ApplyStartupPreferenceAsync();
            return startup;
        }

        // START: retain the installer marker until data and registration are durable.
        private async Task<bool> ApplyStartupPreferenceAsync()
        {
            if (RecoveryBlocked) return true;
            try
            {
                var choice = StartupService.InstallationChoice();
                var settings = Notes.Settings;
                if (choice.HasValue)
                {
                    settings = settings.Clone();
                    ApplyInstallationStartup(settings, choice);
                    await PersistSettingsAsync(settings);
                }
                StartupService.Apply(settings.startWithWindows);
                if (choice.HasValue) StartupService.ClearInstallationChoice();
                return true;
            }
            catch (Exception error)
            {
                log.Write("startup-refresh", error);
                return false;
            }
        }

        // START: apply an explicit choice and retain the saved preference otherwise.
        internal static void ApplyInstallationStartup(Settings settings, bool? choice)
        {
            if (choice.HasValue) settings.startWithWindows = choice.Value;
        }

        // CFG: persist settings before exposing them to newly created notes.
        internal Task<bool> SaveSettingsAsync(Settings updated)
        {
            settingsWrite = SavePreferencesAsync(updated.Clone());
            return settingsWrite;
        }

        // CFG: wait for setup before saving the user's preferences.
        private async Task<bool> SavePreferencesAsync(Settings settings)
        {
            await startup;
            await PersistSettingsAsync(settings);
            return RefreshStartup("startup-settings");
        }

        // CFG: publish settings only after the data layer commits them.
        private async Task PersistSettingsAsync(Settings settings)
        {
            await storage.SaveSettingsAsync(settings);
            Notes.Settings = settings;
        }

        // START: report registration separately from successful data writes.
        private bool RefreshStartup(string operation)
        {
            try
            {
                StartupService.Apply(Notes.Settings.startWithWindows);
                return true;
            }
            catch (Exception error)
            {
                log.Write(operation, error);
                return false;
            }
        }

        // BAK: export a dispatcher snapshot off the UI thread.
        internal Task ExportAsync(string path)
        {
            var snapshot = Notes.Snapshot();
            return Task.Run(() => backups.Export(path, snapshot));
        }

        // BAK: read and validate a backup off the UI thread.
        internal Task<BackupDocument> ReadBackupAsync(string path)
        {
            return Task.Run(() => backups.Import(path));
        }

        // REC: restore both documents and reload the tracked notes.
        internal async Task<bool> RestoreAsync(BackupDocument data)
        {
            await startup;
            await FlushBeforeRestoreAsync();
            await storage.RestoreAsync(data, Notes.Snapshot(), autosave.NextRevision());
            autosave.ResetAfterRestore();
            Notes.Settings = data.settings;
            Notes.Load(data.notes.notes);
            return RefreshStartup("startup-restore");
        }

        // REC: preserve the in-memory snapshot when ordinary saving has failed.
        private async Task FlushBeforeRestoreAsync()
        {
            try
            {
                await autosave.FlushAsync();
            }
            catch (Exception error)
            {
                log.Write("pre-restore-flush", error);
            }
        }

        // SAVE: finish any outstanding settings and note writes before exit.
        internal async Task FlushAsync()
        {
            await startup;
            try
            {
                if (!settingsWrite.IsCompleted) await settingsWrite;
            }
            catch (Exception error)
            {
                log.Write("shutdown-settings", error);
            }
            if (!RecoveryBlocked) await autosave.FlushAsync();
        }

        // EXIT: save synchronously without waiting on dispatcher continuations.
        internal void SaveForSessionEnd()
        {
            if (autosave.HasChanges && !RecoveryBlocked)
                storage.SaveAsync(Notes.Snapshot(), autosave.NextRevision()).GetAwaiter().GetResult();
        }

        // FREE: stop the timer and detach note listeners.
        public void Dispose()
        {
            autosave.Dispose();
            Notes.Dispose();
        }
    }
}
