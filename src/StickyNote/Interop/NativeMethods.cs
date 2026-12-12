using System;
using System.Runtime.InteropServices;

namespace StickyNote.Interop
{
    internal static class NativeMethods
    {
        internal const uint SwpNoSize = 1, SwpNoMove = 2, SwpNoZOrder = 4, SwpNoActivate = 0x10;
        internal const int WmWindowPosChanging = 0x46;
        internal const uint EventSystemForeground = 3, GwHwndPrevious = 3;
        internal const int SwShowWithoutActivation = 8;
        internal static readonly IntPtr NoTopmost = new IntPtr(-2);
        // IPC: identify the process that owns the connected pipe.
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint process);

        // IPC: transfer foreground permission to the active instance.
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool AllowSetForegroundWindow(uint process);

        // ENUM: stop after finding the desktop icon host.
        internal delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);

        // HWND: find a child window by its class.
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string title);

        // ENUM: find Explorer's top-level icon host.
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

        // HWND: check that the window handle still exists.
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool IsWindow(IntPtr window);

        // QA: inspect native visibility after mode transitions.
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool IsWindowVisible(IntPtr window);

        // QA: verify the native parent across mode changes.
        [DllImport("user32.dll")]
        internal static extern IntPtr GetParent(IntPtr window);

        // Z: change the note's stacking order.
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int cx, int cy, uint flags);

        // PID: identify the process that owns a window.
        [DllImport("user32.dll")]
        internal static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

        // MSG: register the Shell recreation broadcast.
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern uint RegisterWindowMessage(string message);

        // HWND: find the current desktop Shell window.
        [DllImport("user32.dll")]
        internal static extern IntPtr GetShellWindow();

        // Z: find a neighbor in native stacking order.
        [DllImport("user32.dll")]
        internal static extern IntPtr GetWindow(IntPtr window, uint command);

        // HWND: restore visibility in the current size and position.
        [DllImport("user32.dll")]
        internal static extern bool ShowWindow(IntPtr window, int command);

        // EVT: receive foreground changes while the hook is alive.
        internal delegate void WinEventProc(IntPtr hook, uint eventId, IntPtr window, int objectId, int childId, uint thread, uint time);

        // EVT: register a callback for foreground changes.
        [DllImport("user32.dll", SetLastError = true)]
        internal static extern IntPtr SetWinEventHook(uint minimum, uint maximum, IntPtr module, WinEventProc callback, uint process, uint thread, uint flags);

        // FREE: stop receiving foreground changes.
        [DllImport("user32.dll")]
        internal static extern bool UnhookWinEvent(IntPtr hook);

        [StructLayout(LayoutKind.Sequential)]
        internal struct WindowPos
        {
            public IntPtr hwnd, insertAfter;
            public int x, y, cx, cy;
            public uint flags;
        }
    }
}
