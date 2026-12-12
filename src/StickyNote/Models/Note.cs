using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace StickyNote.Models
{
    public abstract class Observable : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        // COPY: detach field values from the live editor.
        protected Observable DetachedCopy()
        {
            var copy = (Observable)MemberwiseClone();
            copy.PropertyChanged = null;
            return copy;
        }

        // SET: notify observers only when the value changes.
        protected void Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            Changed(name);
        }

        // EVT: notify the owning editor and persistence service.
        protected void Changed(string name)
        {
            var notify = PropertyChanged;
            if (notify != null) notify(this, new PropertyChangedEventArgs(name));
        }
    }

    // Public property names match the portable JSON schema.
    public sealed class Note : Observable
    {
        private string _title = "", _content = "";
        private string _background = Settings.DefaultBackground;
        private string _foreground = Settings.DefaultForeground;
        private string _mode = Settings.DefaultMode;
        private string _fontFamily = Settings.DefaultFontFamily;
        private double _font = Settings.DefaultFontSize, _opacity = 1;
        private double _x = 100, _y = 100, _width = 280, _height = 300;
        private bool _visible = true;

        public string id { get; set; }
        public string monitorDeviceName { get; set; }
        public string createdAt { get; set; }
        public string updatedAt { get; set; }

        // INIT: provide an identity and UTC timestamps for a new note.
        public Note()
        {
            id = Guid.NewGuid().ToString();
            createdAt = updatedAt = DateTime.UtcNow.ToString("o");
        }

        public string title
        {
            get { return _title; }
            set { Set(ref _title, value); }
        }

        public string content
        {
            get { return _content; }
            set { Set(ref _content, value); }
        }

        public string backgroundColor
        {
            get { return _background; }
            set { Set(ref _background, value); }
        }

        public string foregroundColor
        {
            get { return _foreground; }
            set { Set(ref _foreground, value); }
        }

        public string fontFamily
        {
            get { return _fontFamily; }
            set { Set(ref _fontFamily, value); }
        }

        public double fontSize
        {
            get { return _font; }
            set { Set(ref _font, value); }
        }

        public double opacity
        {
            get { return _opacity; }
            set { Set(ref _opacity, value); }
        }

        public double x
        {
            get { return _x; }
            set { Set(ref _x, value); }
        }

        public double y
        {
            get { return _y; }
            set { Set(ref _y, value); }
        }

        public double width
        {
            get { return _width; }
            set { Set(ref _width, value); }
        }

        public double height
        {
            get { return _height; }
            set { Set(ref _height, value); }
        }

        public string displayMode
        {
            get { return _mode; }
            set { Set(ref _mode, value); }
        }

        public bool isVisible
        {
            get { return _visible; }
            set { Set(ref _visible, value); }
        }

        // RECT: record a window move or resize as one edit.
        internal void SetBounds(double left, double top, double width, double height, string monitor)
        {
            if (_x == left && _y == top && _width == width && _height == height && monitorDeviceName == monitor) return;
            _x = left;
            _y = top;
            _width = width;
            _height = height;
            monitorDeviceName = monitor;
            Changed("Bounds");
        }

        // COPY: create an independent snapshot for the data layer.
        public Note Clone()
        {
            return (Note)DetachedCopy();
        }
    }
}
