using System;
using System.Collections.Generic;
using VfxEditor.AvfxFormat;
using VfxEditor.Standalone.Editor;
using VFXEditor.Formats.AvfxFormat.Curve;

namespace VfxEditor.Standalone {
    /// <summary>
    /// One name for one setting: while the old pages draw a setting that the Properties page calls something else, its label is
    /// the one from there. By the entry in the file and not by the English name, which means different things in different parts.
    /// </summary>
    public static class EffectNames {
        private static (string English, string Name)? Now;

        public readonly struct Scope( (string, string)? before ) : IDisposable { public void Dispose() => Now = before; }

        public static Scope For( AvfxBase item, string english ) {
            var scope = new Scope( Now );
            Now = Gui.Language != Language.English && !Gui.Original && !string.IsNullOrEmpty( english ) && NameOf( item ) is { } name ? (english, name) : null;
            return scope;
        }

        private static string NameOf( AvfxBase item ) => EffectFields.NameOf( item.GetAvfxName() )
            ?? ( item is AvfxCurveData && item.GetAvfxName() is "A" or "SclR" or "SclG" or "SclB" or "SclA" ? EffectFields.PartName( item.GetAvfxName() ).Split( '¦' )[0] : null );

        /// <summary>Its name in the chosen language, the same everywhere.</summary>
        public static string Of( AvfxBase item, string english ) {
            using var one = For( item, english );
            return Localization.UiText.Text( english );
        }

        /// <summary>The other name for what is being drawn, or null.</summary>
        public static string Find( string text ) {
            if( Now is not { } now || !text.EndsWith( now.English, StringComparison.Ordinal ) ) return null;
            var name = text.Length == now.English.Length ? now.Name : text == "+ " + now.English ? "+ " + now.Name : null;
            return name == null ? null : Gui.Language == Language.Both ? $"{name} / {text}" : name;
        }
    }
}
