using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using VfxEditor.AvfxFormat;
using VfxEditor.Formats.AvfxFormat.Assign;
using VfxEditor.Parsing;
using VfxEditor.Standalone.Preview;
using static VfxEditor.AvfxFormat.Enums;

namespace VfxEditor.Standalone.Core {
    /// <summary>Where a light goes. BindId: follows that bind point of the character.</summary>
    public sealed record LightPlace( string Name, Vector3 At, int? BindId = null, bool OnPoint = false );

    /// <summary>
    /// Adds point lights the way the game's scenery does: a timeline starts them itself and the light holds its own position,
    /// so no emitter is needed to carry it.
    /// </summary>
    public sealed class EffectLights( AvfxFile file ) {
        private void Do( ICommand command ) => file.Command.AddAndExecute( command );

        private void Set<T>( AvfxBase part, ParsedSimpleBase<T> value, T next ) {
            if( !part.IsAssigned() ) Do( new AvfxAssignCommand( part, true ) );
            if( !Equals( value.Value, next ) ) Do( new ParsedSimpleCommand<T>( value, next ) );
        }

        private T New<T>( string path ) where T : AvfxNode {
            var before = EffectBatch.All( file ).ToHashSet();
            file.Import( path );
            return EffectBatch.All( file ).OfType<T>().First( n => !before.Contains( n ) );
        }

        /// <param name="always">Stays on until the effect is stopped, instead of as long as the rest lasts.</param>
        public List<AvfxNode> Add( IEnumerable<LightPlace> places, AvfxRuntime runtime, Vector3 color, float power, float range, bool always ) {
            var made = new List<AvfxNode>();
            file.Command.ExecuteAutomation( () => {
                var ends = file.Main.Timelines.SelectMany( t => t.Items ).Where( i => i.EmitterIdx.Value >= 0 ).Select( i => i.EndTime.Value ).ToList();
                var end = always || ends.Count == 0 || ends.Any( e => e < 0 ) ? -1 : ends.Max();
                foreach( var place in places.ToList() ) {
                    var binder = place.BindId is { } id ? BinderAt( id ) : null;
                    var local = place.OnPoint ? Vector3.Zero : Matrix4x4.Invert( runtime.FrameFor( binder, 0 ), out var inverse ) ? Vector3.Transform( place.At, inverse ) : place.At;
                    var light = New<AvfxEffector>( file.EffectorView.GetDefaultPath() );
                    new EffectBatch( file, [light] ).Light( local, color, power, range );
                    light.Renamed = place.Name;

                    var timeline = TimelineFor( binder );
                    Do( new UiTimelineItemAddCommand( timeline.ItemSplit ) );
                    var item = timeline.Items[^1];
                    Set( item.Enabled, item.Enabled.Parsed, true );
                    Set( item.StartTime, item.StartTime.Parsed, 0 );
                    Set( item.EndTime, item.EndTime.Parsed, end );
                    Set( item.BinderIdx, item.BinderIdx.Parsed, -2 ); // as in the game's own files
                    Set( item.EmitterIdx, item.EmitterIdx.Parsed, -1 );
                    Set( item.Platform, item.Platform.Parsed, 0 );
                    if( !item.EffectorIdx.IsAssigned() ) Do( new AvfxAssignCommand( item.EffectorIdx, true ) );
                    Do( new AvfxNodeSelectCommand<AvfxEffector>( item.EffectorSelect, light ) );
                    made.Add( light );
                }
            } );
            return made;
        }

        /// <summary>Lights have timelines to themselves, one for each thing they follow.</summary>
        private AvfxTimeline TimelineFor( AvfxBinder binder ) {
            var known = file.Main.Timelines.FirstOrDefault( t => t.Items.Count > 0 && t.BinderSelect.Selected == binder && t.Items.All( i => i.EmitterSelect.Selected == null && i.EffectorSelect.Selected != null ) );
            if( known != null ) return known;
            var timeline = New<AvfxTimeline>( file.TimelineView.GetDefaultPath() );
            Set( timeline.LoopStart, timeline.LoopStart.Parsed, 0 );
            if( binder != null ) Do( new AvfxNodeSelectCommand<AvfxBinder>( timeline.BinderSelect, binder ) );
            if( file.Main.Schedulers.FirstOrDefault() is { } scheduler ) new EffectLinks( file ).Slots( scheduler ).First( s => s.Accepts( timeline ) ).Connect( timeline );
            return timeline;
        }

        private AvfxBinder BinderAt( int id ) {
            var known = file.Main.Binders.FirstOrDefault( b => b.GetData() is AvfxBinderDataPoint && b.FollowingTargetOrientation.On() && b.PropStart.BindPointId.Value == id && b.PropStart.BindPointType.Value == BindPoint.Caster
                && b.PropStart.BindTargetPointType.Value == BindTargetPoint.ByName && !new[] { b.PropStart.Position.X, b.PropStart.Position.Y, b.PropStart.Position.Z }.Any( CurveEval.Has ) );
            if( known != null ) return known;
            var binder = New<AvfxBinder>( file.BinderView.GetDefaultPath() );
            Set( binder.FollowingTargetOrientation, binder.FollowingTargetOrientation.Parsed, ( bool? )null ); // on, as the game writes it
            Set( binder.Life, binder.Life.Parsed, -1 );
            Set( binder.PropStart.BindPointType, binder.PropStart.BindPointType.Parsed, BindPoint.Caster );
            Set( binder.PropStart.BindTargetPointType, binder.PropStart.BindTargetPointType.Parsed, BindTargetPoint.ByName );
            Set( binder.PropStart.BindPointId, binder.PropStart.BindPointId.Parsed, id );
            return binder;
        }

        /// <summary>Has the emitters follow a bind point of the character.</summary>
        public bool Attach( IEnumerable<AvfxEmitter> emitters, int id ) {
            var items = file.Main.Timelines.SelectMany( t => t.Items ).Where( i => i.EmitterSelect.Selected is { } e && emitters.Contains( e ) ).ToList();
            if( items.Count == 0 ) return false;
            file.Command.ExecuteAutomation( () => {
                var binder = BinderAt( id );
                foreach( var item in items ) {
                    if( !item.BinderIdx.IsAssigned() ) Do( new AvfxAssignCommand( item.BinderIdx, true ) );
                    Do( new AvfxNodeSelectCommand<AvfxBinder>( item.BinderSelect, binder ) );
                }
            } );
            return true;
        }
    }
}
