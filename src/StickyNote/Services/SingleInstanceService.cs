using System;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;

namespace StickyNote.Services
{
    public sealed class SingleInstanceService : IDisposable
    {
        private const int HandshakeTimeout = 800;
        private const byte ActivateCommand = 1, ExitCommand = 2, Acknowledged = 1;
        private readonly Mutex mutex;
        private readonly string name;
        private readonly object sync = new object();
        private NamedPipeServerStream server;
        private bool disposed;
        public bool IsFirst { get; private set; }
        // IPC: scope the instance to the current user and session.
        public SingleInstanceService()
        : this(null)
        {
        }

        // QA: isolate test mutexes and pipes from the running application.
        internal SingleInstanceService(string scope)
        {
            var sid = CurrentUserSid();
            name = "StickyNote-" + sid.Value + "-" + System.Diagnostics.Process.GetCurrentProcess().SessionId;
            if (scope != null) name += "-" + scope;
            var security = new MutexSecurity();
            security.AddAccessRule(new MutexAccessRule(sid, MutexRights.FullControl, AccessControlType.Allow));
            bool created;
            mutex = new Mutex(true, @"Local\" + name, out created, security);
            IsFirst = created;
        }

        // ACL: read the current identity without retaining its token.
        private static SecurityIdentifier CurrentUserSid()
        {
            using (var identity = WindowsIdentity.GetCurrent())
            {
                return identity.User;
            }
        }

        // IPC: bounded activation retries.
        public bool Signal()
        {
            for (int i = 0; i < 3; i++)
            {
                if (TryActivate()) return true;
            }
            return false;
        }

        // UNINSTALL: request normal shutdown and wait until the executable is released.
        public bool RequestExit()
        {
            if (IsFirst) return true;
            try
            {
                uint process;
                if (!SendSignal(ExitCommand, out process)) return false;
                return WaitForExit(process);
            }
            catch (TimeoutException)
            {
                return false;
            }
            catch (IOException)
            {
                return false;
            }
        }

        // EXIT: wait for the acknowledged process to release the executable.
        private static bool WaitForExit(uint process)
        {
            try
            {
                using (var running = System.Diagnostics.Process.GetProcessById((int)process))
                {
                    return running.WaitForExit(30000);
                }
            }
            catch (ArgumentException)
            {
                return true;
            }
        }

        // IPC: treat transient transport failures as retryable.
        private bool TryActivate()
        {
            uint process;
            try
            {
                return SendSignal(ActivateCommand, out process);
            }
            catch (TimeoutException)
            {
                return false;
            }
            catch (IOException)
            {
                return false;
            }
        }

        // IPC: send one command and wait for acknowledgment.
        private bool SendSignal(byte command, out uint process)
        {
            using (var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous))
            {
                client.Connect(HandshakeTimeout);
                if (!StickyNote.Interop.NativeMethods.GetNamedPipeServerProcessId(client.SafePipeHandle, out process)) return false;
                if (command == ActivateCommand) StickyNote.Interop.NativeMethods.AllowSetForegroundWindow(process);
                client.WriteByte(command);
                return ReadCommand(client) == Acknowledged;
            }
        }

        // IPC: bound reads so a stalled connection cannot hold the listener.
        private static int ReadCommand(Stream stream)
        {
            var reply = new byte[1];
            var read = stream.ReadAsync(reply, 0, reply.Length);
            if (Task.WhenAny(read, Task.Delay(HandshakeTimeout)).GetAwaiter().GetResult() != read)
            {
                read.ContinueWith(task => task.Exception.Handle(error => true),
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
                return -1;
            }
            return read.GetAwaiter().GetResult() == 1 ? reply[0] : -1;
        }

        // IPC: start connection listener.
        public void Listen(Action activate, LogService log, Action exit = null)
        {
            Task.Run(() => ListenCore(activate, exit, log));
        }

        // IPC: stop cleanly after disposal or transport failure.
        private void ListenCore(Action activate, Action exit, LogService log)
        {
            try
            {
                while (Accept(activate, exit))
                {
                }
            }
            catch (Exception error)
            {
                ListenerFailed(error, log);
            }
        }

        // ACL: current user only.
        private NamedPipeServerStream CreateServer()
        {
            var security = new PipeSecurity();
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
                PipeAccessRights.FullControl, AccessControlType.Deny));
            security.AddAccessRule(new PipeAccessRule(CurrentUserSid(), PipeAccessRights.FullControl, AccessControlType.Allow));
            return new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);
        }

        // IPC: acknowledge only after the activation callback has run.
        private bool Accept(Action activate, Action exit)
        {
            NamedPipeServerStream current;
            lock (sync)
            {
                if (disposed) return false;
                current = server = CreateServer();
            }
            try
            {
                current.WaitForConnection();
                DispatchCommand(current, activate, exit);
            }
            catch (IOException)
            {
                /* A timed-out client must not stop the listener. */
            }
            finally
            {
                lock (sync)
                {
                    current.Dispose();
                    if (server == current) server = null;
                }
            }
            return true;
        }

        // IPC: acknowledge each command at its safe handoff point.
        private static void DispatchCommand(Stream current, Action activate, Action exit)
        {
            var command = ReadCommand(current);
            if (command == ExitCommand && exit != null)
            {
                // Acknowledge before shutdown can dispose the pipe.
                current.WriteByte(Acknowledged);
                exit();
                return;
            }
            if (command != ActivateCommand) return;
            activate();
            current.WriteByte(Acknowledged);
        }

        // ERR: ignore expected shutdown interruption.
        private void ListenerFailed(Exception error, LogService log)
        {
            lock (sync)
            {
                if (disposed) return;
                if (server != null) server.Dispose();
                server = null;
            }
            log.Write("ipc-listener", error);
        }

        // FREE: release owned resources.
        public void Dispose()
        {
            lock (sync)
            {
                if (disposed) return;
                disposed = true;
                if (server != null) server.Dispose();
            }
            if (IsFirst) mutex.ReleaseMutex();
            mutex.Dispose();
        }
    }
}
