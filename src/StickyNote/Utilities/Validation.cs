using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using StickyNote.Models;

namespace StickyNote.Utilities
{
    public static class Validation
    {
        private static readonly Regex ColorPattern = new Regex(@"\A#[0-9A-Fa-f]{6}\z");
        private static readonly char[] InvalidFontCharacters = { '\r', '\n', '\0' };
        internal static readonly ReadOnlyCollection<string> Modes = Array.AsReadOnly(new[] { "desktop", "normal", "topmost" });

        // HEX: schema color.
        public static bool Color(string value)
        {
            return value != null && ColorPattern.IsMatch(value);
        }

        // MODE: persisted request.
        public static bool Mode(string mode)
        {
            return Modes.Contains(mode);
        }

        // NUM: reject NaN/Inf.
        public static bool Finite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        // RNG: inclusive finite range.
        private static bool Range(double value, double min, double max)
        {
            return Finite(value) && value >= min && value <= max;
        }

        // REQ: reject invalid fields.
        private static void Require(bool valid)
        {
            if (!valid) throw new InvalidDataException("Invalid document fields.");
        }

        // STYLE: shared note/default bounds.
        private static void Style(string background, string foreground, string mode, double font, double opacity)
        {
            Require(Color(background));
            Require(Color(foreground));
            Require(Mode(mode));
            Require(Range(font, 8, 72));
            Require(Range(opacity, .3, 1));
        }

        // CFG: validate defaults.
        public static void Settings(Settings settings)
        {
            Require(settings != null);
            SchemaVersion(settings.schemaVersion);
            Require(settings.language == "ko" || settings.language == "en");
            Require(FontName(settings.fontFamily));
            Style(settings.backgroundColor, settings.foregroundColor, settings.displayMode, settings.fontSize, settings.opacity);
        }

        // DOC: bounded collection, unique IDs.
        public static void Notes(NoteDocument document)
        {
            Require(document != null);
            SchemaVersion(document.schemaVersion);
            Require(document.notes != null);
            Require(document.notes.Count <= 10000);
            var ids = new HashSet<Guid>();
            foreach (var note in document.notes)
            {
                ValidateNote(note, ids);
            }
        }

        // VER: protect files with versions the app cannot write safely.
        private static void SchemaVersion(int version)
        {
            if (version != 1) throw new NotSupportedException("Unsupported schema version.");
        }

        // NOTE: identity, text, style, geometry, UTC.
        private static void ValidateNote(Note note, HashSet<Guid> ids)
        {
            Require(note != null);
            Guid id;
            Require(Guid.TryParse(note.id, out id));
            Require(ids.Add(id));
            Require(Text(note.title, 500));
            Require(Text(note.content, 1000000));
            Require(FontName(note.fontFamily));
            Style(note.backgroundColor, note.foregroundColor, note.displayMode, note.fontSize, note.opacity);
            Require(Range(note.x, -1000000, 1000000));
            Require(Range(note.y, -1000000, 1000000));
            Require(Range(note.width, 200, 10000));
            Require(Range(note.height, 160, 10000));
            Require(Utc(note.createdAt));
            Require(Utc(note.updatedAt));
        }

        // TXT: bounded non-null text.
        private static bool Text(string value, int limit)
        {
            return value != null && value.Length <= limit;
        }

        // FONT: absent typefaces use WPF fallback; persisted names remain portable.
        private static bool FontName(string value)
        {
            return !string.IsNullOrWhiteSpace(value) && value.Length <= 200 && value.IndexOfAny(InvalidFontCharacters) < 0;
        }

        // UTC: round-trip timestamp.
        private static bool Utc(string value)
        {
            DateTimeOffset timestamp;
            return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out timestamp) && timestamp.Offset == TimeSpan.Zero;
        }
    }
}
