using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using VfxEditor.Standalone.Core;

namespace VfxEditor.Standalone.Preview {
    /// <summary>
    /// Bone changes laid over whatever the character plays, as Brio and LivePose pose a character: each bone turned
    /// (degrees, in its own space) and moved (metres, in its parent's space). Without keys a change holds for the
    /// whole animation; with keys it eases from one keyed frame to the next.
    /// </summary>
    public static class PoseLayer {
        public sealed class Key {
            public int Frame { get; set; }
            public Vector3 Turn { get; set; }
            public Vector3 Move { get; set; }
        }

        /// <summary>Keys by bone name, in frame order. A bone with one key holds it at every frame.</summary>
        public static Dictionary<string, List<Key>> Bones { get; private set; } = new( StringComparer.OrdinalIgnoreCase );
        public static bool Enabled { get; set; } = true;
        /// <summary>Changed whenever a key is, so poses are worked out again.</summary>
        public static int Version { get; private set; }

        public static bool Any => Enabled && Bones.Count > 0;

        /// <summary>The change of a bone at a frame.</summary>
        public static (Vector3 Turn, Vector3 Move) At( string bone, float frame ) {
            if( !Bones.TryGetValue( bone, out var keys ) || keys.Count == 0 ) return default;
            if( frame <= keys[0].Frame || keys.Count == 1 ) return (keys[0].Turn, keys[0].Move);
            if( frame >= keys[^1].Frame ) return (keys[^1].Turn, keys[^1].Move);
            var next = keys.FindIndex( k => k.Frame > frame );
            var (a, b) = (keys[next - 1], keys[next]);
            var t = ( frame - a.Frame ) / ( b.Frame - a.Frame );
            t = t * t * ( 3 - 2 * t ); // ease in and out
            return (Vector3.Lerp( a.Turn, b.Turn, t ), Vector3.Lerp( a.Move, b.Move, t ));
        }

        public static Quaternion Rotation( Vector3 degrees ) {
            var r = degrees * ( MathF.PI / 180 );
            return Quaternion.CreateFromAxisAngle( Vector3.UnitZ, r.Z ) * Quaternion.CreateFromAxisAngle( Vector3.UnitY, r.Y ) * Quaternion.CreateFromAxisAngle( Vector3.UnitX, r.X );
        }

        /// <summary>Turn in degrees that <see cref="Rotation"/> makes into this quaternion (X, then Y, then Z).</summary>
        public static Vector3 Degrees( Quaternion q ) {
            q = Quaternion.Normalize( q );
            var x = MathF.Atan2( 2 * ( q.W * q.X + q.Y * q.Z ), 1 - 2 * ( q.X * q.X + q.Y * q.Y ) );
            var y = MathF.Asin( Math.Clamp( 2 * ( q.W * q.Y - q.Z * q.X ), -1f, 1f ) );
            var z = MathF.Atan2( 2 * ( q.W * q.Z + q.X * q.Y ), 1 - 2 * ( q.Y * q.Y + q.Z * q.Z ) );
            return new Vector3( x, y, z ) * ( 180 / MathF.PI );
        }

        private static float[] Numbers( System.Text.Json.JsonElement bone, string name, int count ) {
            if( !bone.TryGetProperty( name, out var value ) ) return null;
            var result = new float[count];
            if( value.ValueKind == JsonValueKind.String ) {
                var parts = ( value.GetString() ?? "" ).Split( ',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries );
                if( parts.Length < count ) return null;
                for( var i = 0; i < count; i++ ) if( !float.TryParse( parts[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out result[i] ) || !float.IsFinite( result[i] ) ) return null;
                return result;
            }
            if( value.ValueKind != JsonValueKind.Object ) return null;
            string[] axes = ["X", "Y", "Z", "W"];
            for( var i = 0; i < count; i++ ) if( !value.TryGetProperty( axes[i], out var axis ) || !axis.TryGetSingle( out result[i] ) || !float.IsFinite( result[i] ) ) return null;
            return result;
        }

        /// <summary>
        /// Takes a .pose file of Brio, Anamnesis or Ktisis (each bone in the character's model space) as the changes that
        /// turn <paramref name="rest"/> into it, replacing the changes made so far. Keyed at the frame, or for the whole
        /// animation. Bones of the file the skeleton lacks (another race's, weapons) are left out.
        /// </summary>
        /// <returns>Bones changed, and the file's bones the skeleton has not.</returns>
        public static (int Changed, int Missing, string Tool) LoadPoseFile( string path, HavokSkeleton skeleton, BoneTransform[] rest, int frame, bool key ) {
            var bytes = File.ReadAllBytes( path );
            var start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            using var document = JsonDocument.Parse( bytes.AsMemory( start ), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip } );
            var root = document.RootElement;
            if( root.ValueKind != JsonValueKind.Object || !root.TryGetProperty( "Bones", out var bones ) || bones.ValueKind != JsonValueKind.Object )
                throw new InvalidDataException( "文件里没有骨骼，不是姿势文件？/ no bones: is it a pose file?" );
            var model = new Dictionary<string, (Vector3 Position, Quaternion Rotation)>( StringComparer.Ordinal );
            foreach( var bone in bones.EnumerateObject() ) {
                if( bone.Value.ValueKind != JsonValueKind.Object || Numbers( bone.Value, "Position", 3 ) is not { } p || Numbers( bone.Value, "Rotation", 4 ) is not { } r ) continue;
                if( p.Any( v => MathF.Abs( v ) > 1000 ) ) continue; // a damaged file, not a pose
                var q = new Quaternion( r[0], r[1], r[2], r[3] );
                model[bone.Name] = (new Vector3( p[0], p[1], p[2] ), q.LengthSquared() < 1e-12f ? Quaternion.Identity : Quaternion.Normalize( q ));
            }
            if( model.Count == 0 ) throw new InvalidDataException( "文件里没有骨骼，不是姿势文件？/ no bones: is it a pose file?" );

            // Each bone's place in the pose: the file's, or its rest one carried along by its parent
            var placed = new (Vector3 Position, Quaternion Rotation)[skeleton.Count];
            var changes = new Dictionary<string, (Vector3 Turn, Vector3 Move)>();
            for( var i = 0; i < skeleton.Count; i++ ) {
                var parent = skeleton.Parents[i];
                var (up, upTurn) = parent < 0 ? (Vector3.Zero, Quaternion.Identity) : placed[parent];
                if( !model.TryGetValue( skeleton.Names[i], out var target ) ) {
                    placed[i] = (up + Vector3.Transform( rest[i].Translation, upTurn ), Quaternion.Normalize( upTurn * rest[i].Rotation ));
                    continue;
                }
                placed[i] = target;
                var inverse = Quaternion.Inverse( upTurn );
                var localTurn = Quaternion.Normalize( inverse * target.Rotation );
                var localMove = Vector3.Transform( target.Position - up, inverse );
                var delta = Quaternion.Normalize( localTurn * Quaternion.Inverse( rest[i].Rotation ) );
                if( delta.W < 0 ) delta = -delta;
                var turn = Degrees( delta );
                var move = parent < 0 ? Vector3.Zero : localMove - rest[i].Translation; // the root stays where the preview stands it
                if( turn.LengthSquared() < 0.05f * 0.05f && move.LengthSquared() < 0.0005f * 0.0005f ) continue;
                changes[skeleton.Names[i]] = (turn, move);
            }
            Bones.Clear();
            foreach( var (bone, (turn, move)) in changes ) Bones[bone] = [new Key { Frame = key ? frame : 0, Turn = turn, Move = move }];
            Enabled = true;
            Version++;
            var tool = root.TryGetProperty( "TypeName", out var type ) && type.ValueKind == JsonValueKind.String ? type.GetString() ?? "" : "";
            return (changes.Count, model.Keys.Count( k => skeleton.IndexOf( k ) < 0 ), tool);
        }

        /// <summary>Puts the changes on a local pose.</summary>
        public static void Apply( BoneTransform[] local, HavokSkeleton skeleton, float frame ) {
            if( !Any ) return;
            foreach( var bone in Bones.Keys ) {
                var i = skeleton.IndexOf( bone );
                if( i < 0 || i >= local.Length ) continue;
                var (turn, move) = At( bone, frame );
                local[i].Rotation = Quaternion.Normalize( Rotation( turn ) * local[i].Rotation );
                local[i].Translation += move;
            }
        }

        /// <summary>
        /// Writes the changes into a clip of a .pap, so the game plays them. Clip frame f is skill frame
        /// start + (f - from) / speed, where the keys were made. Only bones the clip already moves can change.
        /// </summary>
        /// <returns>Frames written, and the changed bones the clip has no track for.</returns>
        public static (int Frames, List<string> Skipped) Bake( VfxEditor.Standalone.Core.PapEdit pap, int clip, string race, float start = 0, float from = 0, float speed = 1 ) {
            if( !Any ) throw new InvalidOperationException( "姿势窗口里还没有改动 / nothing is posed" );
            var old = pap.Animation( clip );
            var skeleton = CharacterSetup.LoadSkeleton( race, vanilla: true );
            var tracked = old.Bones.Where( b => b < skeleton.Count ).Select( b => skeleton.Names[b] ).ToHashSet();
            var skipped = Bones.Keys.Where( b => !tracked.Contains( b ) ).ToList();
            if( skipped.Count == Bones.Count ) throw new InvalidOperationException( $"这个动作没有动到改过的骨骼（{string.Join( ", ", skipped )}）/ the clip has no track for any posed bone" );
            var count = Math.Max( 2, ( int )MathF.Round( old.Duration * 30 ) + 1 );
            var frames = new BoneTransform[count][];
            speed = speed <= 0 ? 1 : speed;
            for( var f = 0; f < count; f++ ) {
                var before = old.Sample( f / 30f );
                var local = ( BoneTransform[] )skeleton.ReferencePose.Clone();
                for( var t = 0; t < before.Length; t++ ) if( old.Bones[t] is var b && b < local.Length ) local[b] = old.Additive ? BoneTransform.Add( local[b], before[t] ) : before[t];
                Apply( local, skeleton, start + ( f - from ) / speed );
                frames[f] = [.. old.Bones.Select( ( b, t ) => b >= local.Length ? before[t] : old.Additive ? BoneTransform.Difference( skeleton.ReferencePose[b], local[b] ) : local[b] )];
            }
            pap.SetAnimation( clip, frames );
            return (count, skipped);
        }

        /// <summary>Sets a bone's change at a frame: a key there, or the one change when the bone has no others and keying is off.</summary>
        public static void Set( string bone, int frame, Vector3 turn, Vector3 move, bool key ) {
            if( !Bones.TryGetValue( bone, out var keys ) ) Bones[bone] = keys = [];
            if( !key && keys.Count <= 1 ) frame = keys.FirstOrDefault()?.Frame ?? 0;
            var at = keys.Find( k => k.Frame == frame );
            if( at == null ) {
                keys.Add( at = new Key { Frame = frame } );
                keys.Sort( ( a, b ) => a.Frame.CompareTo( b.Frame ) );
            }
            (at.Turn, at.Move) = (turn, move);
            Version++;
        }

        public static void RemoveKey( string bone, int frame ) {
            if( !Bones.TryGetValue( bone, out var keys ) ) return;
            keys.RemoveAll( k => k.Frame == frame );
            if( keys.Count == 0 ) Bones.Remove( bone );
            Version++;
        }

        public static void Clear( string bone = null ) {
            if( bone == null ) Bones.Clear();
            else Bones.Remove( bone );
            Version++;
        }

        public static void Touch() => Version++;

        public static void Save( string path ) => File.WriteAllText( path, JsonSerializer.Serialize( Bones, new JsonSerializerOptions { WriteIndented = true, IncludeFields = true } ) );

        public static void Load( string path ) {
            var read = JsonSerializer.Deserialize<Dictionary<string, List<Key>>>( File.ReadAllText( path ), new JsonSerializerOptions { IncludeFields = true } ) ?? [];
            Bones = new( read.Where( b => b.Value.Count > 0 ).ToDictionary( b => b.Key, b => b.Value.OrderBy( k => k.Frame ).ToList() ), StringComparer.OrdinalIgnoreCase );
            Version++;
        }
    }
}
