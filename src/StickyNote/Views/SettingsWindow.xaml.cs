using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using StickyNote.Models;
using StickyNote.Services;
using StickyNote.Utilities;

namespace StickyNote.Views
{
    public partial class SettingsWindow : Window
    {
        private readonly App app;
        private readonly NoteApplicationService session;
        private string backgroundColor, foregroundColor, fontFamily;
        private bool busy;

        // INIT: load staged defaults and the current recovery status.
        internal SettingsWindow(App app, NoteApplicationService session)
        {
            this.app = app;
            this.session = session;
            InitializeComponent();
            Height = Math.Max(MinHeight, Math.Min(Height, SystemParameters.WorkArea.Height - 24));
            Width = Math.Max(MinWidth, Math.Min(Width, SystemParameters.WorkArea.Width - 24));
            VersionValue.Text = UpdateService.Current.ToString(3);
            ModeChoice.ItemsSource = Validation.Modes.Select(mode => new KeyValuePair<string, string>(mode, Loc.Get(mode))).ToArray();
            LoadDefaults(session.Notes.Settings);
            RefreshRecovery();
            if (!session.RecoveryBlocked) RefreshStartupStatus();
        }

        // START: explain a saved preference that differs from Windows registration.
        private void RefreshStartupStatus()
        {
            string status = null;
            try
            {
                var registered = StartupService.IsRegistered();
                if (registered != session.Notes.Settings.startWithWindows)
                    status = Loc.Get(registered ? "StartupRegistered" : "StartupMissing");
            }
            catch (Exception error)
            {
                app.LogFailure("startup-status", error);
                status = Loc.Get("StartupRegistrationFailed");
            }
            StartupStatus.Text = status;
            StartupStatus.Visibility = status == null ? Visibility.Collapsed : Visibility.Visible;
        }

        // REC: reserve the settings window for recovery while writes are blocked.
        private void RefreshRecovery()
        {
            var blocked = session.RecoveryBlocked;
            RecoveryNotice.Visibility = blocked ? Visibility.Visible : Visibility.Collapsed;
            var editable = blocked ? Visibility.Collapsed : Visibility.Visible;
            EditableSettings.Visibility = editable;
            ExportButton.Visibility = editable;
            SaveButton.Visibility = editable;
            ResetButton.Visibility = editable;
            CancelButton.Content = Loc.Get(blocked ? "Close" : "Cancel");
        }

        // CFG: populate the controls without changing the saved defaults.
        private void LoadDefaults(Settings defaults)
        {
            Startup.IsChecked = defaults.startWithWindows;
            SetBackground(defaults.backgroundColor);
            SetForeground(defaults.foregroundColor);
            SetFont(defaults.fontFamily);
            FontInput.Value = defaults.fontSize;
            OpacityInput.Value = defaults.opacity;
            ModeChoice.SelectedValue = defaults.displayMode;
        }

        // VER: retrieve the latest version off the UI thread.
        private async void CheckUpdatesClick(object sender, RoutedEventArgs e)
        {
            UpdateButton.IsEnabled = false;
            DownloadsButton.Visibility = Visibility.Collapsed;
            UpdateStatus.Visibility = Visibility.Visible;
            UpdateStatus.Text = Loc.Get("CheckingUpdates");
            try
            {
                ShowUpdateResult(await UpdateService.CheckAsync());
            }
            catch (Exception error)
            {
                app.LogFailure("update-check", error);
                UpdateStatus.Text = Loc.Get("UpdateFailed");
            }
            finally
            {
                UpdateButton.IsEnabled = true;
            }
        }

        // VER: offer the downloads page when a newer version is available.
        private void ShowUpdateResult(Version latest)
        {
            if (latest <= UpdateService.Current)
            {
                UpdateStatus.Text = Loc.Get("LatestVersion");
                return;
            }
            UpdateStatus.Text = string.Format(Loc.Get("UpdateAvailable"), latest.ToString(3));
            DownloadsButton.Visibility = Visibility.Visible;
        }

        // WEB: open the fixed downloads page on request.
        private void DownloadsClick(object sender, RoutedEventArgs e)
        {
            try
            {
                System.Diagnostics.Process.Start(UpdateService.DownloadsUrl);
            }
            catch (Exception error)
            {
                Report("update-downloads", "DownloadsError", error);
            }
        }

        // RGB: stage the background color chosen in the picker.
        private void BackgroundClick(object sender, RoutedEventArgs e)
        {
            var color = ColorWindow.Ask(this, "Background", backgroundColor, Settings.DefaultBackground);
            if (color != null) SetBackground(color);
        }

        // RGB: show the staged background color beside its value.
        private void SetBackground(string color)
        {
            backgroundColor = color;
            BackgroundHex.Text = color;
            BackgroundSwatch.Background = new SolidColorBrush(ColorWindow.ParseColor(color));
        }

        // RGB: stage the text color chosen in the picker.
        private void ForegroundClick(object sender, RoutedEventArgs e)
        {
            var color = ColorWindow.Ask(this, "Foreground", foregroundColor, Settings.DefaultForeground);
            if (color != null) SetForeground(color);
        }

        // RGB: show the staged text color beside its value.
        private void SetForeground(string color)
        {
            foregroundColor = color;
            ForegroundHex.Text = color;
            ForegroundSwatch.Background = new SolidColorBrush(ColorWindow.ParseColor(color));
        }

        // FONT: stage the typeface selected in the font picker.
        private void FontFamilyClick(object sender, RoutedEventArgs e)
        {
            var selected = FontWindow.Ask(this, fontFamily);
            if (selected != null) SetFont(selected);
        }

        // FONT: update the staged font name.
        private void SetFont(string font)
        {
            fontFamily = font;
            FontFamilyValue.Text = font;
        }

        // CFG: stage the factory defaults for the next save.
        private void ResetClick(object sender, RoutedEventArgs e)
        {
            LoadDefaults(new Settings());
        }

        // UI: discard uncommitted preferences when the window closes.
        private void CancelClick(object sender, RoutedEventArgs e)
        {
            Close();
        }

        // UI: keep the settings window available until its operation finishes.
        protected override void OnClosing(CancelEventArgs e)
        {
            if (busy) e.Cancel = true;
            base.OnClosing(e);
        }

        // CFG: save staged preferences and report any registration failure.
        private async void SaveClick(object sender, RoutedEventArgs e)
        {
            SetBusy("SavingSettings");
            try
            {
                bool registered = await session.SaveSettingsAsync(CaptureSettings());
                SetBusy(null);
                if (!registered) ShowMessage("SettingsStartupWarning", MessageBoxImage.Warning);
                Close();
            }
            catch (Exception error)
            {
                SetBusy(null);
                RefreshRecovery();
                Report("settings-save", "SettingsSaveError", error);
            }
        }

        // CFG: preserve v1 fields that have no settings controls.
        internal Settings CaptureSettings()
        {
            var updated = session.Notes.Settings.Clone();
            updated.startWithWindows = Startup.IsChecked == true;
            updated.backgroundColor = backgroundColor;
            updated.foregroundColor = foregroundColor;
            updated.fontFamily = fontFamily;
            updated.fontSize = FontInput.Value;
            updated.opacity = OpacityInput.Value;
            updated.displayMode = ModeChoice.SelectedValue as string ?? updated.displayMode;
            return updated;
        }

        // BAK: save a snapshot to the destination selected by the user.
        private async void ExportClick(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog
            {
                Filter = Loc.Get("JsonFiles"),
                FileName = "sticky-note-backup.json",
                DefaultExt = ".json"
            };
            if (dialog.ShowDialog(this) != true) return;
            SetBusy("ExportingBackup");
            try
            {
                await session.ExportAsync(dialog.FileName);
                ShowMessage("BackupSaved", MessageBoxImage.Information);
            }
            catch (Exception error)
            {
                Report("backup-export", "BackupExportError", error);
            }
            finally
            {
                SetBusy(null);
            }
        }

        // REC: validate the selected file before asking to replace the current data.
        private async void RestoreClick(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Filter = Loc.Get("JsonFiles") };
            if (dialog.ShowDialog(this) != true) return;
            SetBusy("ReadingBackup");
            try
            {
                var data = await session.ReadBackupAsync(dialog.FileName);
                if (!ConfirmRestore()) return;
                SetBusy("RestoringBackup");
                bool registered = await app.RestoreAsync(data);
                SetBusy(null);
                ShowMessage(registered ? "RestoreSuccess" : "RestoreStartupWarning",
                    registered ? MessageBoxImage.Information : MessageBoxImage.Warning);
                Close();
            }
            catch (Exception error)
            {
                RefreshRecovery();
                Report("backup-restore", RestoreError(error), error);
            }
            finally
            {
                SetBusy(null);
            }
        }

        // REC: distinguish unsupported versions from unreadable or unwritable files.
        private static string RestoreError(Exception error)
        {
            if (error is NotSupportedException) return "UnsupportedBackup";
            if (error is InvalidDataException || error is ArgumentException)
                return "InvalidBackup";
            return "BackupRestoreError";
        }

        // REC: confirm replacement of the current notes and settings.
        private bool ConfirmRestore()
        {
            return MessageBox.Show(this, Loc.Get("RestoreConfirm"), Title,
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        }

        // UI: show progress and prevent overlapping file operations.
        private void SetBusy(string status)
        {
            busy = status != null;
            SettingsScroll.IsEnabled = !busy;
            Actions.IsEnabled = !busy;
            OperationStatus.Text = busy ? Loc.Get(status) : "";
            OperationStatus.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        }

        // ERR: record a failure and show the action-specific message.
        private void Report(string operation, string key, Exception error)
        {
            app.LogFailure(operation, error);
            ShowMessage(key, MessageBoxImage.Warning);
        }

        // UI: keep messages owned by the settings window.
        private void ShowMessage(string key, MessageBoxImage image)
        {
            MessageBox.Show(this, Loc.Get(key), Title, MessageBoxButton.OK, image);
        }
    }
}
