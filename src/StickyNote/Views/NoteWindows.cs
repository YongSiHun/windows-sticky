using System.Collections.Generic;
using StickyNote.Models;
using StickyNote.Services;

namespace StickyNote.Views
{
    internal sealed class NoteWindows
    {
        private readonly Dictionary<string, NoteWindow> windows = new Dictionary<string, NoteWindow>();
        private readonly NoteService notes;
        private readonly LogService log;

        public NoteWindows(NoteService notes, LogService log)
        {
            this.notes = notes;
            this.log = log;
            notes.ShowRequested += Show;
            notes.CloseRequested += Close;
        }

        private void Show(Note note, bool activate)
        {
            NoteWindow window;
            if (!windows.TryGetValue(note.id, out window))
            {
                window = new NoteWindow(note, notes, log);
                windows.Add(note.id, window);
                window.ShowActivated = activate;
                window.Show();
            }
            if (window.WindowState == System.Windows.WindowState.Minimized) window.WindowState = System.Windows.WindowState.Normal;
            if (activate) window.ActivateEditor();
        }

        private void Close(Note note)
        {
            NoteWindow window;
            if (!windows.TryGetValue(note.id, out window)) return;
            windows.Remove(note.id);
            window.Destroy();
        }

        public void RepositionAll()
        {
            foreach (var window in windows.Values) window.Reposition();
        }
    }
}
