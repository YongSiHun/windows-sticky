using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows.Threading;
using StickyNote.Models;
using StickyNote.Utilities;

namespace StickyNote.Services
{
    public sealed class NoteService : IDisposable
    {
        private readonly List<Note> notes = new List<Note>();
        public ReadOnlyCollection<Note> Notes { get; private set; }

        public event Action<Note, bool> ShowRequested;
        public event Action<Note> CloseRequested;
        private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        private readonly Action changed;
        public Settings Settings { get; internal set; }

        // INIT: keep edits and snapshots on the owning dispatcher.
        public NoteService(Settings settings, Action changed)
        {
            Notes = notes.AsReadOnly();
            Settings = settings;
            this.changed = changed;
        }

        // LOAD: replace tracked notes and open visible editors.
        public void Load(IEnumerable<Note> incoming)
        {
            ReleaseNoteResources();
            notes.Clear();
            foreach (var note in incoming)
            {
                Track(note);
            }
            foreach (var note in Notes.Where(n => n.isVisible))
            {
                RequestWindow(note, false);
            }
        }

        // EDIT: timestamp the edit and request autosave.
        private void Changed(object sender, PropertyChangedEventArgs e)
        {
            ((Note)sender).updatedAt = DateTime.UtcNow.ToString("o");
            changed();
        }

        // NOTE: create an independent note and request its editor.
        public Note Create(Note original = null, Note anchor = null, Action<Note> position = null)
        {
            var note = original == null ? CreateDefaultNote() : Duplicate(original);
            PlaceNear(note, anchor ?? original);
            if (position != null) position(note);
            note.isVisible = true;
            Track(note);
            Show(note);
            changed();
            return note;
        }

        // COPY: assign a fresh identity and timestamps for a duplicate.
        private static Note Duplicate(Note original)
        {
            var note = original.Clone();
            note.id = Guid.NewGuid().ToString();
            note.createdAt = note.updatedAt = DateTime.UtcNow.ToString("o");
            return note;
        }

        // RECT: stagger a new note beside the note that opened it.
        private static void PlaceNear(Note note, Note anchor)
        {
            if (anchor == null) return;
            note.x = anchor.x + 24;
            note.y = anchor.y + 24;
        }

        // CFG: apply the current defaults to a new note.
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

        // EVT: subscribe to edits after adding the note.
        private void Track(Note note)
        {
            notes.Add(note);
            note.PropertyChanged += Changed;
        }

        // UI: let the presentation layer open the editor.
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
            note.PropertyChanged -= Changed;
            Hide(note);
            notes.Remove(note);
            changed();
        }

        // UI: open all notes and focus the last editor.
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
            return new BackupDocument
            {
                notes = SnapshotNotes(),
                settings = Settings.Clone()
            };
        }

        // COPY: detach note fields from the UI on the owner dispatcher.
        internal NoteDocument SnapshotNotes()
        {
            dispatcher.VerifyAccess();
            var copies = new List<Note>(notes.Count);
            foreach (var note in notes)
            {
                copies.Add(note.Clone());
            }
            return new NoteDocument { notes = copies };
        }

        // FREE: release owned resources.
        public void Dispose()
        {
            ReleaseNoteResources();
        }

        // FREE: detach edits and close editors before reloading or disposal.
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
