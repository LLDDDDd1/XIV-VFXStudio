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

        /// <summary>Gives curves new keys, all as one change that undoes together.</summary>
        public static bool SetKeys( AvfxFile file, IEnumerable<(AvfxCurveData Curve, List<(KeyType Type, int Time, Vector3 Data)> Keys)> changes ) {
            var batch = new EffectBatch( file, [] );
            return batch.Run( () => {
                foreach( var (curve, keys) in changes ) batch.Replace( curve, keys.OrderBy( k => k.Time ) );
            } );
        }

        // ===== Movement =====

        /// <summary>The curves that place a node; a binder's are those of its start.</summary>
        public static (AvfxCurve3Axis Position, AvfxCurve3Axis Rotation, AvfxCurve3Axis Scale)? Transforms( AvfxNode node ) => node switch {
            AvfxParticle p => (p.Position, p.Rotation, p.Scale),
            AvfxEmitter e => (e.Position, e.Rotation, e.Scale),
            AvfxEffector e when e.GetData() is AvfxEffectorDataPointLight light => (light.Position, light.Rotation, null),
            AvfxBinder b => (b.PropStart.Position, null, null),
            _ => null,
        };

        /// <summary>A curve's value at the first frame (its first key, or what it rests at), or at a frame of its own.</summary>
        public static Vector3 Rest( AvfxCurve3Axis curve, float rest, int? time = null ) {
            float At( AvfxCurveData axis, float rest ) => !axis.IsAssigned() || axis.Keys.Count == 0 ? rest : time is { } t ? Preview.CurveEval.Eval( axis, t, rest ) : axis.Keys[0].Data.Value.Z;
            if( curve == null || !curve.IsAssigned() ) return new( rest );
            AvfxCurveData[] axes = [curve.X, curve.Y, curve.Z];
            var v = new Vector3( At( curve.X, rest ), At( curve.Y, rest ), At( curve.Z, rest ) );
            var connect = curve.AxisConnectType.IsAssigned() ? curve.AxisConnectType.Value : AxisConnect3.None;
            if( connect != AxisConnect3.None && connect.ToString() is var name && name.Length > 2 ) {
                var driver = At( axes["XYZ".IndexOf( name[0] )], rest );
                foreach( var c in name[2..] ) v["XYZ".IndexOf( c )] = driver;
            }
            return v;
        }

        /// <summary>Moves by metres in each node's own space.</summary>
        public bool Move( Func<AvfxNode, Vector3> by ) => Run( () => Shift( by ) );

        private void Shift( Func<AvfxNode, Vector3> by ) {
            foreach( var node in Nodes ) if( Transforms( node ) is { } t ) Keyed( node, () => Add( t.Position, by( node ), 0 ) );
        }

        // ===== Auto key =====
        // With auto key on, moving, turning and sizing in the preview change the value at the frame shown (a key there,
        // added if needed) instead of the whole curve alike, as Blender and After Effects record.
        private int? KeyTime;

        private void Keyed( AvfxNode node, Action change ) {
            KeyTime = Playback.AutoKey && Playback.LocalFrame( node ) is { } frame ? frame : null;
            if( Playback.AutoKey && KeyTime == null ) Playback.Say( "自动关键帧：它在这一帧不在场，所以改的是整条曲线（把时间移到它出现的时候再改）¦Auto key: it is not there at this frame, so the whole curve changed (move to when it shows)" );
            try { change(); }
            finally { KeyTime = null; }
        }

        /// <summary>The axis with its value at the key time changed: the key there, or a new one (a first one keeps the old value at the start).</summary>
        private void KeyAt( AvfxCurveData axis, int time, float rest, Func<float, float> change ) {
            var keys = axis.IsAssigned() ? axis.Keys.Select( k => (Type: k.Type.Value, Time: ( int )k.Time.Value, Data: k.Data.Value) ).ToList() : [];
            var now = keys.Count == 0 ? rest : Preview.CurveEval.Eval( axis, time, rest );
            var there = keys.FindIndex( k => k.Time == time );
            if( there >= 0 ) keys[there] = keys[there] with { Data = keys[there].Data with { Z = change( now ) } };
            else {
                if( keys.Count == 0 && time > 0 ) keys.Add( (KeyType.Linear, 0, new Vector3( 1, 1, now )) );
                var next = keys.FindIndex( k => k.Time > time );
                keys.Add( (next >= 0 ? keys[next].Type : keys.Count > 0 ? keys[^1].Type : KeyType.Linear, time, new Vector3( 1, 1, change( now ) )) );
            }
            Replace( axis, keys.OrderBy( k => k.Time ) );
        }

        /// <summary>Fills in a new point light. For use inside another change.</summary>
        internal void Light( Vector3 position, Vector3 color, float power, float range ) {
            foreach( var light in Nodes.OfType<AvfxEffector>().Select( e => e.GetData() ).OfType<AvfxEffectorDataPointLight>() ) {
                static (KeyType, int, Vector3)[] One( float value ) => [(KeyType.Linear, 0, new Vector3( 1, 1, value ))];
                Assign( light.Position );
                Assign( light.Color );
                Replace( light.Position.X, One( position.X ) );
                Replace( light.Position.Y, One( position.Y ) );
                Replace( light.Position.Z, One( position.Z ) );
                Replace( light.Color.RGB, [(KeyType.Linear, 0, color)] );
                Replace( light.Color.Bri, One( power ) );
                Replace( light.DistanceScale, One( range ) );
            }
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

        /// <summary>Sends each node round a circle; several start evenly spread over it when asked.</summary>
        public bool Circle( Orbit orbit, bool spread = false ) => Run( () => {
            var moving = Nodes.Where( n => Transforms( n ) != null ).ToList();
            var start = orbit.Start;
            try {
                foreach( var node in moving ) {
                    var position = Transforms( node )!.Value.Position;
                    Assign( position );
                    foreach( var command in CurveShapes.Apply( orbit, position.X, position.Y, position.Z, position.AxisConnectType ) ) Do( command );
                    if( spread ) orbit.Start += 360f / moving.Count;
                }
            }
            finally { orbit.Start = start; }
        } );

        public bool Rotate( Vector3 degrees ) => Run( () => {
            foreach( var node in Nodes ) if( Transforms( node ) is { Rotation: not null } t ) Keyed( node, () => Add( t.Rotation, degrees * ( MathF.PI / 180 ), 0 ) );
        } );

        public bool Scale( Vector3 by ) => Run( () => {
            foreach( var light in Nodes.OfType<AvfxEffector>().Select( e => e.GetData() ).OfType<AvfxEffectorDataPointLight>() ) if( by.X != 1 ) {
                if( light.DistanceScale.IsAssigned() && light.DistanceScale.Keys.Count > 0 ) Map( light.DistanceScale, k => k with { Z = k.Z * by.X } );
                else Replace( light.DistanceScale, [(KeyType.Linear, 0, new Vector3( 1, 1, by.X ))] );
            }
            foreach( var node in Nodes ) if( Transforms( node ) is { Scale: not null } t ) Keyed( node, () => Axes( t.Scale, by.X == by.Y && by.Y == by.Z, 1, ( axis, v ) => v * by[axis], axis => by[axis] != 1 ) );
        } );

        /// <summary>Adds the same xyz to every key of position (0), rotation in degrees (1) or scale (2), all frames alike.</summary>
        public bool AddToKeys( int what, Vector3 by ) => Run( () => {
            foreach( var node in Nodes ) if( Transforms( node ) is { } t ) Keyed( node, () => { // with auto key: at the frame shown
                if( what == 0 ) Add( t.Position, by, 0 );
                else if( what == 1 ) { if( t.Rotation != null ) Add( t.Rotation, by * ( MathF.PI / 180 ), 0 ); }
                else if( t.Scale != null ) Add( t.Scale, by, 1 );
            } );
        } );

        /// <summary>Adds the same to every key of single curves, or gives them a first key; with auto key on, at the frame shown.</summary>
        /// <param name="curves">Each with its node, the property it is part of (or itself) and what it is worth without keys.</param>
        /// <param name="at">The frame a curve is to change at, or null for all of it.</param>
        /// <param name="whole">All frames alike, auto key or not.</param>
        public bool AddToCurves( IEnumerable<(AvfxNode Node, AvfxBase Property, AvfxCurveData Curve, float Unkeyed)> curves, float by, Func<AvfxNode, AvfxCurveData, int?> at = null, bool whole = false ) => Run( () => {
            foreach( var (node, property, curve, rest) in curves ) {
                Assign( property );
                Keyed( node, () => {
                    if( ( whole ? null : KeyTime ?? at?.Invoke( node, curve ) ) is { } time ) KeyAt( curve, time, rest, v => v + by );
                    else if( curve.IsAssigned() && curve.Keys.Count > 0 ) Map( curve, k => k with { Z = k.Z + by } );
                    else Replace( curve, [(KeyType.Linear, 0, new Vector3( 1, 1, rest + by ))] );
                } );
            }
        } );

        /// <summary>A key at a frame, with the value the curve has there.</summary>
        public bool AddKeys( IEnumerable<(AvfxNode Node, AvfxBase Property, AvfxCurveData Curve, float Unkeyed)> curves, int time ) => Run( () => {
            foreach( var (_, property, curve, rest) in curves ) {
                Assign( property );
                if( !curve.IsColor ) { KeyAt( curve, time, rest, v => v ); continue; }
                var keys = curve.IsAssigned() ? curve.Keys.Select( k => (Type: k.Type.Value, Time: ( int )k.Time.Value, Data: k.Data.Value) ).ToList() : [];
                if( keys.Any( k => k.Time == time ) ) continue;
                if( keys.Count == 0 && time > 0 ) keys.Add( (KeyType.Linear, 0, Vector3.One) );
                keys.Add( (KeyType.Linear, time, keys.Count == 0 ? Vector3.One : Preview.CurveEval.EvalColor( curve, time, Vector3.One )) );
                Replace( curve, keys.OrderBy( k => k.Time ) );
            }
        } );

        /// <summary>Sets where the selected things stop: the end frame of the timeline entries that play them, and their life when asked.</summary>
        public bool End( int endFrame, float life ) => Run( () => {
            if( endFrame >= 0 ) foreach( var item in Played() ) Set( item.EndTime.Parsed, Math.Max( endFrame, item.StartTime.Value ) );
            if( life >= 0 ) foreach( var node in Nodes ) {
                var at = node switch { AvfxParticle p => p.Life, AvfxEmitter e => e.Life, _ => null };
                if( at == null ) continue;
                if( !at.IsAssigned() ) Do( new AvfxAssignCommand( at, true ) );
                Set( at.Value.Parsed, life );
            }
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
                if( KeyTime is { } time ) {
                    // Axes another drives follow it; only an axis of its own gets a key
                    if( !uniform || connect == AxisConnect3.None || !connect.ToString()[2..].Contains( "XYZ"[i] ) ) KeyAt( axes[i], time, rest, v => change( axis, v ) );
                    continue;
                }
                if( axes[i].IsAssigned() && axes[i].Keys.Count > 0 ) Map( axes[i], k => k with { Z = change( axis, k.Z ) } );
                // No keys yet: the axis gets one (with the axes joined, each one no other axis drives, so a new curve changes too)
                else if( !uniform || connect == AxisConnect3.None || !connect.ToString()[2..].Contains( "XYZ"[i] ) ) Replace( axes[i], [(KeyType.Linear, 0, new Vector3( 1, 1, change( axis, rest ) ))] );
            }
        }

        private void Map( AvfxCurveData curve, Func<Vector3, Vector3> change ) => Replace( curve, curve.Keys.Select( k => (k.Type.Value, k.Time.Value, change( k.Data.Value )) ) );

        private void Replace( AvfxCurveData curve, IEnumerable<(KeyType Type, int Time, Vector3 Data)> keys ) {
            var next = keys.Select( k => new AvfxCurveKey( curve, k.Type, k.Time, k.Data.X, k.Data.Y, k.Data.Z ) ).ToList();
            if( !curve.IsAssigned() ) Do( new AvfxAssignCommand( curve, true, recurse: true ) );
            Do( new ListSetCommand<AvfxCurveKey>( curve.Keys, next, curve.Cleanup ) );
        }

        // ===== Sprite sheets =====

        /// <summary>Frames a particle lives, or a fallback when its life is not set.</summary>
        public static int LifeOf( AvfxParticle p, int fallback = 60 ) => p.Life.IsAssigned() && p.Life.Value.IsAssigned() && p.Life.Value.Value > 0 ? ( int )MathF.Ceiling( p.Life.Value.Value ) : fallback;

        /// <summary>
        /// Plays a sprite sheet on each particle's first texture: its UV set shows one cell at a time (scale = one cell),
        /// and the scroll steps to the next cell every few frames, left to right and then down. With loop it starts over
        /// until the particle's life ends.
        /// </summary>
        public bool Flipbook( int columns, int rows, int count, int framesEach, bool loop ) => Run( () => {
            columns = Math.Max( 1, columns );
            rows = Math.Max( 1, rows );
            count = Math.Clamp( count <= 0 ? columns * rows : count, 1, columns * rows );
            framesEach = Math.Max( 1, framesEach );
            foreach( var p in Nodes.OfType<AvfxParticle>() ) {
                var tc1 = p.TC1;
                var index = tc1.UvSetIdx.IsAssigned() ? Math.Clamp( tc1.UvSetIdx.Value, 0, 3 ) : 0;
                while( p.UvSets.Count <= index ) Do( new AvfxItemSplitViewAddCommand<AvfxParticleUvSet>( p.UvView, p.UvSets ) );
                Assign( tc1 );
                Assign( tc1.UvSetIdx );
                Set( tc1.UvSetIdx.Parsed, index );
                var uv = p.UvSets[index];
                Assign( uv.Scale );
                Assign( uv.Scale.AxisConnectType );
                Set( uv.Scale.AxisConnectType.Parsed, AxisConnect2.None );
                Replace( uv.Scale.X, [(KeyType.Linear, 0, new Vector3( 1, 1, 1f / columns ))] );
                Replace( uv.Scale.Y, [(KeyType.Linear, 0, new Vector3( 1, 1, 1f / rows ))] );
                Assign( uv.Scroll );
                Assign( uv.Scroll.AxisConnectType );
                Set( uv.Scroll.AxisConnectType.Parsed, AxisConnect2.None );
                var end = loop ? Math.Max( LifeOf( p ), count * framesEach ) : count * framesEach;
                var xs = new List<(KeyType, int, Vector3)>();
                var ys = new List<(KeyType, int, Vector3)>();
                for( int frame = 0, i = 0; frame < end; frame += framesEach, i++ ) {
                    var cell = i % count;
                    // Cell centre minus the texture centre: the UV set scales about the middle, then scrolls
                    xs.Add( (KeyType.Step, frame, new Vector3( 1, 1, ( cell % columns + 0.5f ) / columns - 0.5f )) );
                    ys.Add( (KeyType.Step, frame, new Vector3( 1, 1, ( cell / columns + 0.5f ) / rows - 0.5f )) );
                    if( !loop && i == count - 1 ) break;
                }
                Replace( uv.Scroll.X, xs );
                Replace( uv.Scroll.Y, ys );
            }
        } );

        // ===== Colour =====

        public static AvfxCurveColor ColorOf( AvfxNode node ) => node switch { AvfxParticle p => p.Color, AvfxEmitter e => e.Color, AvfxEffector { } e => e.GetData() switch { AvfxEffectorDataPointLight l => l.Color, AvfxEffectorDataDirectionalLight l => l.Color, _ => null }, _ => null };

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

        public static IEnumerable<AvfxBase> Children( AvfxBase part ) =>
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

        /// <summary>Moves what loops by frames without changing its form; several nodes each by that much more than the one before.</summary>
        public bool Offset( int frames ) => Run( () => {
            void Turn( AvfxBase part, int by, int depth ) {
                if( part is AvfxCurveData curve ) {
                    if( curve.IsAssigned() && curve.Keys.Count > 1 && CurveShapes.Loops( curve ) ) foreach( var command in CurveShapes.Offset( curve, by, curve.Keys[0].Time.Value, curve.Keys[^1].Time.Value ) ) Do( command );
                }
                else if( depth < 6 ) foreach( var child in Children( part ) ) if( child is not AvfxNode ) Turn( child, by, depth + 1 );
            }
            var moving = Nodes.Where( n => n is AvfxParticle or AvfxEmitter or AvfxEffector or AvfxBinder ).ToList();
            for( var i = 0; i < moving.Count; i++ ) {
                var by = frames * ( moving.Count == 1 ? 1 : i );
                Turn( moving[i], by, 0 );
                if( moving[i] is AvfxParticle particle ) foreach( var uv in particle.UvSets ) Turn( uv, by, 1 );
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
                foreach( var item in timeline.Items.Where( i => i.EmitterSelect.Selected is { } s && gone.Contains( s ) || i.EmitterSelect.Selected == null && i.EffectorSelect.Selected is { } f && gone.Contains( f ) ).ToList() ) Do( new UiTimelineItemRemoveCommand( timeline.ItemSplit, item ) );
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
                        if( item.EmitterSelect.Selected == null && item.EffectorSelect.Selected is { } light && copies.TryGetValue( light, out var lightCopy ) ) {
                            var entry = item;
                            if( !copies.ContainsValue( timeline ) ) Do( AddItem( timeline, entry = item.Copy() ) );
                            Do( new AvfxNodeSelectCommand<AvfxEffector>( entry.EffectorSelect, ( AvfxEffector )lightCopy ) );
                            continue;
                        }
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
