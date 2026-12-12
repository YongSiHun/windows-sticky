using System;
using System.Threading.Tasks;
using System.Windows.Threading;
using StickyNote.Models;
using StickyNote.Data;

namespace StickyNote.Services
{
    // All public calls are dispatcher-affine. Background storage receives detached snapshots only.
    public sealed class AutosaveService : IDisposable
    {
        private static readonly Task Completed = Task.FromResult(0);
        private readonly DispatcherTimer timer;
        private readonly Func<NoteDocument> snapshot;
        private readonly StorageService storage;
        private readonly Action<Exception> failed;
        private long revision;
        private bool dirty;
        private Task pending = Completed;
        internal bool HasChanges { get { return dirty || IsWriting; } }
        internal bool IsWriting { get { return !pending.IsCompleted; } }

        // INIT: debounce dispatcher snapshots for the notes writer.
        public AutosaveService(StorageService storage, Func<NoteDocument> snapshot, Action<Exception> failed, int delay = 500)
        {
            this.storage = storage;
            this.snapshot = snapshot;
            this.failed = failed;
            timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(delay)
            };
            timer.Tick += Tick;
        }

        // SAVE: coalesce UI edits.
        public void Request()
        {
            dirty = true;
            revision++;
            timer.Stop();
            timer.Start();
        }

        // SAVE: flush latest snapshot.
        private async void Tick(object sender, EventArgs e)
        {
            timer.Stop();
            if (IsWriting) return;
            try
            {
                await FlushAsync();
            }
            catch (Exception error)
            {
                failed(error);
            }
        }

        // SAVE: share the in-flight writer and drain any due changes.
        public Task FlushAsync()
        {
            timer.Stop();
            if (IsWriting) return pending;
            if (!dirty) return Completed;
            pending = SaveAsync();
            return pending;
        }

        // SAVE: capture one snapshot at a time and keep changes after a failure.
        private async Task SaveAsync()
        {
            try
            {
                while (dirty && !timer.IsEnabled)
                {
                    var captured = revision;
                    var data = snapshot();
                    dirty = false;
                    await storage.SaveNotesAsync(data, captured);
                }
            }
            catch
            {
                dirty = true;
                throw;
            }
        }

        // REC: discard pre-restore dirty state.
        public void ResetAfterRestore()
        {
            revision++;
            dirty = false;
            timer.Stop();
        }

        // REV: monotonic storage order.
        public long NextRevision()
        {
            return ++revision;
        }

        // FREE: release owned resources.
        public void Dispose()
        {
            timer.Stop();
            timer.Tick -= Tick;
        }
    }
}
