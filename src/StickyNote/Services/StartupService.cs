using System;
using Microsoft.Win32;

namespace StickyNote.Services
{
    public static class StartupService
    {
        private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string InstallKey = @"Software\StickyNote";
        // SETUP: installer uses a fixed 32-bit view for either package architecture.
        internal static bool? InstallationChoice()
        {
            using (var user = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry32))
            using (var key = user.OpenSubKey(InstallKey))
            {
                var value = key == null ? null : key.GetValue("InstallStartupEnabled");
                if (value is int && ((int)value == 0 || (int)value == 1)) return (int)value == 1;
                return null;
            }
        }

        // SETUP: clear the installer choice once it has been applied.
        internal static void ClearInstallationChoice()
        {
            using (var user = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry32))
            using (var key = user.OpenSubKey(InstallKey, true))
            {
                if (key != null) key.DeleteValue("InstallStartupEnabled", false);
            }
        }

        internal static string Command
        {
            get
            {
                return "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\" --startup";
            }
        }

        // START: verify that the Run entry targets this executable.
        public static bool IsRegistered()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(Key))
            {
                return key != null && string.Equals(key.GetValue("StickyNote") as string, Command, StringComparison.OrdinalIgnoreCase);
            }
        }

        // START: register the requested login behavior.
        public static void Apply(bool enabled)
        {
            if (!enabled)
            {
                RemoveRegistration();
                return;
            }
            if (IsRegistered()) return;
            using (var key = Registry.CurrentUser.CreateSubKey(Key))
            {
                key.SetValue("StickyNote", Command, RegistryValueKind.String);
            }
            if (!IsRegistered()) throw new InvalidOperationException("Startup registration verification failed.");
        }

        // START: remove this app's entry without creating a registry key.
        private static void RemoveRegistration()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(Key, true))
            {
                if (key != null) key.DeleteValue("StickyNote", false);
            }
        }
    }
}
