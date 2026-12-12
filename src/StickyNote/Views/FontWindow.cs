using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using StickyNote.Services;

namespace StickyNote.Views
{
    public sealed partial class FontWindow : Window
    {
        internal string SelectedFont { get { return FontChoice.SelectedItem as string; } }

        // INIT: list installed fonts and retain a saved family when it is unavailable.
        internal FontWindow(string current)
        {
            InitializeComponent();
            var names = InstalledFonts.Names;
            var match = Array.Find(names, name => string.Equals(name, current, StringComparison.OrdinalIgnoreCase));
            FontChoice.ItemsSource = match == null ? new[] { current }.Concat(names) : names;
            FontChoice.SelectedItem = match ?? current;
        }

        // FONT: render the sample using the local typeface or the system fallback.
        private void FontChanged(object sender, SelectionChangedEventArgs e)
        {
            if (SelectedFont == null) return;
            Preview.FontFamily = InstalledFonts.Resolve(SelectedFont);
            FontStatus.Visibility = InstalledFonts.Contains(SelectedFont) ? Visibility.Collapsed : Visibility.Visible;
        }

        // UI: accept the selected font.
        private void ApplyFont(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
        }

        // UI: return the typeface when the user applies the choice.
        internal static string Ask(Window owner, string current)
        {
            var dialog = new FontWindow(current) { Owner = owner, Icon = owner.Icon };
            ScreenService.FitDialog(dialog, owner);
            return dialog.ShowDialog() == true ? dialog.SelectedFont : null;
        }
    }
}
