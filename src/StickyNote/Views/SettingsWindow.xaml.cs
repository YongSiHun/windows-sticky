using System;
using System.Windows;
using System.Windows.Controls;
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
        private string backgroundColor, foregroundColor, fontFamily;
        // Load editable defaults and registration status without changing saved data.
        public SettingsWindow(App app)
        {
            this.app = app;
            InitializeComponent();
            InitializeLabels();
            LoadDefaults(app.Notes.Settings);
            RefreshStartupStatus();
        }

        // Localize controls once; staged values are populated separately.
        private void InitializeLabels()
        {
            Title = Loc.Get("Settings");
            Startup.Content = Loc.Get("Startup");
            ResetButton.Content = Loc.Get("ResetDefaults");
            BackgroundLabel.Text = Loc.Get("Background");
            ForegroundLabel.Text = Loc.Get("Foreground");
            FontLabel.Text = Loc.Get("FontSize");
            OpacityLabel.Text = Loc.Get("Opacity");
            ModeLabel.Text = Loc.Get("Mode");
            DefaultsHeading.Text = Loc.Get("NoteDefaults");
            BackupHeading.Text = Loc.Get("Backup");
            CancelButton.Content = Loc.Get("Cancel");
            ExportButton.Content = Loc.Get("Export");
            RestoreButton.Content = Loc.Get("Restore");
            SaveButton.Content = Loc.Get("Save");
            FontFamilyLabel.Text = Loc.Get("FontFamily");
            VersionLabel.Text = Loc.Get("Version");
            VersionValue.Text = typeof(App).Assembly.GetName().Version.ToString(3);
            UpdateButton.Content = Loc.Get("CheckUpdates");
            DownloadsButton.Content = Loc.Get("OpenDownloads");
            foreach (var mode in new[] { "desktop", "normal", "topmost" })
            {
                ModeChoice.Items.Add(new ComboBoxItem
                {
                    Content = Loc.Get(mode),
                    Tag = mode
                });
            }
        }

        // Registration can fail independently of loading the editable settings.
        private void RefreshStartupStatus()
        {
            try
            {
                bool registered = StartupService.IsRegistered();
                StartupStatus.Visibility = registered == app.Notes.Settings.startWithWindows ? Visibility.Collapsed : Visibility.Visible;
                StartupStatus.Text = Loc.Get(registered ? "StartupRegistered" : "StartupMissing");
            }
            catch
            {
                StartupStatus.Text = Loc.Get("StartupRegistrationFailed");
            }
        }

        // Stage defaults without changing saved settings or existing notes.
        private void LoadDefaults(Settings defaults)
        {
            Startup.IsChecked = defaults.startWithWindows;
            backgroundColor = defaults.backgroundColor;
            foregroundColor = defaults.foregroundColor;
            fontFamily = defaults.fontFamily;
            FontFamilyButton.Content = fontFamily;
            FontInput.Value = defaults.fontSize;
            OpacityInput.Value = defaults.opacity;
            ModeChoice.SelectedIndex = Array.IndexOf(new[] { "desktop", "normal", "topmost" }, defaults.displayMode);
            RefreshColors();
        }

        // VER: check on demand; never block editing with network I/O.
        private async void CheckUpdatesClick(object sender, RoutedEventArgs e)
        {
            UpdateButton.IsEnabled = false;
            DownloadsButton.Visibility = Visibility.Collapsed;
            UpdateStatus.Text = Loc.Get("CheckingUpdates");
            try
            {
                var latest = await UpdateService.CheckAsync();
                ShowUpdateResult(latest);
            }
            catch (Exception error)
            {
                app.LogUpdateFailure(error);
                UpdateStatus.Text = Loc.Get("UpdateFailed");
            }
            finally
            {
                UpdateButton.IsEnabled = true;
            }
        }

        // VER: separate result presentation from transport.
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

        // WEB: fixed project downloads page, opened only by user click.
        private void DownloadsClick(object sender, RoutedEventArgs e)
        {
            try
            {
                System.Diagnostics.Process.Start(UpdateService.DownloadsUrl);
            }
            catch (Exception error)
            {
                app.Report("update-downloads", error);
            }
        }

        // BG: mouse picker edits the new-note default.
        private void BackgroundClick(object sender, RoutedEventArgs e)
        {
            var color = ColorWindow.Ask(this, backgroundColor, new Settings().backgroundColor);
            if (color == null) return;
            backgroundColor = color;
            RefreshColors();
        }

        // FG: mouse picker edits the new-note default.
        private void ForegroundClick(object sender, RoutedEventArgs e)
        {
            var color = ColorWindow.Ask(this, foregroundColor, new Settings().foregroundColor);
            if (color == null) return;
            foregroundColor = color;
            RefreshColors();
        }

        // Stage a typeface only when the picker is accepted.
        private void FontFamilyClick(object sender, RoutedEventArgs e)
        {
            var selected = FontWindow.Ask(this, fontFamily);
            if (selected == null) return;
            fontFamily = selected;
            FontFamilyButton.Content = selected;
        }

        // CFG: stage factory defaults; Save commits, closing discards the edits.
        private void ResetClick(object sender, RoutedEventArgs e)
        {
            LoadDefaults(new Settings());
        }

        // RGB: selected swatches replace code input fields.
        private void RefreshColors()
        {
            SetSwatch(BackgroundButton, backgroundColor);
            SetSwatch(ForegroundButton, foregroundColor);
        }

        // UI: keep picker text readable on every selected color.
        private static void SetSwatch(Button button, string hex)
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            button.Content = hex;
            button.Background = new SolidColorBrush(color);
            button.Foreground = color.R * 299 + color.G * 587 + color.B * 114 > 150000 ? Brushes.Black : Brushes.White;
        }

        private void CancelClick(object sender, RoutedEventArgs e)
        {
            Close();
        }

        // Freeze the staged inputs until the save completes.
        private async void SaveClick(object sender, RoutedEventArgs e)
        {
            IsEnabled = false;
            var settings = CaptureSettings();
            try
            {
                await app.SaveSettingsAsync(settings);
                Close();
            }
            catch (Exception error)
            {
                IsEnabled = true;
                app.Report("settings-save", error);
            }
        }

        // CFG: preserve upgrade state when replacing the settings object.
        internal Settings CaptureSettings()
        {
            return new Settings
            {
                startWithWindows = Startup.IsChecked == true,
                backgroundColor = backgroundColor,
                foregroundColor = foregroundColor,
                fontSize = FontInput.Value,
                fontFamily = fontFamily,
                opacity = OpacityInput.Value,
                displayMode = (string)((ComboBoxItem)ModeChoice.SelectedItem).Tag,
                language = app.Notes.Settings.language,
                normalModeDefaultApplied = app.Notes.Settings.normalModeDefaultApplied
            };
        }

        // BAK: capture on dispatcher, export off thread.
        private async void ExportClick(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog
            {
                Filter = "JSON (*.json)|*.json",
                FileName = "sticky-note-backup.json",
                AddExtension = true
            };
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                await app.ExportBackupAsync(dialog.FileName);
                MessageBox.Show(this, Loc.Get("Success"));
            }
            catch (Exception error)
            {
                app.Report("backup-export", error);
            }
        }

        // REC: validate backup and confirm restore.
        private async void RestoreClick(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Filter = "JSON (*.json)|*.json"
            };
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                var data = await app.ReadBackupAsync(dialog.FileName);
                if (MessageBox.Show(this, Loc.Get("RestoreConfirm"), Loc.Get("AppTitle"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                IsEnabled = false;
                await app.RestoreAsync(data);
                Close();
            }
            catch (Exception error)
            {
                IsEnabled = true;
                app.Report("backup-restore", error);
            }
        }
    }
}
