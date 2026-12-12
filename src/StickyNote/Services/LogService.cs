using System;
using System.IO;
using System.Linq;
using StickyNote.Utilities;

namespace StickyNote.Services
{
    public sealed class LogService
    {
        private readonly string directory;
        private readonly object gate = new object();
        private DateTime lastPrunedDay;

        // LOG: store diagnostics inside the application data directory.
        public LogService(string root)
        {
            directory = Path.Combine(root, "logs");
        }

        // ERR: no message, stack, title or content.
        private static string ErrorCode(Exception error)
        {
            if (error == null) return "";
            var native = error as System.ComponentModel.Win32Exception;
            return error.GetType().Name + (native == null ? "" : " code=" + native.NativeErrorCode);
        }

        // GC: expire a log and its previous-good copy together.
        private void Prune(string current)
        {
            var previous = Directory.GetFiles(directory, "*.log").Where(file => file != current);
            foreach (var file in previous.OrderByDescending(File.GetLastWriteTimeUtc).Skip(6))
            {
                File.Delete(file);
                if (File.Exists(file + ".bak")) File.Delete(file + ".bak");
            }
        }

        // LOG: record the operation and exception type without user data.
        public void Write(string operation, Exception error = null)
        {
            lock (gate)
            {
                try
                {
                    Append(operation, error);
                }
                catch (Exception)
                {
                    // Logging must never make the app unusable.
                }
            }
        }

        // IO: append one metadata line and check retention once per UTC day.
        private void Append(string operation, Exception error)
        {
            Directory.CreateDirectory(directory);
            var now = DateTime.UtcNow;
            var path = Path.Combine(directory, now.ToString("yyyyMMdd") + ".log");
            var exists = File.Exists(path);
            if (exists && new FileInfo(path).Length > 1024 * 1024) return;
            var line = now.ToString("o") + " " + operation + " " + ErrorCode(error) + Environment.NewLine;
            var previous = exists ? File.ReadAllText(path) : "";
            AtomicFile.Write(path, previous + line);
            if (lastPrunedDay == now.Date) return;
            Prune(path);
            lastPrunedDay = now.Date;
        }
    }
}
