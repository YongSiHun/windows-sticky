using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using StickyNote.Utilities;

namespace StickyNote.Views
{
    public sealed partial class ColorWindow : Window
    {
        private static readonly string[] Palette =
        {
            "#FFF2AD", "#D6EDB0", "#C5E5F5", "#F8D2DF", "#E3D5F5", "#FFFFFF", "#DDDDDD", "#333333",
            "#FFE082", "#AED581", "#81D4FA", "#F48FB1", "#CE93D8", "#FFCCBC", "#B0BEC5", "#000000",
            "#FFC107", "#4CAF50", "#2196F3", "#E91E63", "#9C27B0", "#FF5722", "#607D8B", "#795548",
            "#FF8F00", "#1B5E20", "#0D47A1", "#880E4F", "#4A148C", "#BF360C", "#37474F", "#3E2723"
        };
        private static readonly Brush HueBrush = CreateHueBrush();
        private readonly Color defaultColor;
        private readonly SolidColorBrush previewBrush = new SolidColorBrush();
        private readonly SolidColorBrush fieldBrush = new SolidColorBrush();
        private double saturation, brightness;
        private bool updating = true;
        internal string SelectedColor { get; private set; }

        // INIT: load the chosen color and build the shared palette.
        internal ColorWindow(string current, string defaultColor)
        {
            this.defaultColor = ParseColor(defaultColor);
            InitializeComponent();
            Preview.Background = previewBrush;
            ColorField.Background = fieldBrush;
            HueInput.Background = HueBrush;
            FillPalette();
            SelectRgb(ParseColor(current));
        }

        // RGB: convert a validated color string to the WPF representation.
        internal static Color ParseColor(string color)
        {
            return (Color)ColorConverter.ConvertFromString(color);
        }

        // PICK: map the pointer to saturation and brightness.
        private void StartSelection(object sender, MouseButtonEventArgs e)
        {
            ColorField.CaptureMouse();
            SelectPointer(e.GetPosition(ColorField));
            e.Handled = true;
        }

        // PICK: follow the pointer while the mouse is captured.
        private void MoveSelection(object sender, MouseEventArgs e)
        {
            if (ColorField.IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed)
                SelectPointer(e.GetPosition(ColorField));
        }

        // PICK: release capture when the user finishes dragging.
        private void EndSelection(object sender, MouseButtonEventArgs e)
        {
            ColorField.ReleaseMouseCapture();
        }

        // HSV: convert field coordinates to normalized values.
        private void SelectPointer(Point point)
        {
            SelectAt(point.X / ColorField.ActualWidth, point.Y / ColorField.ActualHeight);
        }

        // HSV: select a point without letting RGB rounding reposition the marker.
        internal void SelectAt(double x, double y)
        {
            saturation = Math.Max(0, Math.Min(1, x));
            brightness = 1 - Math.Max(0, Math.Min(1, y));
            SetChannels(FromHsv(HueInput.Value, saturation, brightness));
        }

        // HSV: retain the chosen saturation and brightness while changing hue.
        private void HueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!updating) SetChannels(FromHsv(e.NewValue, saturation, brightness));
        }

        // RGB: update HSV when the user adjusts one of the channels.
        private void ChannelChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!updating) SelectRgb(Color.FromRgb((byte)RedInput.Value, (byte)GreenInput.Value, (byte)BlueInput.Value));
        }

        // RGB: keep the selected hue when switching to gray.
        private void SelectRgb(Color color)
        {
            var high = Math.Max(color.R, Math.Max(color.G, color.B));
            var low = Math.Min(color.R, Math.Min(color.G, color.B));
            var delta = high - low;
            brightness = high / 255d;
            saturation = high == 0 ? 0 : (double)delta / high;
            updating = true;
            if (delta > 0) HueInput.Value = GetHue(color, high, delta);
            SetChannels(color);
        }

        // HSV: derive hue from the dominant RGB channel.
        private static double GetHue(Color color, int high, int delta)
        {
            if (high == color.R) return ((color.G - color.B) / (double)delta * 60 + 360) % 360;
            if (high == color.G) return ((color.B - color.R) / (double)delta + 2) * 60;
            return ((color.R - color.G) / (double)delta + 4) * 60;
        }

        // RGB: convert the hue sector, saturation and brightness into channels.
        private static Color FromHsv(double hue, double saturation, double brightness)
        {
            double sector = hue % 360 / 60;
            double chroma = brightness * saturation;
            double secondary = chroma * (1 - Math.Abs(sector % 2 - 1));
            double minimum = brightness - chroma;
            byte high = (byte)Math.Round(brightness * 255);
            byte middle = (byte)Math.Round((secondary + minimum) * 255);
            byte low = (byte)Math.Round(minimum * 255);
            switch ((int)sector)
            {
                case 0: return Color.FromRgb(high, middle, low);
                case 1: return Color.FromRgb(middle, high, low);
                case 2: return Color.FromRgb(low, high, middle);
                case 3: return Color.FromRgb(low, middle, high);
                case 4: return Color.FromRgb(middle, low, high);
                default: return Color.FromRgb(high, low, middle);
            }
        }

        // RGB: synchronize the channels and preview without nested edits.
        private void SetChannels(Color color)
        {
            updating = true;
            RedInput.Value = color.R;
            GreenInput.Value = color.G;
            BlueInput.Value = color.B;
            updating = false;
            fieldBrush.Color = FromHsv(HueInput.Value, 1, 1);
            previewBrush.Color = color;
            SelectedColor = string.Format("#{0:X2}{1:X2}{2:X2}", color.R, color.G, color.B);
            HexValue.Text = SelectedColor;
            HexValue.Foreground = PreviewTextBrush(color);
            PlaceMarker();
        }

        // RGB: choose the more legible text color for the selected swatch.
        private static Brush PreviewTextBrush(Color color)
        {
            double luminance = color.ScR * .2126 + color.ScG * .7152 + color.ScB * .0722;
            return luminance >= .179 ? Brushes.Black : Brushes.White;
        }

        // PICK: update the marker when the field changes size.
        private void ResizeField(object sender, SizeChangedEventArgs e)
        {
            PlaceMarker();
        }

        // PICK: keep the marker visible at the edge of the field.
        private void PlaceMarker()
        {
            Canvas.SetLeft(SelectionMarker, saturation * Math.Max(0, ColorField.ActualWidth - SelectionMarker.Width));
            Canvas.SetTop(SelectionMarker, (1 - brightness) * Math.Max(0, ColorField.ActualHeight - SelectionMarker.Height));
        }

        // HSV: reuse a frozen rainbow brush across picker windows.
        private static Brush CreateHueBrush()
        {
            var brush = new LinearGradientBrush
            {
                StartPoint = new Point(0, .5),
                EndPoint = new Point(1, .5)
            };
            for (int index = 0; index <= 6; index++)
            {
                brush.GradientStops.Add(new GradientStop(FromHsv(index * 60, 1, 1), index / 6d));
            }
            brush.Freeze();
            return brush;
        }

        // RGB: create the available presets with keyboard and screen reader access.
        private void FillPalette()
        {
            var style = (Style)FindResource("Swatch");
            foreach (var hex in Palette)
            {
                var color = ParseColor(hex);
                var brush = new SolidColorBrush(color);
                brush.Freeze();
                var swatch = new Button { Style = style, Background = brush, ToolTip = hex, Tag = hex };
                AutomationProperties.SetName(swatch, hex);
                swatch.Click += (sender, args) => SelectRgb(color);
                PaletteGrid.Children.Add(swatch);
            }
        }

        // RGB: stage the factory color in the dialog.
        private void ResetColor(object sender, RoutedEventArgs e)
        {
            SelectRgb(defaultColor);
        }

        // UI: accept the staged color.
        private void ApplyColor(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
        }

        // UI: open the picker at a size that fits the owner's monitor.
        internal static string Ask(Window owner, string title, string current, string defaultColor)
        {
            var dialog = new ColorWindow(current, defaultColor)
            {
                Title = Loc.Get(title),
                Owner = owner,
                Icon = owner.Icon
            };
            Services.ScreenService.FitDialog(dialog, owner);
            return dialog.ShowDialog() == true ? dialog.SelectedColor : null;
        }
    }
}
