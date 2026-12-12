using System.Globalization;
using System.Resources;

namespace StickyNote.Utilities
{
    public static class Loc
    {
        private static readonly ResourceManager Resources = new ResourceManager("StickyNote.Resources.Strings", typeof(Loc).Assembly);
        private static readonly ResourceManager English = new ResourceManager("StickyNote.Resources.English", typeof(Loc).Assembly);
        private static CultureInfo culture = CultureInfo.CurrentUICulture;
        public static CultureInfo Culture
        {
            get { return culture; }
            set { culture = value ?? CultureInfo.CurrentUICulture; }
        }

        // I18N: lookup with key fallback.
        public static string Get(string key)
        {
            return (Culture.TwoLetterISOLanguageName == "ko" ? Resources : English).GetString(key, CultureInfo.InvariantCulture) ?? key;
        }
    }
}
