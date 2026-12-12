using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using StickyNote.Models;
using Forms = System.Windows.Forms;

namespace StickyNote.Services
{
    public static class ScreenService
    {
        // RECT: choose the monitor with the most overlap or the closest origin.
        public static Rect Clamp(Rect note, Rect[] workAreas)
        {
            if (workAreas == null || workAreas.Length == 0) return note;
            var target = BestArea(note, workAreas);
            var width = Math.Min(note.Width, target.Width);
            var height = Math.Min(note.Height, target.Height);
            return new Rect(
                Math.Max(target.Left, Math.Min(note.Left, target.Right - width)),
                Math.Max(target.Top, Math.Min(note.Top, target.Bottom - height)),
                width, height);
        }

        // MON: select a work area in one pass.
        private static Rect BestArea(Rect note, Rect[] workAreas)
        {
            int best = 0;
            double area = -1, distance = double.MaxValue;
            for (int index = 0; index < workAreas.Length; index++)
            {
                var candidate = workAreas[index];
                var overlap = Overlap(note, candidate);
                var dx = candidate.Left - note.Left;
                var dy = candidate.Top - note.Top;
                var squaredDistance = dx * dx + dy * dy;
                if (!Closer(overlap, area, squaredDistance, distance)) continue;
                best = index;
                area = overlap;
                distance = squaredDistance;
            }
            return workAreas[best];
        }

        // RECT: measure the visible part of a note on one monitor.
        private static double Overlap(Rect note, Rect area)
        {
            var intersection = Rect.Intersect(note, area);
            return intersection.IsEmpty ? 0 : intersection.Width * intersection.Height;
        }

        // MON: break equal overlap by distance.
        private static bool Closer(double overlap, double bestOverlap, double distance, double bestDistance)
        {
            return overlap > bestOverlap || (overlap == bestOverlap && distance < bestDistance);
        }

        // DPI: read monitor work areas in WPF coordinates.
        internal static Rect[] WorkAreas(Window window)
        {
            var screens = Forms.Screen.AllScreens;
            var transform = ScreenTransform(window);
            var areas = new Rect[screens.Length];
            for (int index = 0; index < areas.Length; index++)
            {
                areas[index] = ToRect(screens[index].WorkingArea, transform);
            }
            return areas;
        }

        // DPI: convert physical pixels using the window's system DPI.
        private static Matrix ScreenTransform(Window window)
        {
            var source = PresentationSource.FromVisual(window);
            if (source == null || source.CompositionTarget == null) return Matrix.Identity;
            return source.CompositionTarget.TransformFromDevice;
        }

        // RECT: convert a monitor work area from pixels to DIPs.
        private static Rect ToRect(System.Drawing.Rectangle area, Matrix transform)
        {
            return new Rect(transform.Transform(new Point(area.Left, area.Top)),
                transform.Transform(new Point(area.Right, area.Bottom)));
        }

        // MON: place the first note near the primary work area's upper right.
        internal static void PlaceFirstNote(Note note)
        {
            var area = SystemParameters.WorkArea;
            note.x = Math.Max(area.Left, area.Right - note.width - 16);
            note.y = area.Top + 16;
        }

        // RECT: restore normal bounds with the dragged title under the pointer.
        internal static Rect RestoreAtPointer(Window window, double titleHeight)
        {
            var cursor = Forms.Cursor.Position;
            var pixel = new Point(cursor.X, cursor.Y);
            var local = window.PointFromScreen(pixel);
            var horizontalAnchor = Math.Max(0, Math.Min(1, local.X / window.ActualWidth));
            var verticalAnchor = Math.Max(0, Math.Min(titleHeight, local.Y));
            var transform = ScreenTransform(window);
            var point = transform.Transform(pixel);
            var workArea = ToRect(Forms.Screen.FromPoint(cursor).WorkingArea, transform);
            window.WindowState = WindowState.Normal;
            var bounds = new Rect(point.X - window.Width * horizontalAnchor, point.Y - verticalAnchor,
                window.Width, window.Height);
            return Clamp(bounds, new[] { workArea });
        }

        // MON: read the device name from the window's current monitor.
        internal static string MonitorName(Window window)
        {
            var handle = new WindowInteropHelper(window).Handle;
            return handle == IntPtr.Zero ? null : Forms.Screen.FromHandle(handle).DeviceName;
        }

        // DPI: bound a modal dialog to the owner's monitor.
        internal static void FitDialog(Window dialog, Window owner)
        {
            var handle = new WindowInteropHelper(owner).Handle;
            var area = ToRect(Forms.Screen.FromHandle(handle).WorkingArea, ScreenTransform(owner));
            dialog.MaxWidth = Math.Max(dialog.MinWidth, area.Width - 24);
            dialog.MaxHeight = Math.Max(dialog.MinHeight, area.Height - 24);
        }
    }
}
