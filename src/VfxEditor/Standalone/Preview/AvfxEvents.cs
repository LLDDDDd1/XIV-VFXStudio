using System;
using System.Collections.Generic;
using System.Linq;
using VfxEditor.AvfxFormat;

namespace VfxEditor.Standalone.Preview {
    /// <summary>
    /// Events on an effect's timelines ("clips"). A trigger starts another timeline, which fades what is running, lets loops run
    /// out or ends the effect. The game pulls triggers too: number 0 is how a lasting effect is told to stop.
    /// </summary>
    public sealed partial class AvfxRuntime {
        private sealed record FadeOut( float Start, float Length, int Batch );
        private readonly List<FadeOut> Fades = [];
        private int Batch; // timelines started by a trigger are not faded by it
        private bool Ended;

        /// <summary>Triggers that do something.</summary>
        public IEnumerable<int> Triggers => File?.Main == null ? [] : File.Main.Schedulers.SelectMany( s => s.Triggers.Select( ( t, i ) => (t, i) ) )
            .Where( x => x.t.Enabled.Value != false && x.t.TimelineIdx.Value >= 0 ).Select( x => x.i ).Distinct().Order();

        /// <summary>Has parts that go on until something stops them.</summary>
        public bool Endless => Emitters.Any( e => !e.Dead && !e.Ended && e.Life < 0 ) || Timelines.Any( t => !t.Done && !t.Free && Int( t.Node.LoopEnd ) > Int( t.Node.LoopStart ) );

        public void Fire( int trigger ) {
            Batch++;
            foreach( var scheduler in File.Main.Schedulers )
                if( trigger >= 0 && trigger < scheduler.Triggers.Count && scheduler.Triggers[trigger] is { } item && item.Enabled.Value != false ) StartTimeline( File.Main, item.TimelineIdx.Value );
        }

        private void Run( AvfxTimelineClip clip, int batch ) {
            var data = clip.RawInts.Value;
            switch( clip.Type.Value ) {
                case ClipType.Trigger: Fire( data.X ); break;
                case ClipType.RandomTrigger: Fire( Rng.Next( Math.Min( data.X, data.Y ), Math.Max( data.X, data.Y ) + 1 ) ); break;
                case ClipType.Kill: Fades.Add( new( Time, Math.Max( 1, data.X ), batch ) ); break;
                case ClipType.End: Ended = true; break;
                case ClipType.UnlockLoopPoint:
                    foreach( var t in Timelines.Where( t => t.Batch < batch ) ) t.Free = true;
                    foreach( var e in Emitters.Where( e => !e.Free && Root( e ).Batch < batch ) ) {
                        e.Age = Wrap( e.Age, Int( e.Node.LoopStart ), Int( e.Node.LoopEnd ) );
                        e.Free = true;
                    }
                    foreach( var p in Particles.Where( p => !p.Free && p.Owner != null && Root( p.Owner ).Batch < batch ) ) {
                        if( p.Rate > 0 ) p.Age = Wrap( p.Age * p.Rate, Int( p.Node.LoopStart ), Int( p.Node.LoopEnd ) ) / p.Rate;
                        p.Free = true;
                    }
                    break;
            }
        }

        private static EmitterState Root( EmitterState e ) {
            while( e.Link != null ) e = e.Link.Parent;
            return e;
        }

        private float Faded( EmitterState e ) {
            if( Fades.Count == 0 || e == null ) return 1;
            var batch = Root( e ).Batch;
            return Fades.Where( f => f.Batch > batch ).Select( f => Math.Clamp( 1 - ( Time - f.Start ) / f.Length, 0, 1 ) ).DefaultIfEmpty( 1 ).Min();
        }

        /// <summary>Takes away what has faded.</summary>
        private void UpdateEvents() {
            if( Ended ) {
                Emitters.Clear();
                Particles.Clear();
                foreach( var t in Timelines ) t.Done = true;
            }
            if( Fades.Count == 0 ) return;
            foreach( var e in Emitters ) if( Faded( e ) <= 0 ) e.Dead = true;
            foreach( var p in Particles ) if( Faded( p.Owner ) <= 0 ) p.Dead = true;
            foreach( var t in Timelines ) if( Fades.Any( f => f.Batch > t.Batch && Time >= f.Start + f.Length ) ) t.Done = true;
        }
    }
}
