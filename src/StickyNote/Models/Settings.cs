namespace StickyNote.Models
{
    public sealed class Settings
    {
        internal const string DefaultBackground = "#FFF2AD";
        internal const string DefaultForeground = "#333333";
        internal const string DefaultMode = "desktop";
        internal const string DefaultFontFamily = "Segoe UI";
        internal const double DefaultFontSize = 14;

        public int schemaVersion { get; set; }
        public bool startWithWindows { get; set; }
        public string backgroundColor { get; set; }
        public string foregroundColor { get; set; }
        public double fontSize { get; set; }
        public string fontFamily { get; set; }
        public double opacity { get; set; }
        public string displayMode { get; set; }

        // Compatibility fields from earlier v1 documents.
        public string language { get; set; }
        public bool normalModeDefaultApplied { get; set; }

        // CFG: initialize the defaults for a new installation.
        public Settings()
        {
            schemaVersion = 1;
            startWithWindows = true;
            backgroundColor = DefaultBackground;
            foregroundColor = DefaultForeground;
            fontSize = DefaultFontSize;
            fontFamily = DefaultFontFamily;
            opacity = 1;
            displayMode = DefaultMode;
            language = "ko";
        }

        // COPY: detach settings for editing or serialization.
        public Settings Clone()
        {
            return (Settings)MemberwiseClone();
        }
    }
}
