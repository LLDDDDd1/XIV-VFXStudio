using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using VfxEditor.Standalone.Core;

namespace VfxEditor.Standalone.Preview {
    /// <summary>What a character's appearance says about its models: the colours hair and facial features take, and which features are there at all.</summary>
    public sealed record CharacterLook( Vector3 Hair, Vector3 Highlight, Vector3 Feature, int Features ) {
        /// <summary>For models that are nobody's: a dark brown, every feature shown.</summary>
        public static readonly CharacterLook Default = new( Hex( 0x4a3628 ), Hex( 0x4a3628 ), Hex( 0x5a4a44 ), 0xFF );
        public static CharacterLook Current = Default;

        private static Vector3 Hex( int rgb ) => new( ( rgb >> 16 & 255 ) / 255f, ( rgb >> 8 & 255 ) / 255f, ( rgb & 255 ) / 255f );

        /// <param name="features">One bit for each of the face's seven features (scars, beard, marks …).</param>
        public static CharacterLook Of( int clan, int gender, int hair, int highlight, bool highlighted, int feature, int features ) {
            var colour = Colour( Row( clan, gender ), hair ) ?? Default.Hair;
            return new( colour, highlighted ? Colour( 1, highlight ) ?? colour : colour, Colour( 0, feature ) ?? Default.Feature, features );
        }

        // The game's colour chart: 256 colours a row, 18 rows for everyone, then five for each clan's men and women, the last of them hair as the character creator shows it
        private static int Row( int clan, int gender ) => clan is >= 1 and <= 16 ? 18 + ( ( clan - 1 ) * 2 + ( gender == 1 ? 1 : 0 ) ) * 5 + 4 : -1;
        private static byte[] Chart;
        private static Vector3? Colour( int row, int index ) {
            const string path = "chara/xls/charamake/human.cmp";
            Chart ??= Dalamud.DataManager != null && Dalamud.GameFileExists( path ) ? Dalamud.DataManager.GetFile( path )?.Data : null;
            var at = ( row * 256 + index ) * 4;
            return Chart == null || row < 0 || index is < 0 or > 255 || at + 4 > Chart.Length ? null : new Vector3( Chart[at], Chart[at + 1], Chart[at + 2] ) / 255f;
        }

        /// <summary>Whether a piece of the face with these attributes is worn: atr_fv_a … atr_fv_g are the seven features.</summary>
        public bool Shows( IEnumerable<string> attributes ) => attributes.All( a =>
            a.Length != 8 || !a.StartsWith( "atr_fv_", StringComparison.OrdinalIgnoreCase ) || char.ToLowerInvariant( a[7] ) - 'a' is not ( >= 0 and < 7 and var bit ) || ( Features >> bit & 1 ) != 0 );
    }

    /// <summary>How a material without a plain colour texture is drawn, kept with the part as text: "hair:", "tattoo:", "shade:", "glass:" or "shader:" (the material itself) and what it uses, or "none".</summary>
    public static class PartPaint {
        public const string None = "none:";
        public static (string Kind, string Of) Read( string texture ) {
            foreach( var kind in new[] { "hair", "tattoo", "shade", "glass", "veil", "cut", "shader", "none" } ) if( texture?.StartsWith( kind + ":", StringComparison.Ordinal ) == true ) return (kind, texture[( kind.Length + 1 )..]);
            return ("", texture);
        }
    }
}
