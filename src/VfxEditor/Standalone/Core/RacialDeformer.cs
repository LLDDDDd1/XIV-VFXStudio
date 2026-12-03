using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// The game's racial body deformation (human.pbd): the race ancestry gear models are shared along, and per-bone
    /// matrices that reshape a parent race's mesh to its child. Layout as in the offline glamour previewer's
    /// racial_deformation.py and Penumbra.GameData.
    /// </summary>
    public sealed class RacialDeformer {
        public const string GamePath = "chara/xls/bonedeformer/human.pbd";

        private readonly Dictionary<int, int> Parents = [];
        private readonly Dictionary<int, Dictionary<string, Matrix4x4>> Matrices = [];

        public RacialDeformer( byte[] data ) {
            var count = BitConverter.ToInt32( data, 0 );
            if( count is < 1 or > 1024 || 4 + count * 20 > data.Length ) throw new InvalidDataException( "Invalid PBD table" );
            int Race( int entry ) => BitConverter.ToUInt16( data, 4 + entry * 12 );
            int Tree( int node, int field ) => BitConverter.ToInt16( data, 4 + count * 12 + node * 8 + field * 2 ); // parent, child, sibling, entry
            for( var i = 0; i < count; i++ ) {
                var parentNode = Tree( BitConverter.ToInt16( data, 4 + i * 12 + 2 ), 0 );
                if( parentNode >= 0 ) Parents[Race( i )] = Race( Tree( parentNode, 3 ) );
                var offset = BitConverter.ToInt32( data, 4 + i * 12 + 4 );
                if( offset > 0 ) Matrices[Race( i )] = ReadMatrices( data, offset );
            }
        }

        private static Dictionary<string, Matrix4x4> ReadMatrices( byte[] data, int offset ) {
            var count = BitConverter.ToInt32( data, offset );
            var start = offset + 4 + count * 2 + ( count % 2 ) * 2;
            var result = new Dictionary<string, Matrix4x4>();
            for( var i = 0; i < count; i++ ) {
                var at = offset + BitConverter.ToUInt16( data, offset + 4 + i * 2 );
                var name = Encoding.ASCII.GetString( data, at, Array.IndexOf( data, ( byte )0, at ) - at );
                float F( int k ) => BitConverter.ToSingle( data, start + i * 48 + k * 4 );
                // Stored as 3 rows for column vectors; System.Numerics multiplies row vectors.
                result[name] = new Matrix4x4( F( 0 ), F( 4 ), F( 8 ), 0, F( 1 ), F( 5 ), F( 9 ), 0, F( 2 ), F( 6 ), F( 10 ), 0, F( 3 ), F( 7 ), F( 11 ), 1 );
            }
            return result;
        }

        private static int Id( string race ) => int.Parse( race.AsSpan( 1 ) );

        /// <summary>Race whose models this race borrows when it has none of its own (c0701 → c0101), or null.</summary>
        public string Parent( string race ) => Parents.TryGetValue( Id( race ), out var p ) ? $"c{p:0000}" : null;

        /// <summary>Per-edge bone matrices from a source race's models to the target race, in order; null when source is not an ancestor.</summary>
        public List<Dictionary<string, Matrix4x4>> Chain( string source, string target ) {
            var result = new List<Dictionary<string, Matrix4x4>>();
            for( var race = target; race != source; race = Parent( race ) ) {
                if( race == null ) return null;
                if( Matrices.TryGetValue( Id( race ), out var m ) ) result.Insert( 0, m );
            }
            return result;
        }
    }
}
