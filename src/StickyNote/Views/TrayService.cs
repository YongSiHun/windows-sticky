using System;
using System.Drawing;
using System.Windows;
using StickyNote.Utilities;
using Forms = System.Windows.Forms;

namespace StickyNote.Views
{
    internal sealed class TrayService : IDisposable
    {
        private readonly Forms.NotifyIcon icon;
        private readonly Forms.ContextMenuStrip menu;
        private readonly Icon applicationIcon;
        private readonly Action showNotes;

        // TRAY: show the localized app commands in the notification area.
        internal TrayService(Action newNote, Action openNotes, Action settings, Action exit)
        {
            menu = new Forms.ContextMenuStrip();
            Add("NewNote", newNote);
            Add("ShowAll", openNotes);
            menu.Items.Add(new Forms.ToolStripSeparator());
            Add("Settings", settings);
            Add("Exit", exit);
            applicationIcon = Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location);
            icon = new Forms.NotifyIcon
            {
                Icon = applicationIcon,
                Text = Loc.Get("AppTitle"),
                ContextMenuStrip = menu
            };
            icon.DoubleClick += DoubleClick;
            showNotes = openNotes;
            try
            {
                icon.Visible = true;
            }
            catch
            {
                icon.Dispose();
                applicationIcon.Dispose();
                menu.Dispose();
                throw;
            }
        }

        // UI: reopen existing editors on dispatcher.
        private void DoubleClick(object s, EventArgs e)
        {
            Application.Current.Dispatcher.BeginInvoke(showNotes);
        }

        // UI: add localized action.
        private void Add(string key, Action action)
        {
            menu.Items.Add(Loc.Get(key), null, (s, e) => Application.Current.Dispatcher.BeginInvoke(action));
        }

        // ERR: show localized tray notice.
        internal void Notify(string key, bool information)
        {
            var type = information ? Forms.ToolTipIcon.Info : Forms.ToolTipIcon.Warning;
            icon.ShowBalloonTip(5000, Loc.Get("AppTitle"), Loc.Get(key), type);
        }

        // FREE: release owned resources.
        public void Dispose()
        {
            icon.Visible = false;
            icon.DoubleClick -= DoubleClick;
            icon.Dispose();
            menu.Dispose();
            applicationIcon.Dispose();
        }
    }
}
