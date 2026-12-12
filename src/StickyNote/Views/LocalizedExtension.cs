using System;
using System.Windows.Markup;
using StickyNote.Utilities;

namespace StickyNote.Views
{
    [MarkupExtensionReturnType(typeof(string))]
    public sealed class LocalizedExtension : MarkupExtension
    {
        private readonly string key;

        // I18N: capture the key for this control.
        public LocalizedExtension(string key)
        {
            this.key = key;
        }

        // I18N: look up the label when the view loads.
        public override object ProvideValue(IServiceProvider serviceProvider)
        {
            return Loc.Get(key);
        }
    }
}
