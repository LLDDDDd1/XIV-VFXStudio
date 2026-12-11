using SharpDX.WIC;
using System;
using System.Collections.Generic;
using System.IO;
using VfxEditor.Standalone.Preview;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// An animated image (.gif) laid out as a sprite sheet: every frame as the viewer sees it, in rows, for a particle to step
    /// through. Read with Windows' own decoder (WIC); a GIF's frames are often only the part that changed, so they are laid one over another.
    /// </summary>
    public static class GifSheet {
        public sealed record Sheet( byte[] Png, int Columns, int Rows, int Count, int FramesEach, int Width, int Height );

        public static Sheet Read( string path, int largest = 2048 ) {
            using var factory = new ImagingFactory();
            using var decoder = new BitmapDecoder( factory, path, DecodeOptions.CacheOnLoad );
            var count = decoder.FrameCount;
            if( count < 1 ) throw new InvalidDataException( "没有画面¦No frames" );
            int width, height;
            using( var first = decoder.GetFrame( 0 ) ) (width, height) = (first.Size.Width, first.Size.Height);
            if( decoder.MetadataQueryReader is { } global ) {
                width = Math.Max( width, Number( global, "/logscrdesc/Width", width ) );
                height = Math.Max( height, Number( global, "/logscrdesc/Height", height ) );
            }

            var canvas = new byte[width * height * 4];
            var frames = new List<byte[]>();
            var delays = 0;
            for( var i = 0; i < count; i++ ) {
                using var frame = decoder.GetFrame( i );
                var meta = frame.MetadataQueryReader;
                var (left, top) = meta == null ? (0, 0) : (Number( meta, "/imgdesc/Left", 0 ), Number( meta, "/imgdesc/Top", 0 ));
                var disposal = meta == null ? 0 : Number( meta, "/grctlext/Disposal", 0 );
                delays += meta == null ? 10 : Math.Max( 2, Number( meta, "/grctlext/Delay", 10 ) ); // hundredths of a second; browsers treat 0–1 as 10
                var (w, h) = (frame.Size.Width, frame.Size.Height);
                using var converter = new FormatConverter( factory );
                converter.Initialize( frame, PixelFormat.Format32bppRGBA, BitmapDitherType.None, null, 0, BitmapPaletteType.Custom );
                var pixels = new byte[w * h * 4];
                converter.CopyPixels( pixels, w * 4 );

                var before = disposal == 3 ? ( byte[] )canvas.Clone() : null;
                for( var y = 0; y < h; y++ ) {
                    var cy = top + y;
                    if( cy < 0 || cy >= height ) continue;
                    for( var x = 0; x < w; x++ ) {
                        var cx = left + x;
                        if( cx < 0 || cx >= width ) continue;
                        var s = ( y * w + x ) * 4;
                        if( pixels[s + 3] == 0 ) continue; // GIF transparency: what was under it shows
                        Array.Copy( pixels, s, canvas, ( cy * width + cx ) * 4, 4 );
                    }
                }
                frames.Add( ( byte[] )canvas.Clone() );
                if( disposal == 2 ) { // back to nothing where this frame was
                    for( var y = Math.Max( 0, top ); y < Math.Min( height, top + h ); y++ )
                        Array.Clear( canvas, ( y * width + Math.Max( 0, left ) ) * 4, ( Math.Min( width, left + w ) - Math.Max( 0, left ) ) * 4 );
                }
                else if( disposal == 3 ) canvas = before;
            }

            // Rows of frames, as square as they go; shrunk when the sheet would be too large for a texture
            var columns = ( int )Math.Ceiling( Math.Sqrt( frames.Count ) );
            var rows = ( frames.Count + columns - 1 ) / columns;
            var scale = Math.Min( 1f, Math.Min( largest / ( float )( columns * width ), largest / ( float )( rows * height ) ) );
            var cellW = Math.Max( 4, ( int )( width * scale ) / 4 * 4 );
            var cellH = Math.Max( 4, ( int )( height * scale ) / 4 * 4 );
            var sheetW = cellW * columns;
            var sheetH = cellH * rows;
            var sheet = new byte[sheetW * sheetH * 4];
            for( var f = 0; f < frames.Count; f++ ) {
                var (ox, oy) = (f % columns * cellW, f / columns * cellH);
                for( var y = 0; y < cellH; y++ ) {
                    var sy = Math.Min( height - 1, ( int )( ( y + 0.5f ) * height / cellH ) );
                    for( var x = 0; x < cellW; x++ ) {
                        var sx = Math.Min( width - 1, ( int )( ( x + 0.5f ) * width / cellW ) );
                        Array.Copy( frames[f], ( sy * width + sx ) * 4, sheet, ( ( oy + y ) * sheetW + ox + x ) * 4, 4 );
                    }
                }
            }
            var framesEach = Math.Max( 1, ( int )MathF.Round( delays / ( float )frames.Count / 100f * SkillTimeline.FramesPerSecond ) );
            return new Sheet( FrameCapture.EncodePng( sheetW, sheetH, sheet ), columns, rows, frames.Count, framesEach, sheetW, sheetH );
        }

        private static int Number( MetadataQueryReader reader, string name, int otherwise ) {
            try {
                var value = reader.GetMetadataByName( name );
                return value == null ? otherwise : Convert.ToInt32( value );
            }
            catch( SharpDX.SharpDXException ) { return otherwise; }
        }
    }
}
