using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using StickyNote.Data;
using StickyNote.Models;
using StickyNote.Services;
using StickyNote.Utilities;
using StickyNote.Views;

namespace StickyNote
{
    public partial class App : Application
    {
        private SingleInstanceService instance;
        private StorageService storage;
        private NoteApplicationService session;
        private LogService log;
        private TrayService tray;
        private SettingsWindow settings;
        private NoteWindows noteWindows;
        private bool exiting, restoring, cleanedUp;
        private int repositionQueued;
        private DateTime lastSaveNotice;

        // INIT: compose the desktop app after acquiring the instance mutex.
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            if (e.Args.Length == 1 && e.Args[0] == "--shutdown")
            {
                ShutdownForUninstall();
                return;
            }
            try
            {
                Start(e.Args);
            }
            catch (Exception error)
            {
                if (log != null) log.Write("startup", error);
                ShowMessage("StartupError", MessageBoxImage.Error);
                Cleanup();
                Shutdown(1);
            }
        }

        // INIT: connect the application layer to windows, tray and session events.
        private void Start(string[] args)
        {
            bool login = args.Contains("--startup");
            if (!AcquireInstance(login)) return;
            var root = DataDirectory(args);
            log = new LogService(root);
            storage = new StorageService(root, log);
            session = new NoteApplicationService(storage, log, SaveFailed);
            noteWindows = new NoteWindows(session.Notes, log, ShowSettings);
            InitializeTray();
            session.OpenOnLaunch(login, ScreenService.PlaceFirstNote);
            if (tray == null || session.RecoveryBlocked) ShowSettings();
            SubscribeEvents();
            if (session.Recovered && !session.RecoveryBlocked) Notify("Recovered", MessageBoxImage.Information);
            InitializeLoginStartup();
        }

        // SETUP: request a saved shutdown from the existing process.
        private void ShutdownForUninstall()
        {
            try
            {
                using (var running = new SingleInstanceService())
                {
                    Shutdown(running.RequestExit() ? 0 : 1);
                }
            }
            catch
            {
                Shutdown(1);
            }
        }

        // PATH: use an isolated data directory for Debug diagnostics when requested.
        private static string DataDirectory(string[] args)
        {
#if DEBUG
            if (args.Length == 2 && args[0] == "--diagnostic-data-directory") return Path.GetFullPath(args[1]);
#endif
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StickyNote");
        }

        // IPC: forward a second launch to the running instance.
        private bool AcquireInstance(bool login)
        {
            instance = new SingleInstanceService();
            if (instance.IsFirst) return true;
            if (!login && !instance.Signal()) ShowMessage("InstanceUnavailable", MessageBoxImage.Warning);
            Shutdown();
            return false;
        }

        // TRAY: expose the same commands used by the main app.
        private void InitializeTray()
        {
            try
            {
                tray = new TrayService(NewNote, OpenNotes, ShowSettings, ExitApplication);
            }
            catch (Exception error)
            {
                log.Write("tray-init", error);
            }
        }

        // START: surface Windows registration errors independently of saved settings.
        private async void InitializeLoginStartup()
        {
            if (!await session.InitializeStartupAsync() && !exiting)
                Notify("StartupRegistrationFailed", MessageBoxImage.Warning);
        }

        // EVT: route display, session and instance events to the UI dispatcher.
        private void SubscribeEvents()
        {
            SystemEvents.DisplaySettingsChanged += DisplayChanged;
            SystemEvents.PowerModeChanged += PowerChanged;
            SessionEnding += Ending;
            instance.Listen(() => Dispatcher.Invoke(new Action(OpenNotes)), log,
                () => Dispatcher.BeginInvoke(new Action(ExitApplication)));
        }

        // UI: show the saved notes or the data recovery controls.
        private void OpenNotes()
        {
            if (exiting || restoring) return;
            if (session.RecoveryBlocked) ShowSettings();
            else session.OpenNotes();
        }

        // UI: add a note using the saved defaults.
        private void NewNote()
        {
            if (exiting || restoring) return;
            if (session.RecoveryBlocked) ShowSettings();
            else session.NewNote();
        }

        // UI: activate the existing settings window or open it on demand.
        private void ShowSettings()
        {
            if (exiting || restoring) return;
            if (settings == null)
            {
                settings = new SettingsWindow(this, session);
                settings.Closed += (sender, args) => settings = null;
                settings.Closing += SettingsClosing;
            }
            if (settings.WindowState == WindowState.Minimized) settings.WindowState = WindowState.Normal;
            settings.Show();
            settings.Activate();
        }

        // EXIT: keep an exit path when the notification area is unavailable.
        private void SettingsClosing(object sender, CancelEventArgs e)
        {
            if (e.Cancel || exiting || tray != null) return;
            e.Cancel = true;
            Dispatcher.BeginInvoke(new Action(ExitApplication));
        }

        // REC: freeze open editors while the application layer installs the backup.
        internal async Task<bool> RestoreAsync(BackupDocument data)
        {
            if (restoring || exiting) throw new InvalidOperationException("The app is busy.");
            restoring = true;
            var enabledWindows = FreezeWindows();
            try
            {
                return await session.RestoreAsync(data);
            }
            finally
            {
                restoring = false;
                ResumeWindows(enabledWindows);
            }
        }

        // UI: remember which windows can be enabled after the operation.
        private Window[] FreezeWindows()
        {
            var enabled = Windows.Cast<Window>().Where(window => window.IsEnabled).ToArray();
            foreach (var window in enabled)
            {
                window.IsEnabled = false;
            }
            return enabled;
        }

        // UI: restore interaction for windows that survived the operation.
        private void ResumeWindows(Window[] windows)
        {
            foreach (var window in windows)
            {
                if (window.IsLoaded) window.IsEnabled = !(window is NoteWindow) || !session.RecoveryBlocked;
            }
        }

        // ERR: rate-limit save notices while preserving diagnostics.
        private void SaveFailed(Exception error)
        {
            log.Write("autosave", error);
            if (DateTime.UtcNow - lastSaveNotice < TimeSpan.FromSeconds(30)) return;
            lastSaveNotice = DateTime.UtcNow;
            Notify("SaveError", MessageBoxImage.Warning);
        }

        // ERR: record metadata for an operation that failed.
        internal void LogFailure(string operation, Exception error)
        {
            if (log != null) log.Write(operation, error);
        }

        // UI: surface a status through the tray or a dialog.
        private void Notify(string key, MessageBoxImage image)
        {
            if (tray != null) tray.Notify(key, image == MessageBoxImage.Information);
            else ShowMessage(key, image);
        }

        // UI: show a localized app message.
        private static void ShowMessage(string key, MessageBoxImage image)
        {
            MessageBox.Show(Loc.Get(key), Loc.Get("AppTitle"), MessageBoxButton.OK, image);
        }

        // DPI: coalesce display changes before recalculating note placement.
        private void DisplayChanged(object sender, EventArgs e)
        {
            if (Interlocked.Exchange(ref repositionQueued, 1) != 0) return;
            Dispatcher.BeginInvoke(new Action(RepositionNotes));
        }

        // DPI: update live notes on the dispatcher.
        private void RepositionNotes()
        {
            Interlocked.Exchange(ref repositionQueued, 0);
            if (!exiting && !restoring) noteWindows.RepositionAll();
        }

        // DPI: refresh monitor bounds after resume.
        private void PowerChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume) DisplayChanged(sender, e);
        }

        // EXIT: finish pending writes before destroying editors.
        private async void ExitApplication()
        {
            if (exiting || restoring) return;
            exiting = true;
            var enabledWindows = FreezeWindows();
            if (await CanCloseAsync())
            {
                Cleanup();
                Shutdown();
            }
            else
            {
                exiting = false;
                ResumeWindows(enabledWindows);
            }
        }

        // EXIT: ask before leaving unsaved notes behind.
        private async Task<bool> CanCloseAsync()
        {
            try
            {
                await session.FlushAsync();
                return true;
            }
            catch (Exception error)
            {
                log.Write("shutdown-save", error);
                return MessageBox.Show(Loc.Get("ExitSaveError"), Loc.Get("AppTitle"),
                    MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
            }
        }

        // EXIT: keep the session open if a safe shutdown cannot finish.
        private void Ending(object sender, SessionEndingCancelEventArgs e)
        {
            if (restoring || session.SavingSettings)
            {
                e.Cancel = true;
                return;
            }
            try
            {
                session.SaveForSessionEnd();
                exiting = true;
                Cleanup();
            }
            catch (Exception error)
            {
                log.Write("session-save", error);
                e.Cancel = true;
            }
        }

        // FREE: release active desktop resources on every shutdown path.
        protected override void OnExit(ExitEventArgs e)
        {
            Cleanup();
            base.OnExit(e);
        }

        // FREE: detach callbacks before releasing windows and the instance lock.
        private void Cleanup()
        {
            if (cleanedUp) return;
            cleanedUp = true;
            SystemEvents.DisplaySettingsChanged -= DisplayChanged;
            SystemEvents.PowerModeChanged -= PowerChanged;
            SessionEnding -= Ending;
            foreach (var resource in new IDisposable[] { session, noteWindows, tray, instance, StorageToRelease() })
            {
                if (resource != null) resource.Dispose();
            }
        }

        // FREE: keep the gate valid for workers that may finish during shutdown.
        private StorageService StorageToRelease()
        {
            return session == null || !session.IsWriting ? storage : null;
        }
    }
}
