using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using VfxEditor.Standalone.Core;

namespace VfxEditor.Standalone.Preview {
    /// <summary>A monster, demihuman or weapon with its own skeleton. Codes are like the races': m0001, d0001, w0201.</summary>
    public sealed class Creature {
        public string Code;
        public HavokSkeleton Skeleton;
        public CharacterModel Model;
        public string EidPath;

        private static readonly Dictionary<string, Creature> Known = [];

        /// <summary>The code for what a .pap says it was made for.</summary>
        public static string CodeOf( int type, int id ) => $"{( type is >= 0 and < 4 ? "cmdw"[type] : 'c' )}{id:0000}";
        public static string CodeOf( byte[] pap ) => CodeOf( pap[12], BitConverter.ToUInt16( pap, 10 ) );
        public static bool IsHuman( string code ) => code.StartsWith( 'c' );

        private static string Root( string code ) => $"chara/{code[0] switch { 'm' => "monster", 'd' => "demihuman", 'w' => "weapon", _ => "human" }}/{code}";

        public static HavokSkeleton LoadSkeleton( string code ) {
            var path = $"{Root( code )}/skeleton/base/b0001/skl_{code}b0001.sklb";
            return Dalamud.GameFileExists( path ) ? HavokSkeleton.FromSklb( Dalamud.DataManager.GetFile( path ).Data, path ) : throw new FileNotFoundException( $"{code} 没有骨架 / no skeleton" );
        }

        public static Creature Load( string code ) {
            if( Known.TryGetValue( code, out var known ) ) return known;
            var skeleton = LoadSkeleton( code );
            var rest = skeleton.WorldMatrices();
            var parts = new List<(CharacterModel, (Matrix4x4, int)[])>();
            var paths = code[0] == 'd' ? new[] { "met", "top", "glv", "dwn", "sho" }.Select( s => $"{Root( code )}/obj/equipment/e0001/model/{code}e0001_{s}.mdl" ) : [$"{Root( code )}/obj/body/b0001/model/{code}b0001.mdl"];
            foreach( var path in paths.Where( Dalamud.GameFileExists ) ) {
                var part = MdlGeometry.FromBytes( Dalamud.DataManager.GetFile( path ).Data, path );
                parts.Add( (part, [.. part.SkinBones.DefaultIfEmpty( skeleton.Names[0] ).Select( n => skeleton.IndexOf( n ) ).Select( i => (i >= 0 && Matrix4x4.Invert( rest[i], out var inverse ) ? inverse : Matrix4x4.Identity, i) )]) );
            }
            return Known[code] = new Creature {
                Code = code, Skeleton = skeleton, Model = CharacterModel.Assemble( parts, rest, [] ), EidPath = $"{Root( code )}/skeleton/base/b0001/eid_{code}b0001.eid",
            };
        }
    }
}
