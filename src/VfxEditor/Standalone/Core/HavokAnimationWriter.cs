using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using HkObject = VfxEditor.Standalone.Core.HavokTagFile.HkObject;
using HkList = VfxEditor.Standalone.Core.HavokTagFile.HkList;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// Writes keyframes into an animation binding as the game's own spline compression: straight segments between the frames
    /// that matter, 16-bit positions and 48-bit rotations (a combination the game's files use too).
    /// </summary>
    public static class HavokAnimationWriter {
        private const int BlockFrames = 255; // frames per block, besides the one shared with the next
        private const float PositionError = 0.0002f, RotationError = 0.0003f;

        /// <param name="frames">One pose per frame, 30 per second; one transform per track of the binding.</param>
        public static void Write( HkObject binding, BoneTransform[][] frames ) {
            var animation = binding.Get<HkObject>( "animation" );
            var tracks = Convert.ToInt32( animation["numberOfTransformTracks"] );
            if( frames.Length == 0 || frames.Any( f => f.Length != tracks ) ) throw new ArgumentException( "每帧的骨骼数必须和动作轨道一致 / one transform per track is needed" );
            if( frames.Length == 1 ) frames = [frames[0], frames[0]];
            if( frames.SelectMany( f => f ).Any( b => !float.IsFinite( b.Translation.LengthSquared() + b.Rotation.LengthSquared() + b.Scale.LengthSquared() ) ) ) throw new ArgumentException( "动作里有无效数值 / the animation holds invalid numbers" );
            // Opposite quaternions are the same rotation but do not blend.
            frames = [.. frames.Select( f => ( BoneTransform[] )f.Clone() )];
            for( var t = 0; t < tracks; t++ ) for( var f = 0; f < frames.Length; f++ ) {
                frames[f][t].Rotation = Quaternion.Normalize( frames[f][t].Rotation );
                if( f > 0 && Quaternion.Dot( frames[f - 1][t].Rotation, frames[f][t].Rotation ) < 0 ) frames[f][t].Rotation = -frames[f][t].Rotation;
            }
            var duration = ( frames.Length - 1 ) / 30f;
            animation.Set( "duration", duration );
            if( animation.Type == "hkaInterleavedUncompressedAnimation" ) {
                animation.Set( "transforms", new HkList( frames.SelectMany( f => f ).Select( b => ( object )new[] { b.Translation.X, b.Translation.Y, b.Translation.Z, 0, b.Rotation.X, b.Rotation.Y, b.Rotation.Z, b.Rotation.W, b.Scale.X, b.Scale.Y, b.Scale.Z, 0 } ) ) );
                return;
            }
            if( animation.Type != "hkaSplineCompressedAnimation" ) throw new NotSupportedException( animation.Type );

            var data = new MemoryStream();
            List<object> blocks = [], floats = [];
            for( var start = 0; start < frames.Length - 1; start += BlockFrames ) {
                var block = Block( frames[start..Math.Min( frames.Length, start + BlockFrames + 1 )] );
                blocks.Add( data.Length );
                floats.Add( ( long )block.Length );
                data.Write( block );
                while( data.Length % 16 != 0 ) data.WriteByte( 0 );
            }
            animation.Set( "numFrames", ( long )frames.Length );
            animation.Set( "numBlocks", ( long )blocks.Count );
            animation.Set( "maxFramesPerBlock", BlockFrames + 1L );
            animation.Set( "maskAndQuantizationSize", tracks * 4L );
            animation.Set( "blockDuration", BlockFrames / 30f );
            animation.Set( "blockInverseDuration", 30f / BlockFrames );
            animation.Set( "frameDuration", 1 / 30f );
            animation.Set( "blockOffsets", new HkList( blocks ) );
            animation.Set( "floatBlockOffsets", new HkList( floats ) );
            animation.Set( "data", data.ToArray() );
        }

        private sealed class Writer {
            public readonly MemoryStream Stream = new();
            public void Align( int width ) { while( Stream.Length % width != 0 ) Stream.WriteByte( 0 ); }
            public void Write( float value ) => Stream.Write( BitConverter.GetBytes( value ) );
            public void Write( ushort value ) => Stream.Write( BitConverter.GetBytes( value ) );
        }

        private static byte[] Block( BoneTransform[][] frames ) {
            var tracks = frames[0].Length;
            var w = new Writer();
            w.Stream.Write( new byte[tracks * 4] );
            var masks = new byte[tracks * 4];
            for( var t = 0; t < tracks; t++ ) {
                masks[t * 4] = 1 | 2 << 2 | 1 << 6;
                masks[t * 4 + 1] = Scalars( w, [.. frames.Select( f => f[t].Translation )], 0 );
                masks[t * 4 + 2] = Rotations( w, [.. frames.Select( f => f[t].Rotation )] );
                masks[t * 4 + 3] = Scalars( w, [.. frames.Select( f => f[t].Scale )], 1 );
            }
            var result = w.Stream.ToArray();
            masks.CopyTo( result, 0 );
            return result;
        }

        /// <summary>The fewest frames whose straight connections stay within an error of all the others.</summary>
        private static List<int> Keys( int count, Func<int, int, int, float> error, float limit ) {
            var keys = new List<int> { 0 };
            while( keys[^1] < count - 1 ) {
                int from = keys[^1], to = from + 1;
                while( to + 1 < count && Enumerable.Range( from + 1, to - from ).All( i => error( from, to + 1, i ) <= limit ) ) to++;
                keys.Add( to );
            }
            return keys;
        }

        private static void Knots( Writer w, List<int> keys ) {
            w.Write( ( ushort )( keys.Count - 1 ) );
            w.Stream.WriteByte( 1 ); // degree
            w.Stream.WriteByte( ( byte )keys[0] );
            foreach( var key in keys ) w.Stream.WriteByte( ( byte )key );
            w.Stream.WriteByte( ( byte )keys[^1] );
        }

        private static byte Scalars( Writer w, Vector3[] values, float identity ) {
            Vector3 low = values.Aggregate( Vector3.Min ), high = values.Aggregate( Vector3.Max );
            var mask = 0;
            for( var axis = 0; axis < 3; axis++ ) {
                if( high[axis] - low[axis] > 0.00002f ) mask |= 16 << axis;
                else if( MathF.Abs( low[axis] - identity ) > 0.000001f ) mask |= 1 << axis;
            }
            List<int> keys = null;
            if( ( mask & 0x70 ) != 0 ) {
                keys = Keys( values.Length, ( a, b, i ) => Vector3.Distance( Vector3.Lerp( values[a], values[b], ( i - a ) / ( float )( b - a ) ), values[i] ), PositionError );
                Knots( w, keys );
            }
            w.Align( 4 );
            for( var axis = 0; axis < 3; axis++ ) {
                if( ( mask & 1 << axis ) != 0 ) w.Write( low[axis] );
                else if( ( mask & 16 << axis ) != 0 ) { w.Write( low[axis] ); w.Write( high[axis] ); }
            }
            if( keys != null ) foreach( var key in keys ) for( var axis = 0; axis < 3; axis++ )
                if( ( mask & 16 << axis ) != 0 ) w.Write( ( ushort )MathF.Round( ( values[key][axis] - low[axis] ) / ( high[axis] - low[axis] ) * 65535 ) );
            w.Align( 4 );
            return ( byte )mask;
        }

        private static byte Rotations( Writer w, Quaternion[] values ) {
            static float Distance( Quaternion a, Quaternion b ) => ( a - b ).Length();
            var moving = values.Any( v => Distance( v, values[0] ) > 0.00005f );
            if( !moving && Distance( values[0], Quaternion.Identity ) < 0.00001f ) { w.Align( 4 ); return 0; }
            var keys = moving ? Keys( values.Length, ( a, b, i ) => Distance( Quaternion.Lerp( values[a], values[b], ( i - a ) / ( float )( b - a ) ), values[i] ), RotationError ) : [0];
            if( moving ) Knots( w, keys );
            w.Align( 2 );
            foreach( var key in keys ) {
                var q = new Vector4( values[key].X, values[key].Y, values[key].Z, values[key].W );
                var largest = Enumerable.Range( 0, 4 ).MaxBy( i => MathF.Abs( q[i] ) );
                var s = Enumerable.Range( 0, 4 ).Where( i => i != largest ).Select( i => ( int )Math.Clamp( MathF.Round( q[i] * 23169 + 16383 ), 0, 32767 ) ).ToArray();
                w.Write( ( ushort )( s[0] | ( largest & 1 ) << 15 ) );
                w.Write( ( ushort )( s[1] | ( largest >> 1 ) << 15 ) );
                w.Write( ( ushort )( s[2] | ( q[largest] < 0 ? 1 << 15 : 0 ) ) );
            }
            w.Align( 4 );
            return ( byte )( moving ? 0xf0 : 0x0f );
        }
    }
}
