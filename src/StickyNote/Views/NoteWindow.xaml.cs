using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using StickyNote.Models;
using StickyNote.Services;
using StickyNote.Utilities;

namespace StickyNote.Views
{
    public partial class NoteWindow : Window
    {
        private readonly Note note;
        private readonly NoteService service;
        private readonly LogService log;
        private DesktopWidgetService desktop;
        private bool destroying, ready;
        private string originalTitle;
        // Bind the note and connect editor events before creating the native window.
        public NoteWindow(Note note, NoteService service, LogService log)
        {
            this.note = note;
            this.service = service;
            this.log = log;
            InitializeComponent();
            DataContext = note;
            TitleBox.LostKeyboardFocus += (s, e) => FinishTitleEdit(true);
            TitleBox.KeyDown += FinishTitleKeyDown;
            InitializeLabels();
            Left = note.x;
            Top = note.y;
            Width = note.width;
            Height = note.height;
            SourceInitialized += InitializedSource;
            LocationChanged += GeometryChanged;
            SizeChanged += GeometryChanged;
            Closing += OnClosing;
            note.PropertyChanged += NoteChanged;
            ContextMenu = BuildMenu();
        }

        // Keep localized captions and accessibility names together.
        private void InitializeLabels()
        {
            TitleBox.ToolTip = Loc.Get("EditTitleHint");
            TitleDisplay.ToolTip = Loc.Get("EditTitleHint");
            AddButton.ToolTip = Loc.Get("NewNote");
            DeleteButton.ToolTip = Loc.Get("Delete");
            MenuButton.ToolTip = Loc.Get("Options");
            System.Windows.Automation.AutomationProperties.SetName(MenuButton, Loc.Get("Options"));
            RestoreButton.ToolTip = Loc.Get("RestoreSize");
            System.Windows.Automation.AutomationProperties.SetName(RestoreButton, Loc.Get("RestoreSize"));
            OpacityLabel.Text = Loc.Get("Opacity");
            FontLabel.Text = Loc.Get("FontSize");
            System.Windows.Automation.AutomationProperties.SetName(AddButton, Loc.Get("NewNote"));
            System.Windows.Automation.AutomationProperties.SetName(DeleteButton, Loc.Get("Delete"));
            System.Windows.Automation.AutomationProperties.SetName(TitleBox, Loc.Get("Title"));
            System.Windows.Automation.AutomationProperties.SetName(Editor, Loc.Get("Content"));
            System.Windows.Automation.AutomationProperties.SetName(OpacityGauge, Loc.Get("Opacity"));
            System.Windows.Automation.AutomationProperties.SetName(FontGauge, Loc.Get("FontSize"));
        }

        // UI: raise a normal note and focus its editor without making it always-on-top.
        public void ActivateEditor()
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            Editor.Focus();
        }

        // HWND: initialize display mode after handle creation.
        private void InitializedSource(object sender, EventArgs e)
        {
            Reposition();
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

        // DPI: clamp to current work area.
        public void Reposition()
        {
            ScreenService.Reposition(this, note);
            if (ready) CaptureGeometry();
        }

        // MODE: apply changed request.
        private void NoteChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != "displayMode" || desktop == null) return;
            desktop.Apply(note.displayMode);
        }

        // RECT: capture normal window bounds.
        private void GeometryChanged(object sender, EventArgs e)
        {
            if (ready && WindowState == WindowState.Normal) CaptureGeometry();
        }

        // RECT: persist DIP bounds and monitor.
        private void CaptureGeometry()
        {
            if (WindowState != WindowState.Normal) return;
            note.x = Left;
            note.y = Top;
            note.width = Width;
            note.height = Height;
            ScreenService.UpdateMonitor(this, note);
        }

        // UI: drag title area.
        private void DragTitle(object sender, MouseButtonEventArgs e)
        {
            if (!CanDragTitle()) return;
            if (e.ClickCount == 2)
            {
                BeginTitleEdit();
                e.Handled = true;
                return;
            }
            if (e.ClickCount != 1 || e.LeftButton != MouseButtonState.Pressed) return;
            RestoreNoteSize();
            Editor.Focus();
            DragMove();
            CaptureGeometry();
            e.Handled = true;
        }

        // UI: borderless maximized notes need an explicit route back to resizing.
        private void RestoreSize(object sender, RoutedEventArgs e)
        {
            RestoreNoteSize();
        }

        // Restore normal sizing before dragging or resizing a maximized note.
        private void RestoreNoteSize()
        {
            if (WindowState == WindowState.Normal) return;
            var cursor = System.Windows.Forms.Cursor.Position;
            var screenPoint = new Point(cursor.X, cursor.Y);
            var localPoint = PointFromScreen(screenPoint);
            var horizontalAnchor = Math.Max(0, Math.Min(1, localPoint.X / ActualWidth));
            var verticalAnchor = Math.Max(0, Math.Min(TitleBar.ActualHeight, localPoint.Y));
            var source = PresentationSource.FromVisual(this);
            var matrix = source.CompositionTarget.TransformFromDevice;
            var position = matrix.Transform(screenPoint);
            var area = System.Windows.Forms.Screen.FromPoint(cursor).WorkingArea;
            var workArea = new Rect(matrix.Transform(new Point(area.Left, area.Top)),
                matrix.Transform(new Point(area.Right, area.Bottom)));
            WindowState = WindowState.Normal;
            // Keep the grabbed title position under the cursor instead of jumping to old bounds.
            var bounds = ScreenService.Clamp(new Rect(position.X - Width * horizontalAnchor,
                position.Y - verticalAnchor, Width, Height), new[] { workArea });
            Left = bounds.Left;
            Top = bounds.Top;
            Width = bounds.Width;
            Height = bounds.Height;
            CaptureGeometry();
        }

        // Allow Escape to restore a maximized note after child controls handle input.
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled || e.Key != Key.Escape || WindowState != WindowState.Maximized) return;
            RestoreNoteSize();
            e.Handled = true;
        }

        // Interactive title controls must keep their own mouse gestures.
        private bool CanDragTitle()
        {
            return !(TitleBox.IsMouseOver || AddButton.IsMouseOver || MenuButton.IsMouseOver || RestoreButton.IsMouseOver || DeleteButton.IsMouseOver);
        }

        // Select the title so keyboard and mouse entry share the same edit state.
        internal void BeginTitleEdit()
        {
            originalTitle = note.title;
            TitleDisplay.Visibility = Visibility.Collapsed;
            TitleBox.Visibility = Visibility.Visible;
            TitleBox.Focus();
            TitleBox.SelectAll();
        }

        // Start title editing from the title display's keyboard shortcuts.
        private void EditTitleKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter && e.Key != Key.F2) return;
            BeginTitleEdit();
            e.Handled = true;
        }

        // Keep live edits available to autosave and let Escape restore the starting title.
        private void FinishTitleEdit(bool commit)
        {
            if (TitleBox.Visibility != Visibility.Visible) return;
            if (!commit) note.title = originalTitle;
            TitleBox.Visibility = Visibility.Collapsed;
            TitleDisplay.Visibility = Visibility.Visible;
        }

        // Return focus to the body when either title-edit completion key is pressed.
        private void FinishTitleKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter && e.Key != Key.Escape) return;
            FinishTitleEdit(e.Key == Key.Enter);
            Editor.Focus();
            e.Handled = true;
        }

        // UI: add localized action.
        private void Add(object sender, RoutedEventArgs e)
        {
            service.Create();
        }

        // Confirm deletion from the title bar.
        private void DeleteNote(object sender, RoutedEventArgs e)
        {
            Delete();
        }

        // Anchor the existing menu to its button when opened from the title bar.
        private void OpenMenu(object sender, RoutedEventArgs e)
        {
            ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            ContextMenu.PlacementTarget = MenuButton;
            ContextMenu.IsOpen = true;
        }

        // UI: bind localized menu action.
        private MenuItem Item(string key, Action action)
        {
            var item = new MenuItem
            {
                Header = Loc.Get(key)
            };
            item.Click += (s, e) => action();
            return item;
        }

        // UI: assemble note commands.
        private ContextMenu BuildMenu()
        {
            var menu = new ContextMenu();
            menu.Items.Add(Item("Duplicate", () => service.Create(note)));
            menu.Items.Add(Item("ShowAll", service.ShowAll));
            menu.Items.Add(Item("RestoreSize", RestoreNoteSize));
            menu.Items.Add(Item("Settings", () => ((App)Application.Current).ShowSettings()));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Background", () => ChangeColor(note.backgroundColor, new Settings().backgroundColor, value => note.backgroundColor = value)));
            menu.Items.Add(Item("Foreground", () => ChangeColor(note.foregroundColor, new Settings().foregroundColor, value => note.foregroundColor = value)));
            menu.Items.Add(Item("FontFamily", ChangeFont));
            var modes = ModeMenu();
            menu.Items.Add(modes);
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Exit", () => ((App)Application.Current).ExitApplication()));
            menu.Closed += (s, e) =>
            {
                menu.ClearValue(ContextMenu.PlacementProperty);
                menu.ClearValue(ContextMenu.PlacementTargetProperty);
            };
            return menu;
        }

        // FONT: installed typefaces with a sample before applying.
        private void ChangeFont()
        {
            var selected = FontWindow.Ask(this, note.fontFamily);
            if (selected != null) note.fontFamily = selected;
        }

        // RGB: shared color editor.
        private void ChangeColor(string current, string defaultColor, Action<string> apply)
        {
            var value = ColorWindow.Ask(this, current, defaultColor);
            if (value == null) return;
            apply(value);
        }

        // MODE: requested mode stays checked after fallback.
        private MenuItem ModeMenu()
        {
            var menu = new MenuItem
            {
                Header = Loc.Get("Mode")
            };
            foreach (var mode in new[] { "normal", "topmost", "desktop" })
            {
                var item = Item(mode, () => note.displayMode = mode);
                item.IsCheckable = true;
                item.IsChecked = note.displayMode == mode;
                menu.SubmenuOpened += (s, e) => item.IsChecked = note.displayMode == mode;
                menu.Items.Add(item);
            }
            return menu;
        }

        // DEL: explicit confirmation.
        private void Delete()
        {
            if (MessageBox.Show(this, Loc.Get("DeleteConfirm"), Loc.Get("AppTitle"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            service.Delete(note);
        }

        // UI: Alt+F4 and taskbar close also require deletion confirmation.
        private void OnClosing(object sender, CancelEventArgs e)
        {
            if (destroying) return;
            e.Cancel = true;
            Dispatcher.BeginInvoke(new Action(Delete));
        }

        // FREE: detach events and destroy HWND.
        public void Destroy()
        {
            if (destroying) return;
            destroying = true;
            ready = false;
            note.PropertyChanged -= NoteChanged;
            if (desktop != null) desktop.Dispose();
            SourceInitialized -= InitializedSource;
            LocationChanged -= GeometryChanged;
            SizeChanged -= GeometryChanged;
            Closing -= OnClosing;
            Close();
        }
    }
}
