using System;
using System.IO;
using System.Text;

namespace StickyNote.Utilities
{
    internal static class AtomicFile
    {
        private static readonly Encoding Utf8 = new UTF8Encoding(false);

        // UTF8: shared durable text writer.
        internal static void Write(string path, string text, string previousPath = null)
        {
            Commit(path, stream =>
            {
                using (var writer = new StreamWriter(stream, Utf8, 16384, true))
                {
                    writer.Write(text);
                }
            }, previousPath);
        }

        // ARCH: retain exact bytes, including invalid UTF-8.
        internal static void Copy(string source, string destination)
        {
            using (var input = File.OpenRead(source))
            {
                Commit(destination, output => input.CopyTo(output), null);
            }
        }

        // IO: same-dir temp, flush, replace, previous-good backup.
        private static void Commit(string path, Action<FileStream> write, string previousPath)
        {
            path = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    write(stream);
                    stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temporary, path, previousPath ?? path + ".bak");
                else File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
    }
}
