using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using StickyNote.Models;

namespace StickyNote.Views
{
    internal static class InstalledFonts
    {
        private static readonly IDictionary<string, FontFamily> FontsByName = ReadFonts();
        internal static readonly string[] Names = FontsByName.Keys.OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase).ToArray();

        // FONT: index local system fonts once for notes and pickers.
        private static IDictionary<string, FontFamily> ReadFonts()
        {
            var installed = new Dictionary<string, FontFamily>(StringComparer.OrdinalIgnoreCase);
            foreach (var family in Fonts.SystemFontFamilies)
            {
                installed[family.Source] = family;
            }
            return installed;
        }

        // FONT: resolve stored names only through the installed collection.
        internal static FontFamily Resolve(string name)
        {
            FontFamily family;
            if (FontsByName.TryGetValue(name ?? "", out family)) return family;
            if (FontsByName.TryGetValue(Settings.DefaultFontFamily, out family)) return family;
            return System.Windows.SystemFonts.MessageFontFamily;
        }

        // FONT: check whether a saved family is available locally.
        internal static bool Contains(string name)
        {
            return name != null && FontsByName.ContainsKey(name);
        }
    }
}
