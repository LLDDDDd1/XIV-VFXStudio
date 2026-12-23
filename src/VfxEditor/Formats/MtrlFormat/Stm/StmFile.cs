using System.IO;
using VfxEditor.Formats.MtrlFormat.Stm.Entry;

namespace VfxEditor.Formats.MtrlFormat.Stm {
    public class StmFile : StmFileBase<StmEntry> {
        protected override StmEntry ParseEntry( BinaryReader reader, long offset ) => new( reader, offset );

        public override StmDyeData GetDye( int template, int idx ) {
            // Materials from before Dawntrail name the old templates, whose numbers are 1000 lower
            if( !Entries.TryGetValue( template, out var entry ) && !Entries.TryGetValue( template + 1000, out entry ) ) return null;
            if( idx <= 0 || idx > StmEntryBase.MAX ) return null;
            idx--;
            static System.Numerics.Vector3 Colour( Triple c ) => new( ( float )c.R, ( float )c.G, ( float )c.B );
            return new() {
                Diffuse = Colour( entry.Diffuse[idx] ),
                Specular = Colour( entry.Specular[idx] ),
                Emissive = Colour( entry.Emissive[idx] ),
                Metalness = ( float )entry.Metalness[idx],
                Roughness = ( float )entry.Roughness[idx],
                SheenRate = ( float )entry.SheenRate[idx],
                SheenTint = ( float )entry.SheenTintRate[idx],
                SheenAperture = ( float )entry.SheenAperature[idx],
            };
        }
    }
}
