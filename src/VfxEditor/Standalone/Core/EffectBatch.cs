using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using VfxEditor.AvfxFormat;
using VfxEditor.Data.Command.ListCommands;
using VfxEditor.Formats.AvfxFormat.Assign;
using VfxEditor.Formats.AvfxFormat.Curve;
using VfxEditor.Parsing;
using VFXEditor.Formats.AvfxFormat.Curve;
using static VfxEditor.AvfxFormat.Enums;

namespace VfxEditor.Standalone.Core {
    /// <summary>Changes to several nodes of an effect at once. Each call is one undo step; what a node cannot do is skipped.</summary>
    public sealed class EffectBatch( AvfxFile file, IEnumerable<AvfxNode> nodes ) {
        private readonly List<AvfxNode> Nodes = [.. nodes.Distinct()];
        private int Changes;

        /// <summary>Every node of an effect, by kind, in file order.</summary>
        public static IEnumerable<AvfxNode> All( AvfxFile file ) => file.Main.Schedulers.Cast<AvfxNode>().Concat( file.Main.Timelines ).Concat( file.Main.Emitters ).Concat( file.Main.Particles )
            .Concat( file.Main.Effectors ).Concat( file.Main.Binders ).Concat( file.Main.Textures ).Concat( file.Main.Models );

        private void Do( ICommand command ) {
            file.Command.AddAndExecute( command );
            Changes++;
        }

        private bool Run( Action action ) {
            Changes = 0;
            file.Command.ExecuteAutomation( action );
            return Changes > 0;
        }

        private void Set<T>( ParsedSimpleBase<T> value, T next ) {
            if( !Equals( value.Value, next ) ) Do( new ParsedSimpleCommand<T>( value, next ) );
        }

        private void Assign( AvfxBase part ) {
            if( !part.IsAssigned() ) Do( new AvfxAssignCommand( part, true ) );
        }

        // ===== Movement =====

        private static (AvfxCurve3Axis Position, AvfxCurve3Axis Rotation, AvfxCurve3Axis Scale)? Transforms( AvfxNode node ) => node switch {
            AvfxParticle p => (p.Position, p.Rotation, p.Scale),
            AvfxEmitter e => (e.Position, e.Rotation, e.Scale),
            _ => null,
        };

        /// <summary>Moves by metres in each node's own space.</summary>
        public bool Move( Func<AvfxNode, Vector3> by ) => Run( () => Shift( by ) );

        private void Shift( Func<AvfxNode, Vector3> by ) {
            foreach( var node in Nodes ) if( Transforms( node ) is { } t ) Add( t.Position, by( node ), 0 );
        }

        /// <summary>Makes a new particle something to see: a glowing picture at chest height, facing the camera. For use inside another change.</summary>
        internal void Introduce() {
            foreach( var p in Nodes.OfType<AvfxParticle>() ) {
                var type = typeof( AvfxParticle ).BaseType!.GetField( "Type", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic )!.GetValue( p ) as Formats.AvfxFormat.Components.Enums.AvfxDataEnum<ParticleType>;
                type!.Parsed.Update( ParticleType.Quad );
                Set( p.DrawModeType.Parsed, DrawMode.Add );
                Set( p.CullingTypeType.Parsed, CullingType.None );
                Set( p.RotationDirectionBaseType.Parsed, RotationDirectionBase.CameraBillboard );
            }
            Shift( _ => Vector3.UnitY );
        }

        public bool Rotate( Vector3 degrees ) => Run( () => {
            foreach( var node in Nodes ) if( Transforms( node ) is { } t ) Add( t.Rotation, degrees * ( MathF.PI / 180 ), 0 );
        } );

        public bool Scale( Vector3 by ) => Run( () => {
            foreach( var node in Nodes ) if( Transforms( node ) is { } t ) Axes( t.Scale, by.X == by.Y && by.Y == by.Z, 1, ( axis, v ) => v * by[axis], axis => by[axis] != 1 );
        } );

        private void Add( AvfxCurve3Axis curve, Vector3 by, float rest ) => Axes( curve, false, rest, ( axis, v ) => v + by[axis], axis => MathF.Abs( by[axis] ) > 1e-6f );

        private void Axes( AvfxCurve3Axis curve, bool uniform, float rest, Func<int, float, float> change, Func<int, bool> changes ) {
            AvfxCurveData[] axes = [curve.X, curve.Y, curve.Z];
            if( !Enumerable.Range( 0, 3 ).Any( changes ) ) return;
            Assign( curve );
            var connect = curve.AxisConnectType.IsAssigned() ? curve.AxisConnectType.Value : AxisConnect3.None;
            if( connect != AxisConnect3.None && !uniform ) {
                // One axis drives others: give each its own keys before they part.
                var from = connect.ToString();
                var driver = "XYZ".IndexOf( from[0] );
                foreach( var c in from[2..] ) Replace( axes["XYZ".IndexOf( c )], axes[driver].Keys.Select( k => (k.Type.Value, k.Time.Value, k.Data.Value) ) );
                Set( curve.AxisConnectType.Parsed, AxisConnect3.None );
            }
            for( var i = 0; i < 3; i++ ) if( changes( i ) ) {
                var axis = i;
                if( axes[i].IsAssigned() && axes[i].Keys.Count > 0 ) Map( axes[i], k => k with { Z = change( axis, k.Z ) } );
                else if( !uniform || connect == AxisConnect3.None ) Replace( axes[i], [(KeyType.Linear, 0, new Vector3( 1, 1, change( axis, rest ) ))] );
            }
        }

        private void Map( AvfxCurveData curve, Func<Vector3, Vector3> change ) => Replace( curve, curve.Keys.Select( k => (k.Type.Value, k.Time.Value, change( k.Data.Value )) ) );

        private void Replace( AvfxCurveData curve, IEnumerable<(KeyType Type, int Time, Vector3 Data)> keys ) {
            var next = keys.Select( k => new AvfxCurveKey( curve, k.Type, k.Time, k.Data.X, k.Data.Y, k.Data.Z ) ).ToList();
            if( !curve.IsAssigned() ) Do( new AvfxAssignCommand( curve, true, recurse: true ) );
            Do( new ListSetCommand<AvfxCurveKey>( curve.Keys, next, curve.Cleanup ) );
        }

        // ===== Colour =====

        private static AvfxCurveColor ColorOf( AvfxNode node ) => node switch { AvfxParticle p => p.Color, AvfxEmitter e => e.Color, _ => null };

        /// <summary>Turns the hue (degrees) and multiplies saturation, brightness and opacity.</summary>
        public bool Recolor( float hue, float saturation, float brightness, float alpha ) => Run( () => {
            foreach( var color in Nodes.Select( ColorOf ).Where( c => c != null ) ) {
                if( hue != 0 || saturation != 1 ) {
                    if( color.RGB.IsAssigned() && color.RGB.Keys.Count > 0 ) Map( color.RGB, c => Hue( c, hue, saturation ) );
                }
                foreach( var (curve, by) in new[] { (color.Bri, brightness), (color.A, alpha) } ) if( by != 1 ) {
                    Assign( color );
                    if( curve.IsAssigned() && curve.Keys.Count > 0 ) Map( curve, k => k with { Z = k.Z * by } );
                    else Replace( curve, [(KeyType.Linear, 0, new Vector3( 1, 1, by ))] );
                }
            }
        } );

        /// <summary>Gives everything one colour.</summary>
        public bool Tint( Vector3 rgb ) => Run( () => {
            foreach( var color in Nodes.Select( ColorOf ).Where( c => c != null ) ) {
                Assign( color );
                Replace( color.RGB, [(KeyType.Linear, 0, rgb)] );
            }
        } );

        private static Vector3 Hue( Vector3 c, float hue, float saturation ) {
            float max = Math.Max( c.X, Math.Max( c.Y, c.Z ) ), min = Math.Min( c.X, Math.Min( c.Y, c.Z ) ), range = max - min;
            if( range < 1e-6f ) return c;
            var h = max == c.X ? ( c.Y - c.Z ) / range : max == c.Y ? 2 + ( c.Z - c.X ) / range : 4 + ( c.X - c.Y ) / range;
            h = ( ( h + hue / 60 ) % 6 + 6 ) % 6;
            range = Math.Min( range * saturation, max );
            float x = range * ( 1 - MathF.Abs( h % 2 - 1 ) ), low = max - range;
            var v = ( int )h switch { 0 => new Vector3( range, x, 0 ), 1 => new( x, range, 0 ), 2 => new( 0, range, x ), 3 => new( 0, x, range ), 4 => new( x, 0, range ), _ => new( range, 0, x ) };
            return v + new Vector3( low );
        }

        public bool Blend( DrawMode mode ) => Run( () => {
            foreach( var p in Nodes.OfType<AvfxParticle>() ) {
                Assign( p.DrawModeType );
                Set( p.DrawModeType.Parsed, mode );
            }
        } );

        // ===== Time =====

        /// <summary>Plays faster or slower: 2 = twice as fast.</summary>
        public bool Speed( float by ) => Run( () => {
            if( by is <= 0 or 1 || !float.IsFinite( by ) ) return;
            int Time( int t ) => Math.Clamp( ( int )MathF.Round( t / by ), 0, short.MaxValue );
            void Stretch( AvfxBase part, int depth ) {
                // A life of -1 means endless.
                if( part is AvfxLife life && life.IsAssigned() && life.Value.Value > 0 ) Set( life.Value.Parsed, MathF.Max( 1, life.Value.Value / by ) );
                if( part is AvfxCurveData curve ) {
                    if( curve.IsAssigned() && curve.Keys.Any( k => k.Time.Value > 0 ) )
                        Replace( curve, curve.Keys.Select( k => (k.Type.Value, Time( k.Time.Value ), k.Data.Value) ).ToList() );
                    return;
                }
                if( depth < 6 ) foreach( var child in Children( part ) ) if( child is not AvfxNode ) Stretch( child, depth + 1 );
            }
            foreach( var node in Nodes.Where( n => n is AvfxParticle or AvfxEmitter or AvfxEffector or AvfxBinder ) ) {
                Stretch( node, 0 );
                if( node is AvfxEmitter emitter && emitter.CreateInterval.IsAssigned() ) Map( emitter.CreateInterval, k => k with { Z = MathF.Max( 1, MathF.Round( k.Z / by ) ) } );
                if( node is AvfxParticle particle ) foreach( var uv in particle.UvSets ) Stretch( uv, 1 );
            }
            foreach( var item in Played() ) {
                Set( item.StartTime.Parsed, Time( item.StartTime.Value ) );
                if( item.EndTime.Value > 0 ) Set( item.EndTime.Parsed, Math.Max( 1, Time( item.EndTime.Value ) ) );
            }
        } );

        private static IEnumerable<AvfxBase> Children( AvfxBase part ) =>
            typeof( AvfxBase ).GetMethod( "GetChildren", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic )?.Invoke( part, null ) is IEnumerable<AvfxBase> children ? children.Where( c => c != null ) : [];

        /// <summary>Timeline entries that start the selected emitters, or the ones that create the selected particles.</summary>
        private IEnumerable<AvfxTimelineItem> Played() {
            var emitters = Nodes.OfType<AvfxEmitter>().Concat( file.Main.Emitters.Where( e => e.Particles.Any( i => Nodes.Contains( i.ParticleSelect.Selected ) ) ) ).ToHashSet();
            return file.Main.Timelines.SelectMany( t => t.Items ).Where( i => i.EmitterSelect.Selected is { } emitter && emitters.Contains( emitter ) );
        }

        /// <summary>Starts later (or earlier) by frames.</summary>
        public bool Delay( int frames ) => Run( () => {
            foreach( var item in Played() ) {
                var by = Math.Max( frames, -item.StartTime.Value );
                Set( item.StartTime.Parsed, item.StartTime.Value + by );
                if( item.EndTime.Value > 0 ) Set( item.EndTime.Parsed, item.EndTime.Value + by );
            }
        } );

        // ===== Structure =====

        /// <summary>The switches that let a node appear: where emitters create it or timelines start it.</summary>
        private static IEnumerable<AvfxBool> Switches( AvfxFile file, AvfxNode node ) =>
            file.Main.Emitters.SelectMany( e => e.Particles ).Where( i => i.ParticleSelect.Selected == node ).Select( i => i.Enabled )
                .Concat( file.Main.Emitters.SelectMany( e => e.Emitters ).Where( i => i.EmitterSelect.Selected == node ).Select( i => i.Enabled ) )
                .Concat( file.Main.Timelines.SelectMany( t => t.Items ).Where( i => i.EmitterSelect.Selected == node || i.EffectorSelect.Selected == node ).Select( i => i.Enabled ) )
                .Concat( file.Main.Schedulers.SelectMany( s => s.Items ).Where( i => i.TimelineSelect.Selected == node ).Select( i => i.Enabled ) );

        /// <summary>Whether a node can appear; null when nothing starts it (textures, binders…).</summary>
        public static bool? Visible( AvfxFile file, AvfxNode node ) => Switches( file, node ).ToList() is { Count: > 0 } all ? all.Any( s => s.Value != false && s.IsAssigned() ) : null;

        public bool Show( bool visible ) => Run( () => {
            foreach( var value in Nodes.SelectMany( n => Switches( file, n ) ) ) {
                if( visible ) Assign( value );
                if( ( value.Value != false && value.IsAssigned() ) != visible ) Do( new ParsedSimpleCommand<bool?>( value.Parsed, visible ) );
            }
        } );

        /// <summary>Removes the nodes and the entries that started them.</summary>
        public bool Delete() => Run( () => {
            var gone = Nodes.ToHashSet();
            foreach( var emitter in file.Main.Emitters.Where( e => !gone.Contains( e ) ) ) {
                foreach( var item in emitter.Particles.Where( i => i.ParticleSelect.Selected is { } s && gone.Contains( s ) ).ToList() ) Do( new AvfxItemSplitViewRemoveCommand<AvfxEmitterItem>( emitter.ParticleSplit, emitter.Particles, item ) );
                foreach( var item in emitter.Emitters.Where( i => i.EmitterSelect.Selected is { } s && gone.Contains( s ) ).ToList() ) Do( new AvfxItemSplitViewRemoveCommand<AvfxEmitterItem>( emitter.EmitterSplit, emitter.Emitters, item ) );
            }
            foreach( var timeline in file.Main.Timelines.Where( t => !gone.Contains( t ) ) )
                foreach( var item in timeline.Items.Where( i => i.EmitterSelect.Selected is { } s && gone.Contains( s ) ).ToList() ) Do( new UiTimelineItemRemoveCommand( timeline.ItemSplit, item ) );
            foreach( var node in Nodes ) {
                ICommand remove = node switch {
                    AvfxTimeline n => new AvfxNodeViewRemoveCommand<AvfxTimeline>( file.TimelineView, file.TimelineView.GetGroup(), n ),
                    AvfxEmitter n => new AvfxNodeViewRemoveCommand<AvfxEmitter>( file.EmitterView, file.EmitterView.GetGroup(), n ),
                    AvfxParticle n => new AvfxNodeViewRemoveCommand<AvfxParticle>( file.ParticleView, file.ParticleView.GetGroup(), n ),
                    AvfxEffector n => new AvfxNodeViewRemoveCommand<AvfxEffector>( file.EffectorView, file.EffectorView.GetGroup(), n ),
                    AvfxBinder n => new AvfxNodeViewRemoveCommand<AvfxBinder>( file.BinderView, file.BinderView.GetGroup(), n ),
                    AvfxTexture n => new AvfxNodeViewRemoveCommand<AvfxTexture>( file.TextureView, file.TextureView.GetGroup(), n ),
                    AvfxModel n => new AvfxNodeViewRemoveCommand<AvfxModel>( file.ModelView, file.ModelView.GetGroup(), n ),
                    _ => null, // schedulers stay
                };
                if( remove != null ) Do( remove );
            }
        } );

        internal static ICommand AddItem( AvfxTimeline timeline, AvfxTimelineItem item ) => new ListAddCommand<AvfxTimelineItem>( timeline.Items, item, ( i, add ) => {
            foreach( var select in new AvfxNodeSelect[] { i.BinderSelect, i.EmitterSelect, i.EffectorSelect } ) { if( add ) select.Enable(); else select.Disable(); }
            timeline.ItemSplit.UpdateIdx();
        } );

        /// <summary>Copies the nodes and has the copies appear where the originals do. Copies that belong together stay together.</summary>
        public List<AvfxNode> Duplicate() {
            var copies = new Dictionary<AvfxNode, AvfxNode>();
            Run( () => {
                // The order the file stores them in, so that emitters can be pointed at copied particles afterwards.
                foreach( var node in Nodes.Where( n => n is not AvfxScheduler ) ) {
                    var before = All( file ).ToHashSet();
                    using var stream = new MemoryStream();
                    node.Write( new BinaryWriter( stream ) );
                    stream.Position = 0;
                    file.Import( new BinaryReader( stream ), ( int )stream.Length, false, null );
                    Changes++;
                    copies[node] = All( file ).First( n => !before.Contains( n ) );
                }
                foreach( var emitter in file.Main.Emitters.ToList() ) {
                    var isCopy = copies.ContainsValue( emitter );
                    var isOriginal = copies.ContainsKey( emitter );
                    foreach( var (items, split, particles) in new[] { (emitter.Particles, emitter.ParticleSplit, true), (emitter.Emitters, emitter.EmitterSplit, false) } ) foreach( var item in items.ToList() ) {
                        AvfxNode used = particles ? item.ParticleSelect.Selected : item.EmitterSelect.Selected;
                        if( used == null || !copies.TryGetValue( used, out var copy ) ) continue;
                        var target = item;
                        if( isOriginal ) continue; // its copy creates the copies
                        if( !isCopy ) {
                            using var stream = new MemoryStream();
                            item.Write( new BinaryWriter( stream ) );
                            stream.Position = 0;
                            target = new AvfxEmitterItem( particles, emitter, true, ( int )stream.Length, new BinaryReader( stream ) );
                            if( particles ) target.ParticleSelect.Initialize(); else target.EmitterSelect.Initialize();
                            Do( new ListAddCommand<AvfxEmitterItem>( items, target, ( i, add ) => { if( add ) split.Enable( i ); else split.Disable( i ); split.UpdateIdx(); } ) );
                        }
                        if( particles ) Do( new AvfxNodeSelectCommand<AvfxParticle>( target.ParticleSelect, ( AvfxParticle )copy ) );
                        else Do( new AvfxNodeSelectCommand<AvfxEmitter>( target.EmitterSelect, ( AvfxEmitter )copy ) );
                    }
                }
                foreach( var timeline in file.Main.Timelines.ToList() ) {
                    if( copies.ContainsKey( timeline ) ) continue;
                    foreach( var item in timeline.Items.ToList() ) {
                        if( item.EmitterSelect.Selected is not { } used || !copies.TryGetValue( used, out var copy ) ) continue;
                        var target = item;
                        if( !copies.ContainsValue( timeline ) ) {
                            target = item.Copy();
                            Do( AddItem( timeline, target ) );
                        }
                        Do( new AvfxNodeSelectCommand<AvfxEmitter>( target.EmitterSelect, ( AvfxEmitter )copy ) );
                    }
                }
            } );
            return [.. copies.Values];
        }
    }
}
