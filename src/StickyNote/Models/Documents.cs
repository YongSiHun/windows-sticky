using System.Collections.Generic;

namespace StickyNote.Models
{
    public sealed class NoteDocument
    {
        public int schemaVersion { get; set; }
        public List<Note> notes { get; set; }

        // DOC: initialize an empty v1 collection.
        public NoteDocument()
        {
            schemaVersion = 1;
            notes = new List<Note>();
        }
    }

    public sealed class BackupDocument
    {
        public int schemaVersion { get; set; }
        public NoteDocument notes { get; set; }
        public Settings settings { get; set; }

        // BAK: initialize the v1 backup envelope.
        public BackupDocument()
        {
            schemaVersion = 1;
        }
    }
}
