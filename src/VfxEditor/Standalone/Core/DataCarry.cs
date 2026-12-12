using System.IO;
using System.Linq;
using VfxEditor.AvfxFormat;
using VFXEditor.Formats.AvfxFormat.Curve;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// When a node's type changes, its Data block is made afresh for the new type. The values the two types have in common
    /// (the same entry in the file, such as a cone's and a cone model's angles, an effector's strength, a binder's
    /// inheritance, a model's Fresnel curve) are carried over instead of going back to nothing. Undo brings the old block
    /// back as it was, so nothing is lost either way.
    /// </summary>
    public static class DataCarry {
        public static int Carry( AvfxBase from, AvfxBase to ) {
            var old = EffectBatch.Children( from ).GroupBy( c => c.GetAvfxName() ).ToDictionary( g => g.Key, g => g.First() );
            var carried = 0;
            foreach( var part in EffectBatch.Children( to ) ) {
                if( !old.TryGetValue( part.GetAvfxName(), out var before ) || before.GetType() != part.GetType() || !before.IsAssigned() ) continue;
                try {
                    using var stream = new MemoryStream();
                    using( var writer = new BinaryWriter( stream, System.Text.Encoding.UTF8, true ) ) before.WriteContents( writer );
                    ClearKeys( part );
                    stream.Position = 0;
                    using var reader = new BinaryReader( stream );
                    part.ReadContents( reader, ( int )stream.Length );
                    part.SetAssigned( true );
                    carried++;
                }
                catch( System.Exception e ) { Dalamud.Error( e, $"Carrying {part.GetAvfxName()} to the new type" ); }
            }
            return carried;
        }

        private static void ClearKeys( AvfxBase part ) {
            if( part is AvfxCurveData curve ) curve.Keys.Clear();
            foreach( var child in EffectBatch.Children( part ) ) ClearKeys( child );
        }
    }
}
