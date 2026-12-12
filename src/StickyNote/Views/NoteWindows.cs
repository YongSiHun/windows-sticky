using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using StickyNote.Models;
using StickyNote.Services;

namespace StickyNote.Views
{
    internal sealed class NoteWindows : IDisposable
    {
        private readonly Dictionary<string, NoteWindow> windows = new Dictionary<string, NoteWindow>();
        private readonly NoteService notes;
        private readonly LogService log;
        private readonly Action showSettings;

        // INIT: connect note requests to the window registry.
        internal NoteWindows(NoteService notes, LogService log, Action showSettings)
        {
            this.notes = notes;
            this.log = log;
            this.showSettings = showSettings;
            notes.ShowRequested += Show;
            notes.CloseRequested += Close;
        }

        // UI: reuse an open editor or create one for the requested note.
        private void Show(Note note, bool activate)
        {
            NoteWindow window;
            if (!windows.TryGetValue(note.id, out window))
            {
                window = new NoteWindow(note, notes, log, showSettings) { ShowActivated = activate };
                windows.Add(note.id, window);
                window.Show();
            }
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            if (activate) window.ActivateEditor();
        }

        // UI: release the editor when its note is removed or hidden.
        private void Close(Note note)
        {
            NoteWindow window;
            if (!windows.TryGetValue(note.id, out window)) return;
            windows.Remove(note.id);
            window.Destroy();
        }

        // DPI: share one set of monitor bounds across open editors.
        internal void RepositionAll()
        {
            var first = windows.Values.FirstOrDefault();
            if (first == null) return;
            var areas = ScreenService.WorkAreas(first);
            foreach (var window in windows.Values)
            {
                window.Reposition(areas);
            }
        }

        // FREE: detach requests and close any remaining editors.
        public void Dispose()
        {
            notes.ShowRequested -= Show;
            notes.CloseRequested -= Close;
            foreach (var window in windows.Values)
            {
                window.Destroy();
            }
            windows.Clear();
        }
    }
}
