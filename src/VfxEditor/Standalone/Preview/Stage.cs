using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using VfxEditor.Standalone.Core;

namespace VfxEditor.Standalone.Preview {
    /// <param name="BindId">The model's own bind point, when it is one.</param>
    public sealed record StagePoint( string Name, string Bone, Vector3 At, int? BindId = null, bool Estimated = false );

    /// <summary>A model shown where the effect plays, to place lights and emitters on.</summary>
    public sealed class Stage {
        public static Stage Current { get; set; }
        public static bool HideActors { get; set; }

        public CharacterModel Model { get; private init; }
        public Matrix4x4[] Bones { get; private init; }
        public List<StagePoint> Points { get; private init; }
        public string Name { get; private init; }

        private static readonly Regex Code = new( @"(?<![a-z0-9])([cmdw]\d{4})(?=[a-z_/.])", RegexOptions.IgnoreCase );

        /// <param name="path">A file on disk (.mdl, .fbx, .glb, .obj …) or a model in the game.</param>
        public static Stage Load( string path ) {
            var points = new List<StagePoint>();
            CharacterModel model;
            if( path.EndsWith( ".mdl", StringComparison.OrdinalIgnoreCase ) ) {
                var data = File.Exists( path ) ? File.ReadAllBytes( path ) : Dalamud.GameFileExists( path ) ? Dalamud.DataManager.GetFile( path ).Data : throw new FileNotFoundException( $"找不到模型 / model not found: {path}" );
                model = MdlGeometry.FromBytes( data, path );
                // A model only names its bones; where they are is in the skeleton its file name belongs to.
                HavokSkeleton skeleton = null;
                var code = Code.Match( Path.GetFileName( path ) );
                if( code.Success ) try { skeleton = CharacterSetup.LoadSkeleton( code.Groups[1].Value.ToLowerInvariant() ); } catch( Exception e ) { Dalamud.Error( e, $"No skeleton for {path}" ); }
                var rest = skeleton?.WorldMatrices();
                Matrix4x4? Place( string bone ) => skeleton?.IndexOf( bone ) is >= 0 and var i ? rest[i] : null;
                var middles = Middles( model );
                for( var i = 0; i < model.SkinBones.Count; i++ ) {
                    var bone = model.SkinBones[i];
                    if( Place( bone ) is { } at ) points.Add( new( bone, bone, at.Translation ) );
                    else if( middles[i] is { } middle ) points.Add( new( bone, bone, middle, Estimated: true ) );
                }
                foreach( var (id, eid) in model.Eids )
                    points.Add( new( $"#{id} {eid.Bone}", eid.Bone, ( ActorRig.Attachment( eid.Translation, eid.Rotation * ( MathF.PI / 180 ) ) * ( Place( eid.Bone ) ?? Matrix4x4.Identity ) ).Translation, ( int )id ) );
            }
            else {
                model = CharacterModel.Load( path );
                points.AddRange( model.BonePositions.Select( b => new StagePoint( b.Key, b.Key, b.Value ) ) );
            }
            if( model.Triangles.Count == 0 && points.Count == 0 ) throw new InvalidDataException( "模型是空的 / the model is empty" );
            return new() { Model = model, Points = [.. points.OrderBy( p => p.BindId ?? -1 ).ThenBy( p => p.Name, StringComparer.Ordinal )], Name = Path.GetFileName( path ), Bones = [.. Enumerable.Repeat( Matrix4x4.Identity, Math.Max( 1, model.SkinBones.Count ) )] };
        }

        /// <summary>The middle of what each bone moves, for bones no skeleton knows.</summary>
        private static Vector3?[] Middles( CharacterModel model ) {
            var sums = new Vector4[model.SkinBones.Count];
            for( var i = 0; i < Math.Min( model.Skin.Count, model.Triangles.Count ); i++ ) foreach( var (bone, weight) in model.Skin[i] ) sums[bone] += new Vector4( model.Triangles[i].Position, 1 ) * weight;
            return [.. sums.Select( s => s.W > 1e-4f ? new Vector3( s.X, s.Y, s.Z ) / s.W : ( Vector3? )null )];
        }

        /// <summary>Where a line first meets the model, and which way the surface faces there.</summary>
        public (Vector3 At, Vector3 Normal)? Hit( Vector3 from, Vector3 direction ) {
            var nearest = float.MaxValue;
            Vector3 normal = default;
            var t = Model.Triangles;
            for( var i = 0; i + 2 < t.Count; i += 3 ) {
                Vector3 a = t[i].Position, ab = t[i + 1].Position - a, ac = t[i + 2].Position - a, p = Vector3.Cross( direction, ac );
                var det = Vector3.Dot( ab, p );
                if( MathF.Abs( det ) < 1e-12f ) continue;
                Vector3 s = from - a, q = Vector3.Cross( s, ab );
                float u = Vector3.Dot( s, p ) / det, v = Vector3.Dot( direction, q ) / det, distance = Vector3.Dot( ac, q ) / det;
                if( u < 0 || v < 0 || u + v > 1 || distance < 0.01f || distance >= nearest ) continue;
                (nearest, normal) = (distance, Vector3.Cross( ab, ac ));
            }
            if( nearest == float.MaxValue ) return null;
            normal = normal.LengthSquared() > 1e-16f ? Vector3.Normalize( normal ) : -direction;
            return (from + direction * nearest, Vector3.Dot( normal, direction ) > 0 ? -normal : normal);
        }
    }
}
