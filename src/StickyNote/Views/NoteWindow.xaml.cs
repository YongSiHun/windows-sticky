using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using StickyNote.Models;
using StickyNote.Services;
using StickyNote.Utilities;
using Validation = StickyNote.Utilities.Validation;

namespace StickyNote.Views
{
    public partial class NoteWindow : Window
    {
        private readonly Note note;
        private readonly NoteService service;
        private readonly LogService log;
        private readonly Action showSettings;
        private DesktopWidgetService desktop;
        private ContextMenu options;
        private MenuItem restoreOption;
        private Point? dragStart;
        private bool destroying, ready, editingTitle, confirmingDelete;

        // INIT: bind the note before arranging the editor window.
        public NoteWindow(Note note, NoteService service, LogService log, Action showSettings = null)
        {
            this.note = note;
            this.service = service;
            this.log = log;
            this.showSettings = showSettings;
            InitializeComponent();
            DataContext = note;
            UpdateTitle();
            Editor.FontFamily = InstalledFonts.Resolve(note.fontFamily);
            TitleBox.LostKeyboardFocus += (sender, args) => FinishTitleEdit(true);
            TitleBox.KeyDown += FinishTitleKeyDown;
            ApplyBounds(new Rect(note.x, note.y, note.width, note.height));
            SourceInitialized += InitializedSource;
            LocationChanged += GeometryChanged;
            SizeChanged += GeometryChanged;
            StateChanged += WindowStateChanged;
            Closing += OnClosing;
            note.PropertyChanged += NoteChanged;
        }

        // UI: bring the note into view and focus its body.
        public void ActivateEditor()
        {
            Activate();
            Editor.Focus();
        }

        // HWND: fit the saved bounds and apply the requested mode.
        private void InitializedSource(object sender, EventArgs e)
        {
            Reposition(ScreenService.WorkAreas(this));
            ready = true;
            CaptureGeometry();
            try
            {
                desktop = new DesktopWidgetService(this, log);
                desktop.Apply(note.displayMode);
            }
            catch (Exception error)
            {
                log.Write("desktop-initialize", error);
                Topmost = note.displayMode == "topmost";
            }
        }

        // DPI: fit normal bounds within the current work areas.
        internal void Reposition(Rect[] areas)
        {
            if (WindowState != WindowState.Normal) return;
            ApplyBounds(ScreenService.Clamp(new Rect(note.x, note.y, note.width, note.height), areas));
        }

        // EVT: apply editor changes that require more than data binding.
        private void NoteChanged(object sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case "title":
                    UpdateTitle();
                    break;
                case "fontFamily":
                    Editor.FontFamily = InstalledFonts.Resolve(note.fontFamily);
                    break;
                case "displayMode":
                    if (desktop != null) desktop.Apply(note.displayMode);
                    break;
            }
        }

        // UI: show an editable label for a note whose title is empty.
        private void UpdateTitle()
        {
            Title = string.IsNullOrWhiteSpace(note.title) ? Loc.Get("UntitledNote") : note.title;
            TitleDisplay.Text = Title;
        }

        // RECT: ignore transient geometry during initialization and layout changes.
        private void GeometryChanged(object sender, EventArgs e)
        {
            if (ready) CaptureGeometry();
        }

        // RECT: retain the normal bounds while the window is maximized.
        private void CaptureGeometry()
        {
            if (WindowState != WindowState.Normal) return;
            note.SetBounds(Left, Top, Width, Height, ScreenService.MonitorName(this));
        }

        // RECT: apply a move or resize as one change.
        private void ApplyBounds(Rect bounds)
        {
            var isReady = ready;
            ready = false;
            Left = bounds.Left;
            Top = bounds.Top;
            Width = Math.Max(MinWidth, bounds.Width);
            Height = Math.Max(MinHeight, bounds.Height);
            ready = isReady;
            if (ready) CaptureGeometry();
        }

        // UI: reserve a click for focus or double-click editing.
        private void TitlePressed(object sender, MouseButtonEventArgs e)
        {
            if (editingTitle) return;
            if (e.ClickCount == 2)
            {
                EndDrag();
                BeginTitleEdit();
            }
            else
            {
                dragStart = e.GetPosition(TitleDragArea);
                TitleDisplay.Focus();
                TitleDragArea.CaptureMouse();
            }
            e.Handled = true;
        }

        // UI: drag only after crossing the Windows movement threshold.
        private void MoveTitle(object sender, MouseEventArgs e)
        {
            if (!dragStart.HasValue || e.LeftButton != MouseButtonState.Pressed) return;
            Vector delta = e.GetPosition(TitleDragArea) - dragStart.Value;
            if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            EndDrag();
            RestoreNoteSize();
            Editor.Focus();
            if (Mouse.LeftButton == MouseButtonState.Pressed) DragMove();
            CaptureGeometry();
        }

        // UI: release the title after a click or drag.
        private void TitleReleased(object sender, MouseButtonEventArgs e)
        {
            EndDrag();
        }

        // UI: clear the drag origin when WPF releases capture.
        private void TitleCaptureLost(object sender, MouseEventArgs e)
        {
            dragStart = null;
        }

        // UI: release the title capture before moving the window.
        private void EndDrag()
        {
            dragStart = null;
            if (TitleDragArea.IsMouseCaptured) TitleDragArea.ReleaseMouseCapture();
        }

        // UI: restore from the title bar.
        private void RestoreSize(object sender, RoutedEventArgs e)
        {
            RestoreNoteSize();
        }

        // RECT: restore the maximized note under the pointer.
        private void RestoreNoteSize()
        {
            if (WindowState != WindowState.Maximized) return;
            var isReady = ready;
            ready = false;
            var bounds = ScreenService.RestoreAtPointer(this, TitleBar.ActualHeight);
            ready = isReady;
            ApplyBounds(bounds);
        }

        // UI: expose the restore command only while maximized.
        private void WindowStateChanged(object sender, EventArgs e)
        {
            if (restoreOption != null) restoreOption.Visibility = RestoreOptionVisibility;
        }

        private Visibility RestoreOptionVisibility
        {
            get { return WindowState == WindowState.Maximized ? Visibility.Visible : Visibility.Collapsed; }
        }

        // KEY: edit the title with F2 and restore the window with Escape.
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled) return;
            if (e.Key == Key.F2)
            {
                BeginTitleEdit();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && WindowState == WindowState.Maximized)
            {
                RestoreNoteSize();
                e.Handled = true;
            }
        }

        // EDIT: stage title text until the user commits the edit.
        internal void BeginTitleEdit()
        {
            if (editingTitle) return;
            editingTitle = true;
            TitleBox.Text = note.title;
            TitleDisplay.Visibility = Visibility.Collapsed;
            TitleBox.Visibility = Visibility.Visible;
            TitleBox.Focus();
            TitleBox.SelectAll();
        }

        // KEY: allow Enter when the title itself has focus.
        private void EditTitleKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            BeginTitleEdit();
            e.Handled = true;
        }

        // EDIT: commit on focus loss or discard the staged text on Escape.
        private void FinishTitleEdit(bool commit)
        {
            if (!editingTitle) return;
            editingTitle = false;
            if (commit) note.title = TitleBox.Text;
            TitleBox.Visibility = Visibility.Collapsed;
            TitleDisplay.Visibility = Visibility.Visible;
        }

        // KEY: return focus to the note body after editing the title.
        private void FinishTitleKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter && e.Key != Key.Escape) return;
            FinishTitleEdit(e.Key == Key.Enter);
            Editor.Focus();
            e.Handled = true;
        }

        // NOTE: open a new note near the current one.
        private void Add(object sender, RoutedEventArgs e)
        {
            service.Create(anchor: note);
        }

        // DEL: request confirmation from the title bar.
        private void DeleteNote(object sender, RoutedEventArgs e)
        {
            ConfirmDelete();
        }

        // MENU: anchor note commands to the options button.
        private void OpenMenu(object sender, RoutedEventArgs e)
        {
            OpenOptions(MenuButton, PlacementMode.Bottom);
        }

        // MENU: open note commands from the title area and leave text editing shortcuts available.
        private void OpenTitleContext(object sender, ContextMenuEventArgs e)
        {
            if (editingTitle) return;
            e.Handled = true;
            OpenOptions(TitleBar, e.CursorLeft < 0 ? PlacementMode.Bottom : PlacementMode.MousePoint);
        }

        // MENU: show the shared note menu at the requested anchor.
        private void OpenOptions(UIElement anchor, PlacementMode placement)
        {
            var menu = GetOptionsMenu();
            menu.PlacementTarget = anchor;
            menu.Placement = placement;
            menu.IsOpen = true;
        }

        // MENU: create controls when the user opens the note options.
        internal ContextMenu GetOptionsMenu()
        {
            if (options != null) return options;
            options = new ContextMenu();
            options.Items.Add(Item("Duplicate", () => service.Create(note)));
            restoreOption = Item("RestoreSize", RestoreNoteSize);
            restoreOption.Visibility = RestoreOptionVisibility;
            options.Items.Add(restoreOption);
            options.Items.Add(new Separator());
            options.Items.Add(Item("Background", EditBackground));
            options.Items.Add(Item("Foreground", EditForeground));
            options.Items.Add(Item("FontFamily", ChangeFont));
            options.Items.Add(ModeMenu());
            options.Items.Add(new Separator());
            var preferences = Item("Settings", showSettings ?? (() => { }));
            preferences.IsEnabled = showSettings != null;
            options.Items.Add(preferences);
            return options;
        }

        // MENU: bind a localized command.
        private static MenuItem Item(string key, Action action)
        {
            var item = new MenuItem { Header = Loc.Get(key) };
            item.Click += (sender, args) => action();
            return item;
        }

        // FONT: preview a local typeface before applying it to the note.
        private void ChangeFont()
        {
            var selected = FontWindow.Ask(this, note.fontFamily);
            if (selected != null) note.fontFamily = selected;
        }

        // RGB: change the note's background color.
        private void EditBackground()
        {
            var value = ColorWindow.Ask(this, "Background", note.backgroundColor, Settings.DefaultBackground);
            if (value != null) note.backgroundColor = value;
        }

        // RGB: change the note's text color.
        private void EditForeground()
        {
            var value = ColorWindow.Ask(this, "Foreground", note.foregroundColor, Settings.DefaultForeground);
            if (value != null) note.foregroundColor = value;
        }

        // MODE: show the requested mode and any active Desktop fallback.
        private MenuItem ModeMenu()
        {
            var menu = new MenuItem { Header = Loc.Get("Mode") };
            foreach (var mode in Validation.Modes)
            {
                var item = Item(mode, () => ChangeMode(mode));
                item.IsCheckable = true;
                item.IsChecked = note.displayMode == mode;
                menu.SubmenuOpened += (sender, args) => item.IsChecked = note.displayMode == mode;
                menu.Items.Add(item);
            }
            var fallback = new MenuItem { Header = Loc.Get("DesktopFallback"), IsEnabled = false };
            menu.SubmenuOpened += (sender, args) => fallback.Visibility = DesktopFallbackVisibility();
            menu.Items.Add(fallback);
            return menu;
        }

        // MODE: surface fallback while keeping the selected mode checked.
        private Visibility DesktopFallbackVisibility()
        {
            bool fallback = note.displayMode == "desktop" && (desktop == null || desktop.ActualMode != "desktop");
            return fallback ? Visibility.Visible : Visibility.Collapsed;
        }

        // MODE: retry Desktop when the user reselects it after a fallback.
        private void ChangeMode(string mode)
        {
            if (note.displayMode != mode) note.displayMode = mode;
            else if (mode == "desktop" && desktop != null && desktop.ActualMode != mode) desktop.Apply(mode);
        }

        // DEL: confirm once before removing the note.
        private void ConfirmDelete()
        {
            if (destroying || confirmingDelete || !IsEnabled) return;
            confirmingDelete = true;
            try
            {
                if (MessageBox.Show(this, Loc.Get("DeleteConfirm"), Loc.Get("Delete"),
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                    service.Delete(note);
            }
            finally
            {
                confirmingDelete = false;
            }
        }

        // DEL: confirm a close request through the same deletion prompt.
        private void OnClosing(object sender, CancelEventArgs e)
        {
            if (destroying) return;
            e.Cancel = true;
            if (IsEnabled) Dispatcher.BeginInvoke(new Action(ConfirmDelete));
        }

        // FREE: detach editor events and destroy the native window.
        public void Destroy()
        {
            if (destroying) return;
            destroying = true;
            ready = false;
            if (options != null) options.IsOpen = false;
            note.PropertyChanged -= NoteChanged;
            if (desktop != null) desktop.Dispose();
            SourceInitialized -= InitializedSource;
            LocationChanged -= GeometryChanged;
            SizeChanged -= GeometryChanged;
            StateChanged -= WindowStateChanged;
            Closing -= OnClosing;
            Close();
        }
    }
}
