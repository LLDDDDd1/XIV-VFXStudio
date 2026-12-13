using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;

namespace VfxEditor.Standalone.Preview {
    /// <summary>
    /// Reads an MMD motion (.vmd) as a <see cref="BvhImport.Motion"/>, so it goes onto the game skeleton the same way.
    /// A VMD holds turns and moves of named bones against the bind pose of whatever model it was made on, so the
    /// bones are laid out as a standard MMD model stands (arms a little down from level). Keys come with Bézier
    /// curves between them and are worked out at every frame. Leg IK (足ＩＫ), which most dances use, is solved here
    /// in the file's space, so what goes on is plain turns.
    /// </summary>
    public static class VmdImport {
        /// <summary>A standard MMD model, in its units (about 8 cm), turned into a right-handed space: up +Y, its left +X, its front +Z.</summary>
        private static readonly string[] Fingers = ["人指", "中指", "薬指", "小指"];
        private static readonly (string Name, string Parent, Vector3 At)[] Model = Build();

        /// <summary>How far down from level the model's arms are at rest, in degrees (standard models stand so).</summary>
        public static float ArmDroop { get; set; } = 37;

        private static (string, string, Vector3)[] Build() {
            var list = new List<(string, string, Vector3)> {
                ("全ての親", "", Vector3.Zero),
                ("センター", "全ての親", new( 0, 8.0f, 0 )),
                ("グルーブ", "センター", new( 0, 8.2f, 0 )),
                ("腰", "グルーブ", new( 0, 11.0f, 0.3f )),
                ("下半身", "腰", new( 0, 11.5f, 0 )),
                ("上半身", "腰", new( 0, 11.6f, 0 )),
                ("上半身2", "上半身", new( 0, 13.0f, 0 )),
                ("首", "上半身2", new( 0, 16.0f, 0 )),
                ("頭", "首", new( 0, 16.8f, 0 )),
            };
            foreach( var (side, x) in new[] { ("左", 1f), ("右", -1f) } ) {
                list.Add( ($"{side}肩", "上半身2", new( 0.4f * x, 15.5f, 0 )) );
                list.Add( ($"{side}腕", $"{side}肩", new( 1.4f * x, 15.3f, 0 )) );
                // Placed by the droop: the twist bones (腕捩, 手捩) halfway along, turning what hangs off them
                list.Add( ($"{side}腕捩", $"{side}腕", Vector3.Zero) );
                list.Add( ($"{side}ひじ", $"{side}腕捩", Vector3.Zero) );
                list.Add( ($"{side}手捩", $"{side}ひじ", Vector3.Zero) );
                list.Add( ($"{side}手首", $"{side}手捩", Vector3.Zero) );
                list.Add( ($"{side}親指０", $"{side}手首", Vector3.Zero) );
                list.Add( ($"{side}親指１", $"{side}親指０", Vector3.Zero) );
                list.Add( ($"{side}親指２", $"{side}親指１", Vector3.Zero) );
                foreach( var finger in Fingers ) for( var n = 1; n <= 3; n++ )
                    list.Add( ($"{side}{finger}{Digit( n )}", n == 1 ? $"{side}手首" : $"{side}{finger}{Digit( n - 1 )}", Vector3.Zero) );
                list.Add( ($"{side}足", "下半身", new( 0.9f * x, 10.8f, 0 )) );
                list.Add( ($"{side}ひざ", $"{side}足", new( 0.9f * x, 6.0f, 0.1f )) );
                list.Add( ($"{side}足首", $"{side}ひざ", new( 0.9f * x, 1.2f, -0.2f )) );
                list.Add( ($"{side}つま先", $"{side}足首", new( 0.9f * x, 0.2f, 1.4f )) );
            }
            return [.. list];
        }

        private static string Digit( int n ) => ( ( char )( '０' + n ) ).ToString();

        private static Vector3 Place( string name ) {
            foreach( var (side, x) in new[] { ("左", 1f), ("右", -1f) } ) {
                if( !name.StartsWith( side, StringComparison.Ordinal ) ) continue;
                var droop = ArmDroop * MathF.PI / 180;
                var along = new Vector3( MathF.Cos( droop ) * x, -MathF.Sin( droop ), 0 );
                var shoulder = new Vector3( 1.4f * x, 15.3f, 0 );
                var wrist = shoulder + along * 6.3f;
                var rest = name[1..];
                if( rest == "腕捩" ) return shoulder + along * 1.65f;
                if( rest == "ひじ" ) return shoulder + along * 3.3f;
                if( rest == "手捩" ) return shoulder + along * 4.8f;
                if( rest == "手首" ) return wrist;
                // The fingers lie along the hand, the index to the front (+Z), the thumb in front and lower
                if( rest.StartsWith( "親指", StringComparison.Ordinal ) ) {
                    var n = rest[^1] - '０';
                    return wrist + along * ( 0.25f + 0.3f * n ) + new Vector3( 0, -0.1f * n, 0.3f + 0.15f * n );
                }
                for( var k = 0; k < Fingers.Length; k++ ) if( rest.StartsWith( Fingers[k], StringComparison.Ordinal ) ) {
                    var n = rest[^1] - '０';
                    return wrist + along * ( 0.8f + 0.3f * ( n - 1 ) ) + new Vector3( 0, 0, 0.24f - 0.16f * k );
                }
            }
            return Model.First( m => m.Name == name ).At;
        }

        private struct Key {
            public int Frame;
            public Vector3 Move;
            public Quaternion Turn;
            public byte[] Curves; // 64 bytes: x1 y1 x2 y2 of X, Y, Z and the turn
        }

        /// <summary>The keys by bone name, from a .vmd.</summary>
        private static Dictionary<string, List<Key>> ReadKeys( byte[] file, out string model ) {
            Encoding.RegisterProvider( CodePagesEncodingProvider.Instance );
            var shiftJis = Encoding.GetEncoding( 932 );
            if( file.Length < 54 ) throw new InvalidDataException( "不是 VMD 动作文件 / not a VMD motion" );
            var magic = Encoding.ASCII.GetString( file, 0, 30 ).TrimEnd( '\0' );
            if( !magic.StartsWith( "Vocaloid Motion Data", StringComparison.Ordinal ) ) throw new InvalidDataException( "不是 VMD 动作文件 / not a VMD motion" );
            var nameLength = magic.EndsWith( "0002", StringComparison.Ordinal ) ? 20 : 10;
            string Text( int at, int length ) {
                var end = Array.IndexOf( file, ( byte )0, at, length );
                return shiftJis.GetString( file, at, ( end < 0 ? at + length : end ) - at );
            }
            model = Text( 30, nameLength );
            var reader = new BinaryReader( new MemoryStream( file ) );
            reader.BaseStream.Position = 30 + nameLength;
            var count = reader.ReadUInt32();
            if( count > ( file.Length - reader.BaseStream.Position ) / 111 ) throw new InvalidDataException( "VMD 文件不完整 / the VMD is cut short" );
            var keys = new Dictionary<string, List<Key>>();
            for( var n = 0; n < count; n++ ) {
                var at = ( int )reader.BaseStream.Position;
                var name = Text( at, 15 );
                reader.BaseStream.Position = at + 15;
                var frame = ( int )reader.ReadUInt32();
                var move = new Vector3( reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle() );
                var turn = new Quaternion( reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle() );
                var curves = reader.ReadBytes( 64 );
                // Left-handed to right-handed: the front (-Z) becomes +Z
                move.Z = -move.Z;
                turn = new Quaternion( -turn.X, -turn.Y, turn.Z, turn.W );
                if( turn.LengthSquared() < 1e-12f ) turn = Quaternion.Identity;
                if( !keys.TryGetValue( name, out var list ) ) keys[name] = list = [];
                list.Add( new Key { Frame = frame, Move = move, Turn = Quaternion.Normalize( turn ), Curves = curves } );
            }
            foreach( var list in keys.Values ) list.Sort( ( a, b ) => a.Frame.CompareTo( b.Frame ) );
            return keys;
        }

        private static float Curve( byte[] c, int channel, float t ) =>
            c[channel] == c[channel + 4] && c[channel + 8] == c[channel + 12] ? t // a straight line
            : PoseLayer.Bezier( [c[channel] / 127f, c[channel + 4] / 127f, c[channel + 8] / 127f, c[channel + 12] / 127f], t );

        /// <summary>A bone's move and turn at a frame, eased by the later key's curves.</summary>
        private static (Vector3 Move, Quaternion Turn) At( List<Key> keys, int frame ) {
            if( keys.Count == 0 ) return (Vector3.Zero, Quaternion.Identity);
            if( frame <= keys[0].Frame ) return (keys[0].Move, keys[0].Turn);
            if( frame >= keys[^1].Frame ) return (keys[^1].Move, keys[^1].Turn);
            var b = keys.FindIndex( k => k.Frame >= frame );
            var (from, to) = (keys[b - 1], keys[b]);
            var t = ( frame - from.Frame ) / ( float )Math.Max( 1, to.Frame - from.Frame );
            var move = new Vector3(
                from.Move.X + ( to.Move.X - from.Move.X ) * Curve( to.Curves, 0, t ),
                from.Move.Y + ( to.Move.Y - from.Move.Y ) * Curve( to.Curves, 1, t ),
                from.Move.Z + ( to.Move.Z - from.Move.Z ) * Curve( to.Curves, 2, t ) );
            return (move, Quaternion.Slerp( from.Turn, to.Turn, Curve( to.Curves, 3, t ) ));
        }

        public static BvhImport.Motion Read( string path ) => Parse( File.ReadAllBytes( path ), out _ );

        /// <summary>The motion as joints with move and turn channels at every frame (30 a second).</summary>
        public static BvhImport.Motion Parse( byte[] file, out string model ) {
            var keys = ReadKeys( file, out model );
            if( keys.Count == 0 ) throw new InvalidDataException( "这个 VMD 里没有骨骼动作（只有表情或镜头？）/ the VMD moves no bones (only faces or a camera?)" );
            var known = Model.Select( m => m.Name ).ToHashSet();
            if( !keys.Keys.Any( known.Contains ) && !keys.Keys.Any( k => k.EndsWith( "足ＩＫ" ) ) )
                throw new InvalidDataException( $"这个 VMD 的骨骼名不是标准 MMD 骨骼（{string.Join( ", ", keys.Keys.Take( 5 ) )}）/ its bones are not standard MMD ones" );
            var last = Math.Min( keys.Values.Max( k => k[^1].Frame ), 30 * 60 * 20 );

            var motion = new BvhImport.Motion { FrameTime = 1 / 30f, MovesFromRest = true };
            var index = new Dictionary<string, int>();
            foreach( var (name, parent, _) in Model ) {
                var p = parent.Length == 0 ? -1 : index[parent];
                var joint = new BvhImport.Joint {
                    Name = name, Parent = p,
                    Offset = Place( name ) - ( p < 0 ? Vector3.Zero : Place( parent ) ),
                    Channels = ["Xposition", "Yposition", "Zposition", "qx", "qy", "qz", "qw"],
                    First = motion.Joints.Count * 7,
                };
                index[name] = motion.Joints.Count;
                motion.Joints.Add( joint );
            }
            // Leg IK, when the file uses it (its IK bones move)
            var legIk = new Dictionary<string, List<Key>>();
            foreach( var side in new[] { "左", "右" } )
                if( keys.TryGetValue( $"{side}足ＩＫ", out var ik ) && ik.Any( k => k.Move.LengthSquared() > 1e-6f || k.Turn.W < 0.9999f ) ) legIk[side] = ik;

            for( var f = 0; f <= last; f++ ) {
                var numbers = new float[motion.Joints.Count * 7];
                var turns = new Quaternion[motion.Joints.Count];
                var moves = new Vector3[motion.Joints.Count];
                for( var j = 0; j < motion.Joints.Count; j++ ) {
                    var (move, turn) = keys.TryGetValue( motion.Joints[j].Name, out var list ) ? At( list, f ) : (Vector3.Zero, Quaternion.Identity);
                    (turns[j], moves[j]) = (turn, move);
                }
                foreach( var (side, ik) in legIk ) SolveLeg( motion, index, side, At( ik, f ), turns, moves );
                for( var j = 0; j < motion.Joints.Count; j++ ) {
                    var place = motion.Joints[j].Offset + moves[j];
                    var q = turns[j];
                    (numbers[j * 7], numbers[j * 7 + 1], numbers[j * 7 + 2]) = (place.X, place.Y, place.Z);
                    (numbers[j * 7 + 3], numbers[j * 7 + 4], numbers[j * 7 + 5], numbers[j * 7 + 6]) = (q.X, q.Y, q.Z, q.W);
                }
                motion.Frames.Add( numbers );
            }
            return motion;
        }

        /// <summary>World turns and places with these local turns and moves.</summary>
        private static (Quaternion[] Turns, Vector3[] Places) Pose( BvhImport.Motion motion, Quaternion[] turns, Vector3[] moves ) {
            var worldTurns = new Quaternion[turns.Length];
            var places = new Vector3[turns.Length];
            for( var j = 0; j < turns.Length; j++ ) {
                var joint = motion.Joints[j];
                var place = joint.Offset + moves[j];
                if( joint.Parent < 0 ) (worldTurns[j], places[j]) = (turns[j], place);
                else {
                    worldTurns[j] = Quaternion.Normalize( worldTurns[joint.Parent] * turns[j] );
                    places[j] = places[joint.Parent] + Vector3.Transform( place, worldTurns[joint.Parent] );
                }
            }
            return (worldTurns, places);
        }

        /// <summary>Bends a leg so its ankle reaches the IK bone (which hangs off the root) and turns the foot as it.</summary>
        private static void SolveLeg( BvhImport.Motion motion, Dictionary<string, int> index, string side, (Vector3 Move, Quaternion Turn) ik, Quaternion[] turns, Vector3[] moves ) {
            int hip = index[$"{side}足"], knee = index[$"{side}ひざ"], ankle = index[$"{side}足首"], root = index["全ての親"];
            var (worldTurns, places) = Pose( motion, turns, moves );
            var target = places[root] + Vector3.Transform( Place( $"{side}足首" ) + ik.Move, worldTurns[root] );
            float upper = Vector3.Distance( Place( $"{side}足" ), Place( $"{side}ひざ" ) ), lower = Vector3.Distance( Place( $"{side}ひざ" ), Place( $"{side}足首" ) );
            var from = places[hip];
            var reach = target - from;
            var length = Math.Clamp( reach.Length(), Math.Abs( upper - lower ) + 1e-3f, upper + lower - 1e-3f );
            var along = reach.LengthSquared() > 1e-10f ? Vector3.Normalize( reach ) : -Vector3.UnitY;
            // The knee goes forward: the hips' front
            var front = Vector3.Transform( Vector3.UnitZ, worldTurns[motion.Joints[hip].Parent] );
            var side2 = front - along * Vector3.Dot( front, along );
            side2 = side2.LengthSquared() > 1e-8f ? Vector3.Normalize( side2 ) : Vector3.UnitZ;
            var a = ( upper * upper - lower * lower + length * length ) / ( 2 * length );
            var h = MathF.Sqrt( Math.Max( 0, upper * upper - a * a ) );
            var kneeAt = from + along * a + side2 * h;
            var ankleAt = from + along * length;

            var parentTurn = worldTurns[motion.Joints[hip].Parent];
            var thighRest = Vector3.Transform( motion.Joints[knee].Offset, parentTurn );
            var thighTurn = PoseIk.FromTo( thighRest, kneeAt - from ) * parentTurn;
            var shinRest = Vector3.Transform( motion.Joints[ankle].Offset, thighTurn );
            var shinTurn = PoseIk.FromTo( shinRest, ankleAt - kneeAt ) * thighTurn;
            turns[hip] = Quaternion.Normalize( Quaternion.Inverse( parentTurn ) * thighTurn );
            turns[knee] = Quaternion.Normalize( Quaternion.Inverse( thighTurn ) * shinTurn );
            // The foot turns as the IK bone does (it hangs off the root)
            var footTurn = Quaternion.Normalize( worldTurns[root] * ik.Turn );
            turns[ankle] = Quaternion.Normalize( Quaternion.Inverse( shinTurn ) * footTurn );
        }
    }
}
