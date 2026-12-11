using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace VfxEditor.Standalone {
    /// <summary>
    /// Where a frame's time goes, for --profile: each part adds up its time, and the averages and worst frames are
    /// written to the log at the end. Off, it costs a field read.
    /// </summary>
    public static class FrameProfile {
        public static bool On;
        private static readonly Dictionary<string, (double Total, double Worst, int Count)> Parts = [];
        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private static int Frames;
        private static double FrameStart = -1, FrameTotal, FrameWorst;
        private static readonly List<double> FrameTimes = [];

        public static long Now => Clock.ElapsedTicks;

        public static void Add( string part, long since ) {
            if( !On ) return;
            var ms = ( Clock.ElapsedTicks - since ) * 1000.0 / Stopwatch.Frequency;
            var (total, worst, count) = Parts.GetValueOrDefault( part );
            Parts[part] = (total + ms, Math.Max( worst, ms ), count + 1);
            if( ms > 8 ) ThisFrame.Add( $"{part.Trim()} {ms:0.0}" );
        }

        private static readonly List<string> ThisFrame = [];
        private static readonly List<string> Slow = [];

        public static void Time( string part, Action action ) {
            if( !On ) { action(); return; }
            var start = Now;
            try { action(); }
            finally { Add( part, start ); }
        }

        /// <summary>Called at the start of every frame.</summary>
        public static void Frame() {
            if( !On ) return;
            var now = Clock.Elapsed.TotalMilliseconds;
            if( FrameStart >= 0 ) {
                var ms = now - FrameStart;
                // The first frames load the game data; they are not what playing costs
                if( Frames > 30 ) { FrameTotal += ms; FrameWorst = Math.Max( FrameWorst, ms ); FrameTimes.Add( ms ); }
                if( ms > 25 ) Slow.Add( $"  slow frame {Frames}: {ms:0.0} ms  ({string.Join( ", ", ThisFrame )})" );
                Frames++;
                if( Frames == 31 ) Parts.Clear();
            }
            FrameStart = now;
            ThisFrame.Clear();
        }

        public static string Report() {
            var counted = Math.Max( 1, FrameTimes.Count );
            var sorted = FrameTimes.OrderBy( t => t ).ToList();
            double P( double q ) => sorted.Count == 0 ? 0 : sorted[Math.Min( sorted.Count - 1, ( int )( sorted.Count * q ) )];
            var lines = new List<string> {
                $"frames {FrameTimes.Count}: average {FrameTotal / counted:0.00} ms ({1000 / Math.Max( 0.01, FrameTotal / counted ):0} fps), median {P( 0.5 ):0.00}, 95% {P( 0.95 ):0.00}, worst {FrameWorst:0.00}, over 18 ms (a missed 60 Hz frame): {FrameTimes.Count( t => t > 18 )}, over 34 ms: {FrameTimes.Count( t => t > 34 )}",
            };
            foreach( var (part, (total, worst, count)) in Parts.OrderByDescending( p => p.Value.Total ) )
                lines.Add( $"  {part,-28} {total / counted,8:0.000} ms/frame   worst {worst,8:0.00}   x{count / ( double )counted:0.#}" );
            lines.AddRange( Slow.Take( 40 ) );
            return string.Join( "\n", lines );
        }
    }
}
