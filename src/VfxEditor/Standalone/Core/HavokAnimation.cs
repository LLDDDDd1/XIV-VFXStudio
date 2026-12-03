using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// A skeletal animation from a .pap, sampled at any time. Reads the game's spline-compressed animations and the
    /// uncompressed ones modding tools write. Spline layout from dlunch/FFXIVTools' MIT Havok adapter, via the offline
    /// glamour previewer's spline_animation.py.
    /// </summary>
    public sealed class HavokAnimation {
        public float Duration { get; }
        public bool Additive { get; }
        /// <summary>Skeleton bone index of each track.</summary>
        public int[] Bones { get; }

        private readonly BoneTransform[][] Frames;   // uncompressed
        private readonly byte[] Data;                // spline compressed
        private readonly int[] Offsets;
        private readonly int FrameCount, BlockFrames;
        private int CachedBlock = -1;
        private (Channel T, Channel R, Channel S)[] Block;

        private sealed record Channel( int Degree, float[] Knots, Vector4[] Controls ) {
            public static Channel Constant( Vector4 value ) => new( 0, null, [value] );
        }

        public HavokAnimation( HavokTagFile.HkObject binding ) {
            var animation = binding.Get<HavokTagFile.HkObject>( "animation" ) ?? throw new InvalidDataException( "Binding has no animation" );
            int Int( string name ) => Convert.ToInt32( animation[name] );
            Duration = animation.Get<float>( "duration" );
            Additive = Convert.ToInt32( binding["blendHint"] ) != 0;
            var tracks = Int( "numberOfTransformTracks" );
            Bones = [.. binding.List( "transformTrackToBoneIndices" ).Select( Convert.ToInt32 )];
            if( Bones.Length == 0 ) Bones = [.. Enumerable.Range( 0, tracks )];

            switch( animation.Type ) {
                case "hkaInterleavedUncompressedAnimation": {
                    var all = animation.List( "transforms" ).Cast<float[]>().Select( v => new BoneTransform {
                        Translation = new( v[0], v[1], v[2] ), Rotation = new( v[4], v[5], v[6], v[7] ), Scale = new( v[8], v[9], v[10] ),
                    } );
                    Frames = [.. all.Chunk( tracks )];
                    break;
                }
                case "hkaSplineCompressedAnimation":
                    Data = animation.Get<byte[]>( "data" ) ?? throw new InvalidDataException( "Animation has no data" );
                    Offsets = [.. animation.List( "blockOffsets" ).Select( Convert.ToInt32 )];
                    FrameCount = Int( "numFrames" );
                    BlockFrames = Int( "maxFramesPerBlock" ) - 1;
                    break;
                default: throw new NotSupportedException( $"Animation type {animation.Type}" );
            }
        }

        /// <summary>Local transforms by track at a time in seconds (clamped to the animation).</summary>
        public BoneTransform[] Sample( float seconds ) {
            var u = Duration > 0 ? Math.Clamp( seconds / Duration, 0, 1 ) : 0;
            var result = new BoneTransform[Bones.Length];
            if( Frames != null ) {
                var at = u * ( Frames.Length - 1 );
                var a = ( int )at;
                var b = Math.Min( a + 1, Frames.Length - 1 );
                for( var i = 0; i < result.Length; i++ ) result[i] = BoneTransform.Blend( Frames[a][i], Frames[b][i], at - a );
                return result;
            }
            var frame = u * ( FrameCount - 1 );
            var block = Math.Min( ( int )frame / BlockFrames, Offsets.Length - 1 );
            if( block != CachedBlock ) { Block = ReadBlock( block ); CachedBlock = block; }
            var local = frame - block * BlockFrames;
            for( var i = 0; i < result.Length; i++ ) {
                Vector4 t = Evaluate( Block[i].T, local ), r = Evaluate( Block[i].R, local ), s = Evaluate( Block[i].S, local );
                result[i] = new BoneTransform { Translation = new( t.X, t.Y, t.Z ), Rotation = Quaternion.Normalize( new( r.X, r.Y, r.Z, r.W ) ), Scale = new( s.X, s.Y, s.Z ) };
            }
            return result;
        }

        private static Vector4 Evaluate( Channel c, float time ) {
            if( c.Knots == null ) return c.Controls[0];
            var n = c.Controls.Length - 1;
            time = Math.Clamp( time, c.Knots[c.Degree], c.Knots[n + 1] );
            var span = n;
            while( span > c.Degree && c.Knots[span] > time ) span--;
            // de Boor
            Span<Vector4> work = stackalloc Vector4[c.Degree + 1];
            for( var i = 0; i <= c.Degree; i++ ) work[i] = c.Controls[span - c.Degree + i];
            for( var level = 1; level <= c.Degree; level++ ) {
                for( var j = c.Degree; j >= level; j-- ) {
                    var i = span - c.Degree + j;
                    var width = c.Knots[i + c.Degree - level + 1] - c.Knots[i];
                    work[j] = Vector4.Lerp( work[j - 1], work[j], width > 0 ? ( time - c.Knots[i] ) / width : 0 );
                }
            }
            return work[c.Degree];
        }

        private (Channel, Channel, Channel)[] ReadBlock( int index ) {
            var start = Offsets[index];
            var cursor = new Cursor( Data.AsMemory( start ) ) { Position = Bones.Length * 4 };
            var result = new (Channel, Channel, Channel)[Bones.Length];
            for( var i = 0; i < result.Length; i++ ) {
                byte packed = Data[start + i * 4], t = Data[start + i * 4 + 1], r = Data[start + i * 4 + 2], s = Data[start + i * 4 + 3];
                result[i] = (Scalars( cursor, t, packed & 3, 0 ), Rotations( cursor, r, ( packed >> 2 ) & 15 ), Scalars( cursor, s, packed >> 6, 1 ));
            }
            return result;
        }

        private sealed class Cursor( ReadOnlyMemory<byte> data ) {
            public int Position;
            public ReadOnlySpan<byte> Take( int count ) { Position += count; return data.Span.Slice( Position - count, count ); }
            public void Align( int width ) => Position = ( Position + width - 1 ) / width * width;
            public float Single() => BitConverter.ToSingle( Take( 4 ) );
        }

        private static (int Degree, float[] Knots, int Controls) Knots( Cursor c ) {
            var last = BitConverter.ToUInt16( c.Take( 2 ) );
            int degree = c.Take( 1 )[0];
            var knots = new float[last + degree + 2];
            var raw = c.Take( knots.Length );
            for( var i = 0; i < knots.Length; i++ ) knots[i] = raw[i];
            return (degree, knots, last + 1);
        }

        private static Channel Scalars( Cursor c, int mask, int quantization, float identity ) {
            if( quantization > 1 ) throw new NotSupportedException( $"Scalar quantization {quantization}" );
            var (degree, knots, count) = ( mask & 0x70 ) != 0 ? Knots( c ) : (0, null, 1);
            c.Align( 4 );
            var constant = new Vector4( identity );
            var dynamic = new List<(int Axis, float Low, float High)>();
            for( var axis = 0; axis < 3; axis++ ) {
                if( ( mask & ( 1 << axis ) ) != 0 ) constant[axis] = c.Single();
                else if( ( mask & ( 1 << ( axis + 4 ) ) ) != 0 ) dynamic.Add( (axis, c.Single(), c.Single()) );
            }
            var controls = new Vector4[count];
            Array.Fill( controls, constant );
            if( dynamic.Count > 0 ) {
                c.Align( 2 );
                for( var i = 0; i < count; i++ ) foreach( var (axis, low, high) in dynamic ) {
                    var u = quantization == 0 ? c.Take( 1 )[0] / 255f : BitConverter.ToUInt16( c.Take( 2 ) ) / 65535f;
                    controls[i][axis] = low + ( high - low ) * u;
                }
            }
            c.Align( 4 );
            return new Channel( degree, knots, controls );
        }

        private static Channel Rotations( Cursor c, int mask, int quantization ) {
            if( mask == 0 ) { c.Align( 4 ); return Channel.Constant( new( 0, 0, 0, 1 ) ); }
            var (align, size) = quantization switch { 0 => (4, 4), 1 => (1, 5), 2 => (2, 6), 5 => (4, 16), _ => throw new NotSupportedException( $"Rotation quantization {quantization}" ) };
            var (degree, knots, count) = ( mask & 0xf0 ) != 0 ? Knots( c ) : (0, null, 1);
            c.Align( align );
            var controls = new Vector4[count];
            for( var i = 0; i < count; i++ ) controls[i] = Decode( c.Take( size ), quantization );
            c.Align( 4 );
            return new Channel( degree, knots, controls );
        }

        private static Vector4 Decode( ReadOnlySpan<byte> b, int quantization ) {
            switch( quantization ) {
                case 0: { // POLAR32
                    var v = BitConverter.ToUInt32( b );
                    var angular = ( int )( v & 0x3ffff );
                    var radial = ( ( v >> 18 ) & 1023 ) / 1023f;
                    var row = ( int )MathF.Sqrt( angular );
                    var theta = row / 511f * ( MathF.PI / 2 );
                    var phi = row == 0 ? 0 : ( angular - row * row ) / ( 2f * row ) * ( MathF.PI / 2 );
                    var w = 1 - radial * radial;
                    var length = MathF.Sqrt( MathF.Max( 0, 1 - w * w ) );
                    float Sign( int i ) => ( v & ( 1u << ( 28 + i ) ) ) != 0 ? -1 : 1;
                    return new( MathF.Sin( theta ) * MathF.Cos( phi ) * length * Sign( 0 ), MathF.Sin( theta ) * MathF.Sin( phi ) * length * Sign( 1 ), MathF.Cos( theta ) * length * Sign( 2 ), w * Sign( 3 ) );
                }
                case 1: { // THREECOMP40
                    var stored = new Vector3( ( b[0] | b[1] << 8 ) & 4095, ( ( b[1] | b[2] << 8 ) >> 4 ) & 4095, ( b[3] | b[4] << 8 ) & 4095 );
                    return SmallestThree( ( stored - new Vector3( 2047 ) ) / 2895, ( b[4] >> 4 ) & 3, ( b[4] & 64 ) != 0 );
                }
                case 2: { // THREECOMP48
                    int x = BitConverter.ToUInt16( b ), y = BitConverter.ToUInt16( b[2..] ), z = BitConverter.ToUInt16( b[4..] );
                    var stored = new Vector3( x & 32767, y & 32767, z & 32767 );
                    return SmallestThree( ( stored - new Vector3( 16383 ) ) / 23169, ( ( x >> 15 ) & 1 ) | ( ( y >> 14 ) & 2 ), ( z & 32768 ) != 0 );
                }
                default:
                    return new( BitConverter.ToSingle( b ), BitConverter.ToSingle( b[4..] ), BitConverter.ToSingle( b[8..] ), BitConverter.ToSingle( b[12..] ) );
            }
        }

        private static Vector4 SmallestThree( Vector3 s, int missing, bool negative ) {
            var m = MathF.Sqrt( MathF.Max( 0, 1 - s.LengthSquared() ) ) * ( negative ? -1 : 1 );
            return missing switch { 0 => new( m, s.X, s.Y, s.Z ), 1 => new( s.X, m, s.Y, s.Z ), 2 => new( s.X, s.Y, m, s.Z ), _ => new( s.X, s.Y, s.Z, m ) };
        }
    }
}
