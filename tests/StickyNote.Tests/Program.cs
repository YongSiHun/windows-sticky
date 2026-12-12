using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using StickyNote.Models;
using StickyNote.Data;
using StickyNote.Services;
using StickyNote.Utilities;

[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]

namespace StickyNote.Tests
{
    internal static class Program
    {
        private static int failures, passed;
        private static string root;
        // QA: run independent regression cases.
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--signal-instance") return SignalInstance(args[1]);
            if (args.Length == 2 && args[0] == "--exit-server") return ExitServer(args[1]);
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            root = Path.Combine(Environment.CurrentDirectory, "TestResults", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            Run("UTF-8 JSON round trip and UTC", JsonRoundTrip);
            Run("schema migration boundary rejects unknown and missing versions", SchemaBoundary);
            Run("invalid settings and note fields rejected", InvalidFields);
            Run("bounded backup reads support Unicode BOMs and reject invalid data", BoundedBackupReads);
            Run("atomic save retains previous-good data", AtomicSave);
            Run("failed replace leaves original intact", FailedReplace);
            Run("corruption recovers backup and archives original", CorruptionRecovery);
            Run("unrecoverable and future schemas block writes", BlockedRecovery);
            Run("concurrent revisions cannot overwrite latest snapshot", ConcurrentRevisions);
            Run("backup export import validation and restore transaction", BackupRestore);
            Run("interrupted restore journal replay", JournalReplay);
            Run("offscreen and negative monitor geometry", MonitorGeometry);
            Run("debounce coalesces edits and flush uses latest", Debounce);
            Run("an in-flight autosave coalesces notes without replacing settings", AutosaveInFlight);
            Run("a failed settings write leaves the active defaults intact", FailedSettingsWrite);
            Run("note create edit duplicate hide show and delete", NoteOperations);
            Run("reloading notes releases old edit subscriptions", ReloadSubscriptions);
            Run("localized resources embedded", Localization);
            Run("native mode transitions preserve visibility opacity and parent", NativeTransitions);
            Run("single instance IPC activates first instance", InstanceActivation);
            Run("single instance IPC acknowledges activation before success", InstanceAcknowledgment);
            Run("single instance IPC survives a timed-out client", InstanceTimeoutRecovery);
            Run("single instance IPC accepts repeated child processes", InstanceProcesses);
            Run("uninstall requests normal exit and waits for the process", UninstallExit);
            Run("restore archives corrupt bytes exactly", RestoreCorruptBytes);
            Run("snapshots are detached and dispatcher-affine", DetachedSnapshots);
            Run("installer startup choice overrides old settings once and later opt-out survives", StartupDefaults);
            Run("Desktop defaults preserve saved display modes", DisplayModeDefaults);
            Run("inline title and note sliders update model", NoteControls);
            Run("maximized note restores at cursor and remains resizable", RestoreNoteBounds);
            Run("RGB picker updates preview and selected color", ColorControls);
            Run("font selection persists and old documents retain defaults", FontControls);
            Run("version checks reject malformed responses", VersionChecks);
            Run("settings expose color buttons sliders and version without language picker", SettingsControls);
            Run("launch behavior opens existing notes and handles a deliberately empty collection", LaunchBehavior);
            Console.WriteLine("Passed: " + passed + ", Failed: " + failures);
            return failures == 0 ? 0 : 1;
        }

        // QA: UTF-8 JSON round trip and UTC.
        private static void JsonRoundTrip()
        {
            var data = Data("한글\nsecond line");
            var copy = StorageService.ReadBackup(Json.Write(data));
            Equal(data.notes.notes[0].content, copy.notes.notes[0].content);
            Equal(data.notes.notes[0].id, copy.notes.notes[0].id);
        }

        // QA: schema migration boundary rejects unknown and missing versions.
        private static void SchemaBoundary()
        {
            Throws(() => Json.Read<NoteDocument>("{\"schemaVersion\":2,\"notes\":[]}"));
            Throws(() => Json.Read<NoteDocument>("{\"schemaVersion\":2147483648,\"notes\":[]}"));
            Throws(() => Json.Read<NoteDocument>("{\"notes\":[]}"));
            Throws(() => Json.Read<NoteDocument>("{\"schemaVersion\":1,\"notes\":[{}]}"));
            var serialized = Json.Write(new Settings());
            Throws(() => Json.Read<Settings>(serialized.Replace("\"startWithWindows\":true", "\"startWithWindows\":\"true\"")));
            Validation.Notes(Json.Read<NoteDocument>("{\"schemaVersion\":1,\"notes\":[]}"));
        }

        // QA: invalid settings and note fields rejected.
        private static void InvalidFields()
        {
            Throws(() => Validation.Settings(new Settings
            {
                opacity = double.NaN
            }));
            Throws(() => Validation.Settings(new Settings
            {
                backgroundColor = "red"
            }));
            Throws(() => Validation.Settings(new Settings
            {
                displayMode = "invalid"
            }));
            var data = Data("x");
            var duplicate = data.notes.notes[0].Clone();
            duplicate.id = Guid.Parse(duplicate.id).ToString("B");
            data.notes.notes.Add(duplicate);
            Throws(() => Validation.Notes(data.notes));
            data = Data("x");
            data.notes.notes[0].width = -1;
            Throws(() => Validation.Notes(data.notes));
        }

        // QA: bound bytes before decoding a backup and demand valid UTF-8.
        private static void BoundedBackupReads()
        {
            using (var storage = Store("backup-bounds"))
            {
                var backups = new BackupService(storage);
                var path = Path.Combine(storage.Root, "import.json");
                File.WriteAllText(path, Json.Write(Data("한글")), new System.Text.UTF8Encoding(true));
                Equal("한글", backups.Import(path).notes.notes[0].content);
                File.WriteAllText(path, Json.Write(Data("한글")), System.Text.Encoding.Unicode);
                Equal("한글", backups.Import(path).notes.notes[0].content);

                var text = Json.Write(Data("marker"));
                var bytes = System.Text.Encoding.UTF8.GetBytes(text);
                var offset = System.Text.Encoding.UTF8.GetByteCount(text.Substring(0, text.IndexOf("marker", StringComparison.Ordinal)));
                bytes[offset] = 0xff;
                File.WriteAllBytes(path, bytes);
                Throws(() => backups.Import(path));

                using (var file = File.OpenWrite(path))
                {
                    file.SetLength(97 * 1024 * 1024L);
                }
                try
                {
                    Throws(() => backups.Import(path));
                }
                finally
                {
                    File.Delete(path);
                }
            }
        }

        // QA: atomic save retains previous-good data.
        private static void AtomicSave()
        {
            using (var s = Store("atomic"))
            {
                s.SaveAsync(Data("old"), 1).Wait();
                s.SaveAsync(Data("new"), 2).Wait();
                Equal("new", s.Load().notes.notes[0].content);
                Equal("old", Json.Read<NoteDocument>(File.ReadAllText(Path.Combine(s.Root, "notes.json.bak"))).notes[0].content);
                Equal(0, Directory.GetFiles(s.Root, "*.tmp").Length);
            }
        }

        // QA: failed replace leaves original intact.
        private static void FailedReplace()
        {
            using (var s = Store("locked"))
            {
                s.SaveAsync(Data("safe"), 1).Wait();
                var path = Path.Combine(s.Root, "notes.json");
                using (var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) Throws(() => s.SaveAsync(Data("lost"), 2).Wait());
                Equal("safe", s.Load().notes.notes[0].content);
                Equal(0, Directory.GetFiles(s.Root, "*.tmp").Length);
            }
        }

        // QA: corruption recovers backup and archives original.
        private static void CorruptionRecovery()
        {
            using (var s = Store("corrupt"))
            {
                s.SaveAsync(Data("previous"), 1).Wait();
                s.SaveAsync(Data("latest"), 2).Wait();
                File.WriteAllText(Path.Combine(s.Root, "notes.json"), "broken");
                Equal("previous", s.Load().notes.notes[0].content);
                Equal(true, s.Recovered);
                Equal(false, s.RecoveryBlocked);
                Equal(1, Directory.GetFiles(s.Root, "*.corrupt-*").Length);
                Equal("previous", Json.Read<NoteDocument>(File.ReadAllText(Path.Combine(s.Root, "notes.json.bak"))).notes[0].content);
            }
        }

        // QA: unrecoverable and future schemas block writes.
        private static void BlockedRecovery()
        {
            using (var s = Store("blocked"))
            {
                var path = Path.Combine(s.Root, "notes.json");
                File.WriteAllText(path, "broken");
                s.Load();
                Equal(true, s.RecoveryBlocked);
                Throws(() => s.SaveAsync(Data("overwrite"), 1).Wait());
                Equal("broken", File.ReadAllText(path));
            }
            using (var s = Store("future"))
            {
                s.SaveAsync(Data("old"), 1).Wait();
                s.SaveAsync(Data("old2"), 2).Wait();
                File.WriteAllText(Path.Combine(s.Root, "notes.json"), "{\"schemaVersion\":99,\"notes\":[]}");
                s.Load();
                Equal(true, s.RecoveryBlocked);
            }
        }

        // QA: concurrent revisions cannot overwrite latest snapshot.
        private static void ConcurrentRevisions()
        {
            using (var s = Store("concurrent"))
            {
                var tasks = Enumerable.Range(1, 40).Reverse().Select(i => s.SaveAsync(Data(i.ToString()), i)).ToArray();
                Task.WaitAll(tasks);
                Equal("40", s.Load().notes.notes[0].content);
            }
        }

        // QA: backup export import validation and restore transaction.
        private static void BackupRestore()
        {
            using (var s = Store("restore"))
            {
                var old = Data("before");
                s.SaveAsync(old, 1).Wait();
                var backups = new BackupService(s);
                var path = Path.Combine(s.Root, "export.json");
                backups.Export(path, Data("after"));
                s.RestoreAsync(backups.Import(path), old, 2).Wait();
                Equal("after", s.Load().notes.notes[0].content);
                Equal(1, Directory.GetFiles(Path.Combine(s.Root, "backups"), "*.json").Length);
                File.WriteAllText(path, "bad");
                Throws(() => backups.Import(path));
                Equal("after", s.Load().notes.notes[0].content);
                Throws(() => backups.Export(Path.Combine(s.Root, "notes.json"), old));
                Throws(() => backups.Export(Path.Combine(s.Root, "notes.json.before-restore-example"), old));
                var fixedTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                backups = new BackupService(s, () => fixedTime);
                backups.AutomaticBackup(old);
                backups.AutomaticBackup(old);
                Equal(3, Directory.GetFiles(Path.Combine(s.Root, "backups"), "*.json").Length);
                for (int i = 0; i < 13; i++) backups.AutomaticBackup(old);
                Equal(10, Directory.GetFiles(Path.Combine(s.Root, "backups"), "*.json").Length);
            }
        }

        // QA: interrupted restore journal replay.
        private static void JournalReplay()
        {
            using (var s = Store("journal"))
            {
                s.SaveAsync(Data("old"), 1).Wait();
                var restored = Data("replayed");
                AtomicFile.Write(Path.Combine(s.Root, "notes.json"), Json.Write(restored.notes));
                AtomicFile.Write(Path.Combine(s.Root, "restore.pending.json"), Json.Write(restored));
                Equal("replayed", s.Load().notes.notes[0].content);
                Equal("old", Json.ReadFile<NoteDocument>(Path.Combine(s.Root, "notes.json.bak")).notes[0].content);
                Equal(false, File.Exists(Path.Combine(s.Root, "restore.pending.json")));
            }
        }

        // QA: offscreen and negative monitor geometry.
        private static void MonitorGeometry()
        {
            var screens = new[] { new Rect(-1920, 0, 1920, 1040), new Rect(0, 0, 1920, 1040) };
            Equal(new Rect(-1800, 100, 250, 300), ScreenService.Clamp(new Rect(-1800, 100, 250, 300), screens));
            var result = ScreenService.Clamp(new Rect(9000, -5000, 500, 400), screens);
            Equal(true, screens.Any(r => r.Contains(result)));
            result = ScreenService.Clamp(new Rect(100, 100, 9000, 9000), screens);
            Equal(true, screens.Any(r => r.Contains(result)));
        }

        // QA: debounce coalesces edits and flush uses latest.
        private static void Debounce()
        {
            using (var s = Store("debounce"))
            {
                int snapshots = 0;
                var data = Data("first");
                Exception failure = null;
                using (var autosave = new AutosaveService(s, () =>
                {
                    snapshots++;
                    return new NoteDocument { notes = data.notes.notes.Select(note => note.Clone()).ToList() };
                }, e => failure = e, 80))
                {
                    for (int i = 0; i < 20; i++)
                    {
                        data.notes.notes[0].content = i.ToString();
                        autosave.Request();
                    }
                    Pump(350);
                    Equal(1, snapshots);
                    Equal(null, failure);
                    Equal("19", s.Load().notes.notes[0].content);
                    data.notes.notes[0].content = "flush";
                    autosave.Request();
                    var task = autosave.FlushAsync();
                    Await(task);
                    Equal("flush", s.Load().notes.notes[0].content);
                }
            }
        }

        // QA: reuse the pending autosave and avoid touching the settings files.
        private static void AutosaveInFlight()
        {
            using (var storage = Store("autosave-in-flight"))
            {
                var initial = Data("initial");
                initial.settings.fontSize = 22;
                storage.SaveAsync(initial, 0).Wait();
                using (var service = new NoteService(initial.settings, () => { }))
                using (var autosave = new AutosaveService(storage, service.SnapshotNotes, error => { throw error; }))
                {
                    service.Load(initial.notes.notes);
                    service.Notes[0].content = "first";
                    autosave.Request();
                    var first = autosave.FlushAsync();
                    service.Notes[0].content = "latest";
                    autosave.Request();
                    Equal(first, autosave.FlushAsync());
                    Await(first);
                    var loaded = storage.Load();
                    Equal("latest", loaded.notes.notes.Single().content);
                    Equal(22d, loaded.settings.fontSize);
                    Equal(false, File.Exists(Path.Combine(storage.Root, "settings.json.bak")));
                }
            }
        }

        // QA: publish new defaults only after their durable replacement succeeds.
        private static void FailedSettingsWrite()
        {
            using (var storage = Store("settings-write-failure"))
            {
                storage.SaveAsync(Data("existing"), 1).Wait();
                var log = new LogService(storage.Root);
                using (var session = new NoteApplicationService(storage, log, error => { throw error; }))
                using (var locked = new FileStream(Path.Combine(storage.Root, "settings.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var draft = session.Notes.Settings.Clone();
                    draft.fontSize = 25;
                    Throws(() => Await(session.SaveSettingsAsync(draft)));
                    Equal(14d, session.Notes.Settings.fontSize);
                    Equal(14d, Json.ReadFile<Settings>(Path.Combine(storage.Root, "settings.json")).fontSize);
                }
            }
        }

        // QA: note create edit duplicate hide show and delete.
        private static void NoteOperations()
        {
            int changes = 0;
            var log = new LogService(Path.Combine(root, "ui"));
            using (var service = new NoteService(new Settings
            {
                displayMode = "normal"
            }, () => changes++))
            using (var windows = new StickyNote.Views.NoteWindows(service, log, () => { }))
            {
                var n = service.Create();
                n.content = "searchable";
                var copy = service.Create(n);
                Equal(false, n.id == copy.id);
                Equal(n.content, copy.content);
                int activations = 0;
                service.ShowRequested += (shown, activate) => { if (activate) activations++; };
                service.ShowAll();
                Equal(1, activations);
                service.Hide(n);
                Equal(false, n.isVisible);
                service.Show(n);
                Equal(true, n.isVisible);
                service.Delete(copy);
                Equal(1, service.Notes.Count);
                Equal(true, changes > 4);
            }
        }

        // QA: detach old notes and subscribe to replacements once.
        private static void ReloadSubscriptions()
        {
            int changes = 0;
            using (var service = new NoteService(new Settings(), () => changes++))
            {
                var original = new Note { isVisible = false };
                var replacement = new Note { isVisible = false };
                service.Load(new[] { original });
                Equal(0, changes);
                original.content = "first edit";
                Equal(1, changes);
                service.Load(new[] { replacement });
                Equal(1, changes);
                original.content = "detached edit";
                Equal(1, changes);
                replacement.content = "tracked edit";
                Equal(2, changes);
                Equal(replacement, service.Notes.Single());
            }
        }

        // QA: localized resources embedded.
        private static void Localization()
        {
            Loc.Culture = System.Globalization.CultureInfo.GetCultureInfo("en");
            Equal("New note", Loc.Get("NewNote"));
            Loc.Culture = System.Globalization.CultureInfo.GetCultureInfo("ko");
            Equal("새 메모", Loc.Get("NewNote"));
        }

        // QA: native mode transitions preserve visibility opacity and parent.
        private static void NativeTransitions()
        {
            var log = new LogService(Path.Combine(root, "modes"));
            using (var service = new NoteService(new Settings(), () => { }))
            {
                var note = new Note
                {
                    displayMode = "normal"
                };
                var window = new StickyNote.Views.NoteWindow(note, service, log);
                try
                {
                    window.Show();
                    Pump(30);
                    var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
                    var parent = StickyNote.Interop.NativeMethods.GetParent(handle);
                    note.opacity = .7;
                    note.displayMode = "topmost";
                    Equal(true, window.Topmost);
                    Equal(true, StickyNote.Interop.NativeMethods.IsWindowVisible(handle));
                    note.displayMode = "desktop";
                    Equal("desktop", note.displayMode);
                    Equal(parent, StickyNote.Interop.NativeMethods.GetParent(handle));
                    note.displayMode = "normal";
                    Equal(false, window.Topmost);
                    Equal(.7, window.Opacity);
                    Equal(true, StickyNote.Interop.NativeMethods.IsWindowVisible(handle));
                }
                finally
                {
                    window.Destroy();
                }
            }
        }

        // QA: single instance IPC activates first instance.
        private static void InstanceActivation()
        {
            var scope = Guid.NewGuid().ToString("N");
            using (var first = new SingleInstanceService(scope))
            {
                Equal(true, first.IsFirst);
                using (var activated = new ManualResetEvent(false))
                {
                    first.Listen(() => activated.Set(), new LogService(Path.Combine(root, "ipc")));
                    using (var second = new SingleInstanceService(scope))
                    {
                        Equal(false, second.IsFirst);
                        Equal(true, second.Signal());
                        Equal(true, activated.WaitOne(3000));
                    }
                }
            }
        }

        // QA: success must wait for the callback, even when it is delayed.
        private static void InstanceAcknowledgment()
        {
            var scope = Guid.NewGuid().ToString("N");
            using (var entered = new ManualResetEvent(false))
            using (var release = new ManualResetEvent(false))
            using (var first = new SingleInstanceService(scope))
            using (var second = new SingleInstanceService(scope))
            {
                first.Listen(() =>
                {
                    entered.Set();
                    release.WaitOne(5000);
                }, new LogService(Path.Combine(root, "ipc-ack")));
                var signal = Task.Run(() => second.Signal());
                try
                {
                    Equal(true, entered.WaitOne(3000));
                    Equal(false, signal.IsCompleted);
                }
                finally
                {
                    release.Set();
                    signal.Wait(5000);
                }
                Equal(true, signal.Result);
            }
        }

        // QA: exercise the real process boundary and listener re-arming.
        private static void InstanceProcesses()
        {
            var scope = Guid.NewGuid().ToString("N");
            using (var first = new SingleInstanceService(scope))
            {
                int activations = 0;
                first.Listen(() => Interlocked.Increment(ref activations), new LogService(Path.Combine(root, "ipc-process")));
                for (int i = 1; i <= 10; i++)
                {
                    RunSignalProcess(scope);
                    Equal(i, Interlocked.CompareExchange(ref activations, 0, 0));
                }
            }
        }

        // QA: a client that leaves before acknowledgment cannot disable IPC.
        private static void InstanceTimeoutRecovery()
        {
            var scope = Guid.NewGuid().ToString("N");
            using (var entered = new ManualResetEvent(false))
            using (var release = new ManualResetEvent(false))
            using (var first = new SingleInstanceService(scope))
            using (var second = new SingleInstanceService(scope))
            {
                first.Listen(() =>
                {
                    entered.Set();
                    release.WaitOne(10000);
                }, new LogService(Path.Combine(root, "ipc-timeout")));
                var signal = Task.Run(() => second.Signal());
                try
                {
                    Equal(true, entered.WaitOne(3000));
                    Equal(true, signal.Wait(5000));
                    Equal(false, signal.Result);
                }
                finally
                {
                    release.Set();
                    signal.Wait(5000);
                }
                Equal(true, second.Signal());
            }
        }

        // QA: only the isolated test child can be terminated on timeout.
        private static void RunSignalProcess(string scope)
        {
            var start = new System.Diagnostics.ProcessStartInfo(typeof(Program).Assembly.Location, "--signal-instance " + scope);
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            using (var child = System.Diagnostics.Process.Start(start))
            {
                if (!child.WaitForExit(10000))
                {
                    child.Kill();
                    child.WaitForExit();
                    throw new TimeoutException("IPC test child did not exit.");
                }
                Equal(0, child.ExitCode);
            }
        }

        // QA: simulate a final save before the isolated process exits.
        private static int ExitServer(string scope)
        {
            using (var instance = new SingleInstanceService(scope))
            using (var requested = new ManualResetEvent(false))
            using (var ready = System.Threading.EventWaitHandle.OpenExisting(@"Local\" + scope))
            {
                instance.Listen(() => { }, new LogService(Path.Combine(Environment.CurrentDirectory, "TestResults", scope)), () => requested.Set());
                ready.Set();
                if (!requested.WaitOne(10000)) return 2;
                Thread.Sleep(150);
                // Simulate final save before releasing process resources.
            }
            return 0;
        }

        // QA: check that uninstall waits for graceful shutdown.
        private static void UninstallExit()
        {
            var scope = Guid.NewGuid().ToString("N");
            using (var idle = new SingleInstanceService(scope)) Equal(true, idle.RequestExit());
            using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\" + scope))
            {
                var start = new System.Diagnostics.ProcessStartInfo(typeof(Program).Assembly.Location, "--exit-server " + scope);
                start.UseShellExecute = false;
                start.CreateNoWindow = true;
                using (var child = System.Diagnostics.Process.Start(start))
                {
                    try
                    {
                        Equal(true, ready.WaitOne(5000));
                        using (var client = new SingleInstanceService(scope))
                        {
                            Equal(false, client.IsFirst);
                            Equal(true, client.RequestExit());
                        }
                        Equal(true, child.HasExited);
                        Equal(0, child.ExitCode);
                    }
                    finally
                    {
                        if (!child.HasExited)
                        {
                            child.Kill();
                            child.WaitForExit();
                        }
                    }
                }
            }
        }

        // QA: secondary process uses the same user/session-scoped IPC path.
        private static int SignalInstance(string scope)
        {
            using (var second = new SingleInstanceService(scope))
            {
                if (second.IsFirst) return 2;
                return second.Signal() ? 0 : 3;
            }
        }

        // QA: restore must not transcode corrupt originals.
        private static void RestoreCorruptBytes()
        {
            using (var storage = Store("binary-corruption"))
            {
                storage.SaveAsync(Data("previous good"), 0).Wait();
                storage.SaveAsync(Data("current good"), 1).Wait();
                var path = Path.Combine(storage.Root, "notes.json");
                var corrupt = new byte[]
                {
                    0xff, 0xfe, 0x00, 0xd8, 0x81
                };
                File.WriteAllBytes(path, corrupt);
                storage.RestoreAsync(Data("restored"), Data("current"), 2).Wait();
                var archived = Directory.GetFiles(storage.Root, "notes.json.before-restore-*").Single();
                Equal(true, corrupt.SequenceEqual(File.ReadAllBytes(archived)));
                Equal("previous good", Json.ReadFile<NoteDocument>(path + ".bak").notes[0].content);
                Equal("restored", storage.Load().notes.notes[0].content);
            }
        }

        // QA: clones retain data without sharing events or UI state.
        private static void DetachedSnapshots()
        {
            int changes = 0;
            using (var service = new NoteService(new Settings(), () => changes++))
            {
                var note = new Note
                {
                    content = "source",
                    isVisible = false,
                    monitorDeviceName = "monitor"
                };
                service.Load(new[] { note });
                var snapshot = service.Snapshot();
                var copy = snapshot.notes.notes.Single();
                Equal(Json.Write(note), Json.Write(copy));
                copy.content = "copy";
                snapshot.settings.fontSize = 24;
                Equal("source", note.content);
                Equal(14d, service.Settings.fontSize);
                Equal(0, changes);
                Throws(() => Task.Run(() => service.Snapshot()).GetAwaiter().GetResult());
            }
        }

        // QA: new defaults must not overwrite a persisted opt-out.
        private static void StartupDefaults()
        {
            Equal(true, new Settings().startWithWindows);
            var optedOut = Json.Read<Settings>(Json.Write(new Settings
            {
                startWithWindows = false
            }));
            Equal(false, optedOut.startWithWindows);
            NoteApplicationService.ApplyInstallationStartup(optedOut, true);
            Equal(true, Json.Read<Settings>(Json.Write(optedOut)).startWithWindows);
            NoteApplicationService.ApplyInstallationStartup(optedOut, false);
            Equal(false, optedOut.startWithWindows);
            NoteApplicationService.ApplyInstallationStartup(optedOut, null);
            Equal(false, optedOut.startWithWindows);
            var previous = Loc.Culture;
            try
            {
                Loc.Culture = System.Globalization.CultureInfo.GetCultureInfo("ko-KR");
                Equal("새 메모", Loc.Get("NewNote"));
                Equal("일반 창", Loc.Get("normal"));
                Equal("바탕화면에 고정", Loc.Get("desktop"));
                Loc.Culture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
                Equal("New note", Loc.Get("NewNote"));
                Loc.Culture = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
                Equal("New note", Loc.Get("NewNote"));
            }
            finally
            {
                Loc.Culture = previous;
            }
        }

        // QA: verify default and persisted display modes after round trips.
        private static void DisplayModeDefaults()
        {
            Equal("desktop", new Settings().displayMode);
            Equal("desktop", new Note().displayMode);
            var data = Data("mode");
            data.settings.displayMode = "normal";
            data.notes.notes[0].displayMode = "topmost";
            var saved = StorageService.ReadBackup(Json.Write(data));
            Equal("normal", saved.settings.displayMode);
            Equal("topmost", saved.notes.notes[0].displayMode);
            saved.settings.normalModeDefaultApplied = true;
            saved.settings.displayMode = "topmost";
            saved.notes.notes[0].displayMode = "desktop";
            saved = StorageService.ReadBackup(Json.Write(saved));
            Equal(true, saved.settings.normalModeDefaultApplied);
            Equal("topmost", saved.settings.displayMode);
            Equal("desktop", saved.notes.notes[0].displayMode);
        }

        // QA: maximize, restore through the visible button, then resize again.
        private static void RestoreNoteBounds()
        {
            var log = new LogService(Path.Combine(root, "restore-bounds"));
            using (var service = new NoteService(new Settings
            {
                displayMode = "normal"
            }, () => { }))
            {
                var note = new Note
                {
                    displayMode = "normal",
                    width = 340,
                    height = 380
                };
                var window = new StickyNote.Views.NoteWindow(note, service, log);
                try
                {
                    window.Show();
                    Pump(30);
                    var original = new Rect(note.x, note.y, note.width, note.height);
                    var button = (System.Windows.Controls.Button)window.FindName("RestoreButton");
                    Equal(Visibility.Collapsed, button.Visibility);
                    window.WindowState = WindowState.Maximized;
                    Pump(30);
                    Equal(Visibility.Visible, button.Visibility);
                    window.Reposition(ScreenService.WorkAreas(window));
                    Pump(30);
                    Equal(original, new Rect(note.x, note.y, note.width, note.height));
                    button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    Pump(30);
                    Equal(WindowState.Normal, window.WindowState);
                    Equal(Visibility.Collapsed, button.Visibility);
                    AssertRestoredAtCursor(window);
                    Equal(original.Size, new Size(window.Width, window.Height));
                    Equal(new Rect(window.Left, window.Top, window.Width, window.Height),
                        new Rect(note.x, note.y, note.width, note.height));
                    window.Width = 360;
                    window.Height = 400;
                    Pump(30);
                    Equal(360d, note.width);
                    Equal(400d, note.height);
                    window.WindowState = WindowState.Maximized;
                    Pump(30);
                    window.GetOptionsMenu().Items.OfType<System.Windows.Controls.MenuItem>()
                    .Single(item => Equals(item.Header, Loc.Get("RestoreSize")))
                    .RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
                    Pump(30);
                    Equal(WindowState.Normal, window.WindowState);
                    AssertRestoredAtCursor(window);
                    window.WindowState = WindowState.Maximized;
                    Pump(30);
                    var editor = (System.Windows.Controls.TextBox)window.FindName("Editor");
                    editor.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                    PresentationSource.FromVisual(window), 0, System.Windows.Input.Key.Escape)
                    {
                        RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent
                    });
                    Pump(30);
                    Equal(WindowState.Normal, window.WindowState);
                    AssertRestoredAtCursor(window);
                    Equal(360d, note.width);
                    Equal(400d, note.height);
                    Equal("normal", note.displayMode);
                }
                finally
                {
                    window.Destroy();
                }
            }
        }

        // QA: cursor stays over the restored title unless a work-area edge prevents it.
        private static void AssertRestoredAtCursor(Window window)
        {
            var cursor = System.Windows.Forms.Cursor.Position;
            var local = window.PointFromScreen(new Point(cursor.X, cursor.Y));
            var area = System.Windows.Forms.Screen.FromPoint(cursor).WorkingArea;
            var title = (System.Windows.Controls.Grid)window.FindName("TitleBar");
            var topLeft = window.PointToScreen(new Point(0, 0));
            var bottomRight = window.PointToScreen(new Point(window.ActualWidth, window.ActualHeight));
            Equal(true, topLeft.X >= area.Left - 1 && topLeft.Y >= area.Top - 1);
            Equal(true, bottomRight.X <= area.Right + 1 && bottomRight.Y <= area.Bottom + 1);
            AssertRestoredCursorHorizontal(cursor.X, local.X, window.ActualWidth, area);
            AssertRestoredCursorVertical(cursor.Y, local.Y, title.ActualHeight, bottomRight.Y, area);
        }

        // QA: check the pointer's horizontal position after restore.
        private static void AssertRestoredCursorHorizontal(double cursorX, double localX, double width,
            System.Drawing.Rectangle area)
        {
            if (cursorX >= area.Left && cursorX <= area.Right)
                Equal(true, localX >= -1 && localX <= width + 1);
        }

        // QA: check the pointer's vertical position after restore.
        private static void AssertRestoredCursorVertical(double cursorY, double localY, double titleHeight,
            double bottom, System.Drawing.Rectangle area)
        {
            if (cursorY >= area.Top && bottom < area.Bottom - 1)
                Equal(true, localY >= -1 && localY <= titleHeight + 1);
        }

        // QA: inline controls bind both ways and survive snapshot capture.
        private static void NoteControls()
        {
            using (var service = new NoteService(new Settings
            {
                displayMode = "normal"
            }, () => { }))
            {
                var note = new Note
                {
                    title = "Before",
                    displayMode = "normal",
                    isVisible = false
                };
                service.Load(new[] { note });
                TestNoteWindow(service, note);
            }
        }

        // QA: interact with WPF controls, including removed status/menu labels.
        private static void TestNoteWindow(NoteService service, Note note)
        {
            var window = new StickyNote.Views.NoteWindow(note, service, new LogService(Path.Combine(root, "control-window")));
            try
            {
                var textStyle = new Style(typeof(System.Windows.Controls.TextBox));
                textStyle.Setters.Add(new Setter(System.Windows.Controls.Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
                window.Resources.Add(typeof(System.Windows.Controls.TextBox), textStyle);
                window.Show();
                Pump(30);
                var editor = (System.Windows.Controls.TextBox)window.FindName("Editor");
                var title = (System.Windows.Controls.TextBox)window.FindName("TitleBox");
                Equal(Visibility.Collapsed, title.Visibility);
                var titleDisplay = (System.Windows.Controls.TextBlock)window.FindName("TitleDisplay");
                Equal(Visibility.Visible, titleDisplay.Visibility);
                Equal(System.Windows.Input.Cursors.Arrow, ((System.Windows.Controls.Grid)window.FindName("TitleBar")).Cursor);
                window.BeginTitleEdit();
                Pump(10);
                Equal(Visibility.Visible, title.Visibility);
                Equal(Visibility.Collapsed, titleDisplay.Visibility);
                editor.Focus();
                Pump(10);
                Equal(Visibility.Collapsed, title.Visibility);
                Equal(Visibility.Visible, titleDisplay.Visibility);
                Equal(VerticalAlignment.Top, editor.VerticalContentAlignment);
                Equal(TextAlignment.Left, editor.TextAlignment);
                editor.Text = "왼쪽 위에서 입력합니다.\n두 번째 줄입니다.";
                window.BeginTitleEdit();
                title.Text = "After";
                editor.Focus();
                var opacitySlider = (System.Windows.Controls.Slider)window.FindName("OpacityGauge");
                Equal(.01, opacitySlider.TickFrequency);
                Equal(.01, opacitySlider.SmallChange);
                opacitySlider.Value = .57;
                ((System.Windows.Controls.Slider)window.FindName("FontGauge")).Value = 24;
                Pump(30);
                window.BeginTitleEdit();
                title.Text = "Cancelled";
                Equal("After", note.title);
                title.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                    PresentationSource.FromVisual(window), 0, System.Windows.Input.Key.Escape)
                {
                    RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent
                });
                Equal("After", note.title);
                Equal(.57, note.opacity);
                Equal(24d, note.fontSize);
                Equal("After", titleDisplay.Text);
                Equal(null, window.FindName("ModeStatus"));
                var menu = window.GetOptionsMenu().Items.OfType<System.Windows.Controls.MenuItem>().ToArray();
                Equal(Visibility.Collapsed, menu.Single(item => Equals(item.Header, Loc.Get("RestoreSize"))).Visibility);
                var headers = menu.Select(item => item.Header).ToArray();
                Equal(true, headers.Contains(Loc.Get("Settings")));
                Equal(false, headers.Contains(Loc.Get("Manager")));
                Equal(false, headers.Contains(Loc.Get("Hide")));
                Equal(true, headers.Contains(Loc.Get("FontFamily")));
                Equal(Loc.Get("Opacity"), ((System.Windows.Documents.Run)window.FindName("OpacityLabel")).Text);
                Equal(Loc.Get("FontSize"), ((System.Windows.Documents.Run)window.FindName("FontLabel")).Text);
                Equal(Loc.Get("Delete"), ((System.Windows.Controls.Button)window.FindName("DeleteButton")).ToolTip);
                Equal(false, window.ShowInTaskbar);
                note.fontFamily = "Arial";
                Pump(20);
                Equal("Arial", editor.FontFamily.Source);
                Equal(false, headers.Contains("Rename"));
                Equal("After", service.Snapshot().notes.notes.Single().title);
                Equal(false, editor.AcceptsTab);
                SavePreview(window, "note-preview.png");
                window.Width = window.MinWidth;
                window.Height = window.MinHeight;
                Pump(20);
                SavePreview(window, "note-compact-preview.png");
            }
            finally
            {
                window.Destroy();
            }
        }

        // QA: integer channel sliders produce the matching HEX selection.
        private static void ColorControls()
        {
            var dialog = new StickyNote.Views.ColorWindow("#123456", new Settings().backgroundColor);
            try
            {
                Equal("#123456", dialog.SelectedColor);
                dialog.RedInput.Value = 255;
                dialog.GreenInput.Value = 0;
                dialog.BlueInput.Value = 128;
                Equal("#FF0080", dialog.SelectedColor);
                dialog.HueInput.Value = 120;
                dialog.SelectAt(1, 0);
                Equal("#00FF00", dialog.SelectedColor);
                dialog.SelectAt(0, 0);
                Equal("#FFFFFF", dialog.SelectedColor);
                dialog.SelectAt(2, 2);
                Equal("#000000", dialog.SelectedColor);
                var palette = dialog.PaletteGrid;
                Equal(32, palette.Children.Count);
                var swatch = (System.Windows.Controls.Button)palette.Children[0];
                swatch.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                Equal((string)swatch.Tag, dialog.SelectedColor);
                dialog.ResetColorButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                Equal(new Settings().backgroundColor, dialog.SelectedColor);
                dialog.Show();
                Pump(30);
                SavePreview(dialog, "color-preview.png");
            }
            finally
            {
                dialog.Close();
            }
            var foreground = new StickyNote.Views.ColorWindow("#FFFFFF", new Settings().foregroundColor);
            try
            {
                foreground.ResetColorButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                Equal(new Settings().foregroundColor, foreground.SelectedColor);
            }
            finally
            {
                foreground.Close();
            }
        }

        // QA: fonts are editable, cloned, backed up and optional in existing schema 1 data.
        private static void FontControls()
        {
            var data = Data("font");
            data.notes.notes[0].fontFamily = "Arial";
            data.settings.fontFamily = "Consolas";
            var copy = StorageService.ReadBackup(Json.Write(data));
            Equal("Arial", copy.notes.notes[0].Clone().fontFamily);
            Equal("Consolas", copy.settings.fontFamily);
            var legacy = Json.Write(Data("old")).Replace("\"fontFamily\":\"Segoe UI\",", "");
            var old = StorageService.ReadBackup(legacy);
            Equal("Segoe UI", old.notes.notes[0].fontFamily);
            Equal("Segoe UI", old.settings.fontFamily);
            Equal("desktop", new Settings().displayMode);
            Equal("desktop", new Note().displayMode);
            Throws(() => Validation.Settings(new Settings
            {
                fontFamily = null
            }));
            var dialog = new StickyNote.Views.FontWindow("Segoe UI");
            try
            {
                dialog.FontChoice.SelectedItem = "Arial";
                Equal("Arial", dialog.SelectedFont);
                Equal("Arial", dialog.Preview.FontFamily.Source);
                dialog.Show();
                Pump(20);
                SavePreview(dialog, "font-preview.png");
            }
            finally
            {
                dialog.Close();
            }
            var missing = new StickyNote.Views.FontWindow("Unavailable font example");
            try
            {
                Equal("Unavailable font example", missing.SelectedFont);
                Equal(Visibility.Visible, missing.FontStatus.Visibility);
                Equal(StickyNote.Views.InstalledFonts.Resolve("Segoe UI"), missing.Preview.FontFamily);
            }
            finally
            {
                missing.Close();
            }
        }

        // QA: compare version numbers; never accept arbitrary response content.
        private static void VersionChecks()
        {
            Equal(new Version(1, 2, 3, 0), UpdateService.ParseVersion("1.2.3"));
            Equal(File.ReadAllText(Path.Combine(Environment.CurrentDirectory, "VERSION")).Trim(), UpdateService.Current.ToString(3));
            Throws(() => UpdateService.ParseVersion("<html>error</html>"));
            Throws(() => UpdateService.ParseVersion("1.2"));
            Throws(() => UpdateService.ParseVersion("1.2.3.4"));
            Throws(() => UpdateService.ParseVersion("1.2.3\n"));
            Throws(() => UpdateService.ParseVersion(null));
        }

        // QA: render isolated test windows without capturing the user's desktop.
        private static void SavePreview(Window window, string name)
        {
            var content = (FrameworkElement)window.Content;
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)content.ActualWidth, (int)content.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            var drawing = new System.Windows.Media.DrawingVisual();
            using (var context = drawing.RenderOpen())
            {
                var bounds = new Rect(0, 0, content.ActualWidth, content.ActualHeight);
                context.DrawRectangle(window.Background ?? System.Windows.Media.Brushes.White, null, bounds);
                context.DrawRectangle(new System.Windows.Media.VisualBrush(content), null, bounds);
            }
            bitmap.Render(drawing);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            var path = Path.Combine(root, name);
            using (var stream = new FileStream(path + ".tmp", FileMode.CreateNew))
            {
                encoder.Save(stream);
                stream.Flush(true);
            }
            File.Move(path + ".tmp", path);
        }

        // QA: inspect settings with an isolated data directory.
        private static void SettingsControls()
        {
            var app = new TestApplication { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            using (var storage = Store("settings-ui"))
            {
                var initial = Data("settings");
                initial.settings.normalModeDefaultApplied = true;
                initial.settings.opacity = .81;
                initial.settings.backgroundColor = "#112233";
                initial.settings.foregroundColor = "#FFFFFF";
                initial.settings.fontFamily = "Arial";
                storage.SaveAsync(initial, 0).Wait();
                using (var session = new NoteApplicationService(storage, new LogService(storage.Root), error => { throw error; }))
                {
                    CheckSettingsWindow(app, session);
                    var originalCulture = Loc.Culture;
                    try
                    {
                        Loc.Culture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
                        CheckCompactSettings(app, session);
                    }
                    finally
                    {
                        Loc.Culture = originalCulture;
                    }
                }
            }
        }

        // QA: verify settings values, factory reset and scroll access.
        private static void CheckSettingsWindow(App app, NoteApplicationService session)
        {
            var window = new StickyNote.Views.SettingsWindow(app, session);
            try
            {
                window.Show();
                Pump(30);
                Equal(false, window.ShowInTaskbar);
                Equal(true, window.Startup.IsChecked);
                Equal(null, window.FindName("LanguageChoice"));
                Equal(null, window.FindName("BackgroundChoice"));
                Equal(.01, window.OpacityInput.TickFrequency);
                Equal(.01, window.OpacityInput.SmallChange);
                window.OpacityInput.Value = .57;
                var captured = window.CaptureSettings();
                Equal(.57, captured.opacity);
                Equal(true, captured.normalModeDefaultApplied);
                Equal("desktop", captured.displayMode);
                window.Startup.IsChecked = false;
                window.FontInput.Value = 30;
                window.ModeChoice.SelectedValue = "topmost";
                window.ResetButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                captured = window.CaptureSettings();
                Equal(1d, captured.opacity);
                Equal(14d, captured.fontSize);
                Equal("desktop", captured.displayMode);
                Equal(true, captured.startWithWindows);
                Equal(true, captured.normalModeDefaultApplied);
                Equal(new Settings().backgroundColor, captured.backgroundColor);
                Equal(new Settings().foregroundColor, captured.foregroundColor);
                Equal("Segoe UI", captured.fontFamily);
                Equal(.81, session.Notes.Settings.opacity);
                Equal("#112233", session.Notes.Settings.backgroundColor);
                Equal(UpdateService.Current.ToString(3), window.VersionValue.Text);
                Pump(30);
                SavePreview(window, "settings-preview.png");
                window.SettingsScroll.ScrollToBottom();
                Pump(30);
                SavePreview(window, "settings-bottom-preview.png");
            }
            finally
            {
                window.Close();
            }
        }

        // QA: render a minimum-size settings window with all footer actions visible.
        private static void CheckCompactSettings(App app, NoteApplicationService session)
        {
            var window = new StickyNote.Views.SettingsWindow(app, session);
            try
            {
                window.Width = window.MinWidth;
                window.Height = window.MinHeight;
                window.Show();
                Pump(30);
                Equal(true, window.SettingsScroll.ScrollableHeight > 0);
                Equal(true, window.SaveButton.IsVisible);
                Equal(true, window.ResetButton.IsVisible);
                Equal(true, window.CancelButton.IsVisible);
                SavePreview(window, "settings-compact-preview.png");
            }
            finally
            {
                window.Close();
            }
        }

        // QA: keep login after a deliberately empty save distinct from the initial launch.
        private static void LaunchBehavior()
        {
            using (var storage = Store("launch-ui"))
            {
                var log = new LogService(storage.Root);
                using (var first = new NoteApplicationService(storage, log, error => { throw error; }))
                {
                    Equal(0, first.Notes.Notes.Count);
                    first.OpenOnLaunch(true, ScreenService.PlaceFirstNote);
                    var note = first.Notes.Notes.Single();
                    var area = SystemParameters.WorkArea;
                    Equal(Math.Max(area.Left, area.Right - note.width - 16), note.x);
                    Equal(area.Top + 16, note.y);
                    first.Notes.Delete(note);
                    Await(first.FlushAsync());
                }
            }
            using (var storage = Store("launch-ui"))
            using (var session = new NoteApplicationService(storage, new LogService(storage.Root), error => { throw error; }))
            {
                session.OpenOnLaunch(true, ScreenService.PlaceFirstNote);
                Equal(0, session.Notes.Notes.Count);
                session.OpenOnLaunch(false, ScreenService.PlaceFirstNote);
                var note = session.Notes.Notes.Single();
                session.Notes.Hide(note);
                session.OpenNotes();
                Equal(true, note.isVisible);
                session.Notes.Create();
                session.OpenNotes();
                Equal(2, session.Notes.Notes.Count);
                Equal(true, session.Notes.Notes.All(item => item.isVisible));
                Await(session.FlushAsync());
            }
        }

        // QA: dispatcher startup must never start real storage, tray or registry code.
        private sealed class TestApplication : App
        {
            // QA: bypass the real tray and Windows startup initialization.
            protected override void OnStartup(StartupEventArgs e)
            {
            }
        }

        // QA: isolated storage per case.
        private static StorageService Store(string name)
        {
            var path = Path.Combine(root, name);
            return new StorageService(path, new LogService(path));
        }

        // QA: valid seed document.
        private static BackupDocument Data(string text)
        {
            return new BackupDocument
            {
                notes = new NoteDocument
                {
                    notes = new System.Collections.Generic.List<Note>
                    {
                        new Note
                        {
                            title = "test",
                            content = text
                        }
                    }
                },
                settings = new Settings()
            };
        }

        // QA: assert expected value.
        private static void Equal<T>(T expected, T actual)
        {
            if (!Equals(expected, actual)) throw new Exception("Expected " + expected + ", got " + actual);
        }

        // QA: assert rejection.
        private static void Throws(Action action)
        {
            try
            {
                action();
            }
            catch
            {
                return;
            }
            throw new Exception("Expected rejection.");
        }

        // QA: report one case result.
        private static void Run(string name, Action action)
        {
            try
            {
                action();
                passed++;
                Console.WriteLine("PASS " + name);
            }
            catch (Exception e)
            {
                failures++;
                Console.WriteLine("FAIL " + name + ": " + e);
            }
        }

        // QA: bounded dispatcher-aware wait.
        private static void Await(Task task)
        {
            var until = DateTime.UtcNow.AddSeconds(10);
            while (!task.IsCompleted && DateTime.UtcNow < until) Pump(20);
            if (!task.IsCompleted) throw new TimeoutException();
            task.GetAwaiter().GetResult();
        }

        // QA: advance dispatcher timers.
        private static void Pump(int ms)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(ms)
            };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                frame.Continue = false;
            };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
    }
}
