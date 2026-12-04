using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using StickyNote.Models;
using StickyNote.Utilities;

namespace StickyNote.Services
{
    public sealed class NoteService : IDisposable
    {
        private readonly ObservableCollection<Note> _notes = new ObservableCollection<Note>();
        public ObservableCollection<Note> Notes
        {
            get
            {
                return _notes;
            }
        }

        public event Action<Note, bool> ShowRequested;
        public event Action<Note> CloseRequested;
        private readonly System.Windows.Threading.Dispatcher dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        private readonly Action changed;
        public Settings Settings { get; set; }
        // Track note state on the dispatcher. The presentation layer owns its windows.
        public NoteService(Settings settings, Action changed)
        {
            Settings = settings;
            this.changed = changed;
        }

        // Imported documents have already passed storage validation.
        public void Load(IEnumerable<Note> notes)
        {
            ReleaseNoteResources();
            Notes.Clear();
            foreach (var note in notes)
            {
                Track(note);
            }
            foreach (var note in Notes.Where(n => n.isVisible))
            {
                RequestWindow(note, false);
            }
        }

        // EVT: publish property change.
        private void Changed(object sender, PropertyChangedEventArgs e)
        {
            ((Note)sender).updatedAt = DateTime.UtcNow.ToString("o");
            changed();
        }

        // NOTE: new identity and defaults or duplicate.
        public Note Create(Note original = null, bool firstRun = false)
        {
            var note = original != null ? original.Clone() : CreateDefaultNote();
            note.id = Guid.NewGuid().ToString();
            note.createdAt = note.updatedAt = DateTime.UtcNow.ToString("o");
            if (firstRun)
            {
                var area = System.Windows.SystemParameters.WorkArea;
                note.x = Math.Max(area.Left, area.Right - note.width - 16);
                note.y = area.Top + 16;
            }
            if (original != null)
            {
                note.x += 24;
                note.y += 24;
            }
            note.isVisible = true;
            Track(note);
            Show(note);
            changed();
            return note;
        }

        // Create a detached note using the user's current defaults.
        private Note CreateDefaultNote()
        {
            return new Note
            {
                title = Loc.Get("NewNote"),
                backgroundColor = Settings.backgroundColor,
                foregroundColor = Settings.foregroundColor,
                fontSize = Settings.fontSize,
                fontFamily = Settings.fontFamily,
                opacity = Settings.opacity,
                displayMode = Settings.displayMode
            };
        }

        // Track edits only after the note has entered the collection.
        private void Track(Note note)
        {
            Notes.Add(note);
            note.PropertyChanged += Changed;
        }

        private void RequestWindow(Note note, bool activate)
        {
            if (ShowRequested != null) ShowRequested(note, activate);
        }

        // UI: mark visible and open editor.
        public void Show(Note note)
        {
            note.isVisible = true;
            RequestWindow(note, true);
        }

        // UI: release hidden editor resources.
        public void Hide(Note note)
        {
            note.isVisible = false;
            if (CloseRequested != null) CloseRequested(note);
        }

        // DEL: remove note after caller confirmation.
        public void Delete(Note note)
        {
            Hide(note);
            note.PropertyChanged -= Changed;
            Notes.Remove(note);
            changed();
        }

        // Restore all editors, transferring keyboard focus only once.
        public void ShowAll()
        {
            for (int index = 0; index < Notes.Count; index++)
            {
                var note = Notes[index];
                note.isVisible = true;
                RequestWindow(note, index == Notes.Count - 1);
            }
        }

        // UI: hide each note.
        public void HideAll()
        {
            foreach (var note in Notes)
            {
                Hide(note);
            }
        }

        // COPY: capture detached state on owner dispatcher.
        public BackupDocument Snapshot()
        {
            dispatcher.VerifyAccess();
            return new BackupDocument
            {
                notes = new NoteDocument
                {
                    notes = Notes.Select(n => n.Clone()).ToList()
                },
                settings = Settings.Clone()
            };
        }

        // FREE: release owned resources.
        public void Dispose()
        {
            ReleaseNoteResources();
        }

        // Release live windows and subscriptions before a reload or final disposal.
        private void ReleaseNoteResources()
        {
            foreach (var note in Notes)
            {
                note.PropertyChanged -= Changed;
                if (CloseRequested != null) CloseRequested(note);
            }
        }
    }
}
