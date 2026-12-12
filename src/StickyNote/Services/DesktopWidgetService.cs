using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using StickyNote.Interop;

namespace StickyNote.Services
{
    // Keep each note a top-level WPF window with its own lifetime.
    public sealed class DesktopWidgetService : IDisposable
    {
        private readonly Window window;
        private readonly LogService log;
        private readonly HwndSource source;
        private readonly IntPtr handle;
        private IntPtr shell, iconHost;
        private readonly uint taskbarCreated;
        private readonly DispatcherTimer recovery;
        private readonly NativeMethods.WinEventProc foregroundCallback;
        private IntPtr foregroundHook;
        private int retries;
        private bool ordering, disposed, foregroundQueued, refreshQueued;
        public string RequestedMode { get; private set; }
        public string ActualMode { get; private set; }

        // INIT: attach native window events after the HWND exists.
        public DesktopWidgetService(Window window, LogService log)
        {
            this.window = window;
            this.log = log;
            RequestedMode = ActualMode = "normal";
            handle = new WindowInteropHelper(window).Handle;
            source = HwndSource.FromHwnd(handle);
            taskbarCreated = NativeMethods.RegisterWindowMessage("TaskbarCreated");
            source.AddHook(Hook);
            recovery = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(2)
            };
            recovery.Tick += Recover;
            foregroundCallback = ForegroundChanged;
            window.Activated += Activated;
        }

        // SHELL: locate live desktop host.
        private bool FindShell()
        {
            shell = NativeMethods.GetShellWindow();
            iconHost = IntPtr.Zero;
            if (shell == IntPtr.Zero) return false;
            uint shellProcess;
            NativeMethods.GetWindowThreadProcessId(shell, out shellProcess);
            NativeMethods.EnumWindows((candidate, unused) => FindIconHost(candidate, shellProcess), IntPtr.Zero);
            return ShellAvailable();
        }

        // HWND: confirm the desktop and icons still exist.
        private bool ShellAvailable()
        {
            return NativeMethods.IsWindow(shell) && NativeMethods.IsWindow(iconHost);
        }

        // HWND: accept only Explorer's icon host.
        private bool FindIconHost(IntPtr candidate, uint shellProcess)
        {
            if (NativeMethods.FindWindowEx(candidate, IntPtr.Zero, "SHELLDLL_DefView", null) == IntPtr.Zero) return true;
            uint process;
            NativeMethods.GetWindowThreadProcessId(candidate, out process);
            if (process != shellProcess) return true;
            iconHost = candidate;
            return false;
        }

        // MODE: switch to a regular WPF window and lift it from desktop order.
        private void ApplyWindowMode(string mode)
        {
            var wasDesktop = ActualMode == "desktop";
            ActualMode = mode;
            StopForegroundHook();
            window.Topmost = mode == "topmost";
            if (wasDesktop && mode == "normal") MoveAfter(NativeMethods.NoTopmost);
        }

        // MODE: apply requested display mode.
        public void Apply(string requested)
        {
            RequestedMode = requested;
            recovery.Stop();
            retries = 0;
            ApplyCore();
        }

        // MODE: preserve request through fallback.
        private void ApplyCore()
        {
            try
            {
                if (RequestedMode == "desktop") ApplyDesktopMode();
                else ApplyWindowMode(RequestedMode);
            }
            catch (Exception e)
            {
                log.Write("desktop-fallback", e);
                ApplyFallback();
            }
        }

        // MODE: install desktop ordering after locating the current Shell.
        private void ApplyDesktopMode()
        {
            if (!FindShell()) throw new InvalidOperationException("Shell structure unavailable.");
            StartForegroundHook();
            window.Topmost = false;
            ActualMode = "desktop";
            Order();
        }

        // EVT: listen to foreground changes only while Desktop mode is active.
        private void StartForegroundHook()
        {
            if (foregroundHook != IntPtr.Zero) return;
            foregroundHook = NativeMethods.SetWinEventHook(NativeMethods.EventSystemForeground, NativeMethods.EventSystemForeground,
                IntPtr.Zero, foregroundCallback, 0, 0, 0);
            if (foregroundHook == IntPtr.Zero) throw new Win32Exception();
        }

        // FREE: unregister the Desktop foreground listener.
        private void StopForegroundHook()
        {
            if (foregroundHook == IntPtr.Zero) return;
            NativeMethods.UnhookWinEvent(foregroundHook);
            foregroundHook = IntPtr.Zero;
        }

        // MODE: keep the note usable after a Shell failure.
        private void ApplyFallback()
        {
            try
            {
                ApplyWindowMode("normal");
            }
            catch (Exception error)
            {
                log.Write("desktop-restore", error);
            }
        }

        // Z: maintain desktop stacking.
        private void Order()
        {
            if (ordering || ActualMode != "desktop") return;
            ordering = true;
            try
            {
                if (!ShellAvailable()) throw new InvalidOperationException();
                IntPtr previous = NativeMethods.GetWindow(iconHost, NativeMethods.GwHwndPrevious);
                if (previous != handle) MoveAfter(previous);
            }
            finally
            {
                ordering = false;
            }
        }

        // Z: change only our HWND, preserving bounds/focus.
        private void MoveAfter(IntPtr after)
        {
            const uint flags = NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpNoActivate;
            if (!NativeMethods.SetWindowPos(handle, after, 0, 0, 0, 0, flags)) throw new Win32Exception();
        }

        // Z: restore desktop order after activation.
        private void Activated(object sender, EventArgs e)
        {
            if (ActualMode != "desktop") return;
            try
            {
                Order();
            }
            catch (Exception error)
            {
                log.Write("desktop-order", error);
                ApplyCore();
            }
        }

        // EVT: queue only relevant desktop activation.
        private void ForegroundChanged(IntPtr hook, uint eventId, IntPtr foreground, int objectId, int childId, uint thread, uint time)
        {
            if (disposed || foregroundQueued || ActualMode != "desktop") return;
            if (foreground != shell && foreground != iconHost) return;
            foregroundQueued = true;
            window.Dispatcher.BeginInvoke(new Action(RestoreDesktopVisibility));
        }

        // UI: best effort after Show Desktop without focus theft.
        private void RestoreDesktopVisibility()
        {
            foregroundQueued = false;
            if (disposed || ActualMode != "desktop") return;
            try
            {
                if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
                NativeMethods.ShowWindow(handle, NativeMethods.SwShowWithoutActivation);
                Order();
            }
            catch (Exception error)
            {
                log.Write("desktop-foreground", error);
                ApplyCore();
            }
        }

        // MSG: handle Shell recovery and window ordering.
        private IntPtr Hook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == taskbarCreated && RequestedMode == "desktop")
            {
                // A bounded retry burst on Explorer's broadcast, no periodic polling.
                retries = 0;
                recovery.Stop();
                recovery.Start();
            }
            if (message == NativeMethods.WmWindowPosChanging) PreserveDesktopOrder(lParam);
            return IntPtr.Zero;
        }

        // Z: block activation from raising Desktop notes over apps.
        private void PreserveDesktopOrder(IntPtr lParam)
        {
            if (ActualMode != "desktop" || ordering) return;
            if (!ShellAvailable())
            {
                QueueRefresh();
                return;
            }
            var pos = (NativeMethods.WindowPos)Marshal.PtrToStructure(lParam, typeof(NativeMethods.WindowPos));
            pos.flags |= NativeMethods.SwpNoZOrder;
            Marshal.StructureToPtr(pos, lParam, false);
        }

        // EVT: coalesce stale Shell handles into one refresh.
        private void QueueRefresh()
        {
            if (refreshQueued) return;
            refreshQueued = true;
            window.Dispatcher.BeginInvoke(new Action(ApplyIfAlive));
        }

        // HWND: apply a queued refresh only while Desktop remains requested.
        private void ApplyIfAlive()
        {
            refreshQueued = false;
            if (!disposed && RequestedMode == "desktop") ApplyCore();
        }

        // REC: bounded Shell recovery burst.
        private void Recover(object sender, EventArgs e)
        {
            if (++retries >= 3) recovery.Stop();
            ApplyCore();
            if (ActualMode == "desktop") recovery.Stop();
        }

        // FREE: release owned resources.
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            recovery.Stop();
            recovery.Tick -= Recover;
            StopForegroundHook();
            window.Activated -= Activated;
            source.RemoveHook(Hook);
        }
    }
}
