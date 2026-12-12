using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using StickyNote.Models;

namespace StickyNote.Utilities
{
    public static class Json
    {
        private const int MaxCharacters = 32 * 1024 * 1024;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private static readonly Encoding Utf16LittleEndian = new UnicodeEncoding(false, false, true);
        private static readonly Encoding Utf16BigEndian = new UnicodeEncoding(true, false, true);
        private static readonly Encoding Utf32LittleEndian = new UTF32Encoding(false, false, true);
        private static readonly Encoding Utf32BigEndian = new UTF32Encoding(true, false, true);
        private static readonly string[] NoteStrings =
        {
            "id", "title", "content", "backgroundColor", "foregroundColor", "displayMode", "createdAt", "updatedAt"
        };
        private static readonly string[] NoteNumbers = { "fontSize", "opacity", "x", "y", "width", "height" };
        private static readonly string[] SettingsStrings = { "backgroundColor", "foregroundColor", "displayMode", "language" };
        private static readonly string[] SettingsNumbers = { "fontSize", "opacity" };

        // JSON: bounded serializer.
        private static JavaScriptSerializer Serializer()
        {
            return new JavaScriptSerializer
            {
                MaxJsonLength = MaxCharacters,
                RecursionLimit = 32
            };
        }

        // JSON: serialize a portable document.
        public static string Write<T>(T value)
        {
            return Serializer().Serialize(value);
        }

        // IO: decode a bounded document through one read handle.
        internal static T ReadFile<T>(string path)
        {
            return Read<T>(ReadText(path));
        }

        // TXT: support Unicode byte-order marks and reject damaged byte sequences.
        internal static string ReadText(string path)
        {
            using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var encoding = ReadEncoding(stream);
                var bytesPerCharacter = encoding is UTF32Encoding ? 4L : 3L;
                if (stream.Length > MaxCharacters * bytesPerCharacter + 4) throw new InvalidDataException("Document too large.");
                using (var reader = new StreamReader(stream, encoding, false))
                    return ReadBounded(reader);
            }
        }

        // TXT: select a strict decoder from the input's byte-order mark.
        private static Encoding ReadEncoding(Stream stream)
        {
            switch ((stream.ReadByte() << 8) | stream.ReadByte())
            {
                case 0xFFFE:
                    return ReadLittleEndianEncoding(stream);
                case 0xFEFF:
                    return Utf16BigEndian;
                case 0:
                    if (stream.ReadByte() == 0xFE && stream.ReadByte() == 0xFF) return Utf32BigEndian;
                    break;
            }
            stream.Position = 0;
            return Utf8;
        }

        // TXT: distinguish the UTF-32 and UTF-16 little-endian marks.
        private static Encoding ReadLittleEndianEncoding(Stream stream)
        {
            if (stream.ReadByte() == 0 && stream.ReadByte() == 0) return Utf32LittleEndian;
            stream.Position = 2;
            return Utf16LittleEndian;
        }

        // TXT: cap decoded text before passing it to the serializer.
        private static string ReadBounded(TextReader reader)
        {
            if (reader.Peek() == '\uFEFF') reader.Read();
            var buffer = new char[4096];
            var text = new StringBuilder();
            int count;
            while ((count = reader.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (text.Length + count > MaxCharacters) throw new InvalidDataException("Document too large.");
                text.Append(buffer, 0, count);
            }
            return text.ToString();
        }

        // JSON: validate shape before conversion.
        public static T Read<T>(string value)
        {
            var serializer = Serializer();
            var raw = serializer.DeserializeObject(value) as Dictionary<string, object>;
            CheckShape(raw, typeof(T));
            return serializer.ConvertToType<T>(raw);
        }

        // VER: schema dispatch.
        private static void CheckShape(Dictionary<string, object> raw, Type type)
        {
            CheckVersion(raw);
            if (type == typeof(BackupDocument))
            {
                CheckBackup(raw);
                return;
            }
            if (type == typeof(NoteDocument))
            {
                CheckNotes(raw);
                return;
            }
            if (type == typeof(Settings)) CheckSettings(raw);
        }

        // VER: reject unknown/missing versions.
        private static void CheckVersion(Dictionary<string, object> raw)
        {
            object version;
            if (raw == null || !raw.TryGetValue("schemaVersion", out version)) throw new InvalidDataException("Missing schema version.");
            if (!IsNumber(version)) throw new InvalidDataException("Invalid schema version.");
            if (!(version is int) || (int)version != 1) throw new NotSupportedException("Unsupported schema version.");
        }

        // BAK: validate both documents.
        private static void CheckBackup(Dictionary<string, object> raw)
        {
            Require(raw, "notes", "settings");
            CheckShape(raw["notes"] as Dictionary<string, object>, typeof(NoteDocument));
            CheckShape(raw["settings"] as Dictionary<string, object>, typeof(Settings));
        }

        // NOTES: required fields before deserialization defaults.
        private static void CheckNotes(Dictionary<string, object> raw)
        {
            Require(raw, "notes");
            var notes = raw["notes"] as object[];
            if (notes == null) throw new InvalidDataException("Missing notes.");
            foreach (var item in notes)
            {
                CheckNote(item as Dictionary<string, object>);
            }
        }

        // NOTE: reject missing or mistyped note fields before converting the object.
        private static void CheckNote(Dictionary<string, object> raw)
        {
            if (raw == null) throw new InvalidDataException("Missing note.");
            RequireTypes(raw, NoteStrings, value => value is string);
            RequireTypes(raw, NoteNumbers, IsNumber);
            RequireType(raw, "isVisible", value => value is bool);
            CheckOptionalFont(raw);
        }

        // CFG: enforce the v1 settings field types.
        private static void CheckSettings(Dictionary<string, object> raw)
        {
            RequireTypes(raw, SettingsStrings, value => value is string);
            RequireTypes(raw, SettingsNumbers, IsNumber);
            RequireType(raw, "startWithWindows", value => value is bool);
            CheckOptionalFont(raw);
        }

        // FONT: permit older files without a font name.
        private static void CheckOptionalFont(Dictionary<string, object> raw)
        {
            object value;
            if (raw.TryGetValue("fontFamily", out value) && !(value is string)) throw new InvalidDataException("Invalid font name.");
        }

        // REQ: validate shared field types without serializer coercion.
        private static void RequireTypes(Dictionary<string, object> raw, string[] keys, Func<object, bool> matches)
        {
            foreach (var key in keys)
            {
                RequireType(raw, key, matches);
            }
        }

        // REQ: check that a field exists and has its declared JSON type.
        private static void RequireType(Dictionary<string, object> raw, string key, Func<object, bool> matches)
        {
            object value;
            if (!raw.TryGetValue(key, out value) || !matches(value)) throw new InvalidDataException("Invalid document field.");
        }

        // NUM: accept JSON numbers in the serializer's supported representations.
        private static bool IsNumber(object value)
        {
            return value is int || value is long || value is decimal || value is double;
        }

        // REQ: reject missing objects or fields.
        private static void Require(Dictionary<string, object> raw, params string[] keys)
        {
            foreach (var key in keys)
            {
                if (!raw.ContainsKey(key)) throw new InvalidDataException("Missing field.");
            }
        }

    }
}
