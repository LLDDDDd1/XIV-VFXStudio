using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using VfxEditor.AvfxFormat;
using static VfxEditor.AvfxFormat.Enums;

namespace VfxEditor.Standalone.Preview {
    /// <summary>One live particle, in world space (the preview has no binder/actor, so the effect sits at the origin).</summary>
    public sealed class ParticleState {
        public AvfxParticle Node;
        public float Age;            // frames
        public float Life;           // frames; < 0 = lives until its emitter dies
        public EmitterState Owner;
        public ChildLink Link;
        public SimpleParticles Simple; // the burst of small particles it stands for
        public float Rate = 1;       // speed of its own clock (overridden lifetimes)
        public Vector3 Velocity;     // world, for strips that stretch along their motion
        public Vector3 Travel;       // moved so far, in its emitter's frame
        public float GravityVelocity, Fall;
        public Matrix4x4 World = Matrix4x4.Identity;
        public Vector3 RandomUnits;  // per-particle randoms in [-1, 1] for "First*" random curves
        public float RandomUnit;
        public int Seed;
        public bool Dead, Free;

        // Evaluated each frame for the renderer.
        public Vector3 Position;
        public Vector2 Size;
        public Matrix4x4 Facing = Matrix4x4.Identity; // own scale and rotation, for types that turn to the camera
        public Vector4 Color;
        public Vector4 UvRect;       // u0, v0, u1, v1
        public readonly TextureLayer[] Layers = new TextureLayer[4];
        public readonly UvTransform[] UvSets = [UvTransform.Identity, UvTransform.Identity, UvTransform.Identity, UvTransform.Identity, UvTransform.Identity, UvTransform.Identity]; // the last two are the distortion's and the normal map's
        public TextureLayer Distortion;  // bends the other layers' coordinates
        public float DistortPower;
        public TextureLayer Normal, Reflection, Palette;
        public float NormalPower, ReflectionRate, PaletteOffset;
        public bool PixelUv;             // some of its coordinates come from where it is on screen
        public bool HasScreenCopy;       // cached from Layers so Special never allocates LINQ
        /// <summary>Uses something the renderer sets up for one particle at a time.</summary>
        public int Lit;                  // solid models in the light: 1 Lambert, 2 softer
        public bool DepthWrite;          // hides what is behind it, itself included
        public bool Special => Lit > 0 || PixelUv || Normal.On || Reflection.On || Palette.On || HasScreenCopy;
        public float SortDistSq;         // scratch distance squared to camera for in-place sorting
        public Vector4 Distorted;        // which layers, 0 or 1
        public float SoftRange;          // metres over which it fades into what is behind it; 0 = hard
        public readonly int[] UvIndex = new int[6];  // which of a model's UV channels each layer reads
        public DrawMode Mode;
        public int Priority;
        public bool DepthTest = true;
        public FresnelType Fresnel;                  // Model particles: colour by facing angle
        public float FresnelPower = 1;
        public Vector3 FresnelAxis;

        // Geometry, by particle type.
        public ParticleType Kind;
        public Vector3 Scale3 = Vector3.One;
        public Quaternion Orientation = Quaternion.Identity; // particle rotation (+ emitter rotation)
        public RotationDirectionBase Base;                   // plane normal axis for Quad/Windmill/Disc, or a billboard mode
        public int ModelIndex = -1;                          // Model particles: index into Main.Models
        public int MorphIndex = -1;                          // the shape it is turning into, and how far it is (0..1)
        public float MorphBy;
        public float RingInner, RingOuter = 1, RingArc = MathF.PI * 2; // DecalRing, and Disc at the start of its arc
        public float RingInnerEnd, RingOuterEnd = 1;                   // Disc at the end of its arc
        public Vector4 RingHeights;                                    // Disc: along its axis, inner and outer at the start, inner and outer at the end
        public float Length = 1, WidthBegin, WidthCenter, WidthEnd;         // Line / Laser / Polyline
        public Vector4 ColorBegin = Vector4.One, ColorCenter = Vector4.One, ColorEnd = Vector4.One;
        public Vector3 Axis = Vector3.UnitY;
        public List<Vector3> Trail;                                         // Polyline along where it has been, newest first
        public Vector3? ConnectTo;                                          // Polyline connected to the target
        public int PolygonSides = 6;
        public bool Edged;                                                  // Polyline with its own colours along both sides
        public Vector4 EdgeBegin, EdgeCenter, EdgeEnd;
        public float CenterAt = 0.5f;                                       // where along it the centre's width and colour are
        public int Pieces = 12;
        public bool Smooth;                                                 // a curve through where it has been, not straight lines

        public float Lift;                                                  // metres it is drawn nearer than it is, against what is around it
        public CullingType Cull;                                            // models: the side that shows
        public Vector4 Near, Far;                                           // fades by distance: start, end, 1 = on, 1 = from the caster

        public bool IsBillboard => Kind is ParticleType.Parameter or ParticleType.Powder or ParticleType.Windmill ||
            Base is RotationDirectionBase.BillboardAxisY or RotationDirectionBase.ScreenBillboard or RotationDirectionBase.CameraBillboard
                or RotationDirectionBase.MoveDirectionBillboard or RotationDirectionBase.CameraBillboardAxisY or RotationDirectionBase.TreeBillboard;
    }

    public sealed class EmitterState {
        public AvfxEmitter Node;
        public float Age;
        public bool Free;             // its loop was let go
        public int Batch;             // triggers pulled before its timeline started
        public float Life;            // frames; < 0 = infinite until its timeline item ends
        public float StopEmittingAt = float.MaxValue;
        public float Remaining;       // frames to the next creation
        public Matrix4x4 Bound = Matrix4x4.Identity; // the binder's frame
        public Matrix4x4 World = Matrix4x4.Identity;
        public Vector3 Position => World.Translation;
        public Vector4 Color = Vector4.One;
        public Vector3 Units;
        public int[] Created;         // children made so far, per item
        public ChildLink Link;        // null for emitters a timeline starts
        public bool Ended, Dead;
        public int Depth;
        public AvfxBinder Binder;
        public float BindScale = 1;
        public int AliveChildren;     // O(1) count of live child particles + child emitters
    }

    /// <summary>
    /// Approximate AVFX runtime: scheduler items start timelines, timeline items start emitters, emitters spawn
    /// particles (and child emitters) on their create-interval curve, particles integrate velocity/gravity/air
    /// resistance and evaluate their curves every frame. Time is in AVFX frames.
    /// This is an approximation of the game's behaviour, not a reimplementation of it.
    /// </summary>
    public sealed partial class AvfxRuntime {
        /// <summary>Rows of timelines played alone in the preview (the timeline panel's solo switch); empty plays them all.</summary>
        public static readonly HashSet<AvfxTimelineItem> Soloed = new( ReferenceEqualityComparer.Instance );
        /// <summary>
        /// The outliner's solo: when it has nodes, the emitters and particles of that effect that are not among them are not made
        /// in the preview. It holds what was soloed, what that makes, and the emitters that lead to it.
        /// </summary>
        public static readonly HashSet<AvfxNode> SoloNodes = new( ReferenceEqualityComparer.Instance );
        public static AvfxFile SoloFile;
        /// <summary>Solos nodes of an effect (none unsolos): they, what they make, and the emitters that lead to them.</summary>
        public static void SetSolo( AvfxFile file, IEnumerable<AvfxNode> nodes ) {
            SoloNodes.Clear();
            SoloFile = file;
            var soloed = nodes.Where( n => file != null && n.File == file ).ToList();
            if( soloed.Count == 0 ) return;
            void Down( AvfxNode node, int depth ) {
                if( depth > 12 || !SoloNodes.Add( node ) ) return;
                if( node is AvfxTimeline t ) foreach( var item in t.Items ) if( item.EmitterSelect.Selected is { } e ) Down( e, depth + 1 );
                if( node is AvfxEmitter emitter ) {
                    foreach( var item in emitter.Particles ) if( item.ParticleSelect.Selected is { } p ) Down( p, depth + 1 );
                    foreach( var item in emitter.Emitters ) if( item.EmitterSelect.Selected is { } c ) Down( c, depth + 1 );
                }
            }
            void Up( AvfxNode node, int depth ) {
                if( depth > 12 ) return;
                foreach( var emitter in file.Main.Emitters )
                    if( emitter.Particles.Any( i => i.ParticleSelect.Selected == node ) || emitter.Emitters.Any( i => i.EmitterSelect.Selected == node ) ) { SoloNodes.Add( emitter ); Up( emitter, depth + 1 ); }
            }
            foreach( var node in soloed ) { Down( node, 0 ); Up( node, 0 ); }
        }

        private static bool SoloHides( AvfxNode node ) => SoloNodes.Count > 0 && node.File == SoloFile && !SoloNodes.Contains( node );

        public const int MaxParticles = 20000;
        public const int MaxEmitters = 2000;

        public readonly AvfxFile File;
        public float Time { get; private set; }
        public readonly List<ParticleState> Particles = [];
        public readonly List<EmitterState> Emitters = [];
        public string Warning { get; private set; }
        /// <summary>Emitters that were kept from creating more, and the child limit they had then.</summary>
        public readonly Dictionary<AvfxEmitter, int> Held = [];
        public bool IgnoreLimits;

        /// <summary>The most children each emitter would have at once, were there no limits.</summary>
        public static Dictionary<AvfxEmitter, int> Needs( AvfxFile file ) {
            var runtime = new AvfxRuntime( file ) { IgnoreLimits = true };
            var needs = new Dictionary<AvfxEmitter, int>();
            var length = Math.Clamp( file.Main.Timelines.SelectMany( t => t.Items ).Select( i => i.EndTime.Value ).DefaultIfEmpty( 0 ).Max() + 60, 300, 1800 );
            for( var frame = 0; frame < length && !runtime.Finished; frame++ ) {
                runtime.Step();
                var children = runtime.Particles.Where( p => p.Owner != null ).Select( p => p.Owner ).Concat( runtime.Emitters.Where( c => c.Link != null && !c.Dead ).Select( c => c.Link.Parent ) );
                foreach( var group in children.GroupBy( o => o ) ) needs[group.Key.Node] = Math.Max( needs.GetValueOrDefault( group.Key.Node ), group.Count() );
            }
            return needs;
        }

        private readonly HashSet<(int scheduler, int item)> StartedScheduleItems = [];
        private readonly List<TimelineState> Timelines = [];
        private Random Rng;
        private readonly int Seed;
        private int SeedCounter;

        private sealed class TimelineState {
            public AvfxTimeline Node;
            public float Age, StartedAt;
            public readonly HashSet<int> StartedItems = [];
            public readonly Dictionary<int, EmitterState> ItemEmitters = [];
            public bool Done, Free;
            public int Batch;
            public readonly HashSet<int> FiredClips = [];
            public AvfxBinder Binder;
        }

        /// <summary>Particle type from its data block (AvfxParticleDataQuad -> Quad; no data -> Parameter).</summary>
        public static ParticleType KindOf( AvfxParticle node ) => node?.GetData() switch {
            null => ParticleType.Parameter,
            AvfxParticleDataQuad => ParticleType.Quad,
            AvfxParticleDataModel => ParticleType.Model,
            AvfxParticleDataPowder => ParticleType.Powder,
            AvfxParticleDataWindmill => ParticleType.Windmill,
            AvfxParticleDataLine => ParticleType.Line,
            AvfxParticleDataPolyline => ParticleType.Polyline,
            AvfxParticleDataPolygon => ParticleType.Polygon,
            AvfxParticleDataDecal => ParticleType.Decal,
            AvfxParticleDataDecalRing => ParticleType.DecalRing,
            AvfxParticleDataDisc => ParticleType.Disc,
            AvfxParticleDataLightModel => ParticleType.LightModel,
            AvfxParticleDataLaser => ParticleType.Laser,
            AvfxParticleDataModelSkin => ParticleType.ModelSkin,
            AvfxParticleDataDissolve => ParticleType.Dissolve,
            var data => Enum.TryParse<ParticleType>( data.GetType().Name.Replace( "AvfxParticleData", "" ), out var kind ) ? kind : ParticleType.Parameter,
        };

        public PreviewScene Scene { get; }
        /// <summary>Called with the file and number of every sound an emitter starts.</summary>
        public Action<string, int> Heard;
        /// <summary>Colour a skill's timeline gives the whole effect.</summary>
        public Vector4 Tint = Vector4.One;

        public AvfxRuntime( AvfxFile file, int seed = 1234, PreviewScene scene = null ) {
            Scene = scene ?? new();
            File = file;
            Seed = seed;
            Reset();
        }

        public void Reset() {
            Time = 0;
            Particles.Clear();
            Emitters.Clear();
            Timelines.Clear();
            StartedScheduleItems.Clear();
            Rng = new Random( Seed );
            SeedCounter = 0;
            Warning = null;
            Fades.Clear();
            Batch = 0;
            Ended = false;
        }

        public bool Finished => Time > 1 && Timelines.Count > 0 && Timelines.All( x => x.Done ) && Emitters.Count == 0 && Particles.Count == 0;

        /// <summary>Advance by one AVFX frame.</summary>
        public void Step() {
            Scene.Refresh();
            var main = File?.Main;
            if( main == null ) return;

            UpdateSchedulers( main );
            for( var i = 0; i < Timelines.Count; i++ ) UpdateTimeline( main, Timelines[i] ); // triggers add to them
            UpdateEvents();

            for( var i = 0; i < Emitters.Count; i++ ) UpdateEmitter( main, Emitters[i] );
            var eWrite = 0;
            for( var i = 0; i < Emitters.Count; i++ ) {
                var e = Emitters[i];
                if( e.Dead ) {
                    if( e.Link?.Parent != null ) e.Link.Parent.AliveChildren--;
                    continue;
                }
                Emitters[eWrite++] = e;
            }
            if( eWrite < Emitters.Count ) Emitters.RemoveRange( eWrite, Emitters.Count - eWrite );

            for( var i = 0; i < Particles.Count; i++ ) UpdateParticle( main, Particles[i] );
            var pWrite = 0;
            for( var i = 0; i < Particles.Count; i++ ) {
                var p = Particles[i];
                if( p.Dead ) {
                    if( p.Owner != null ) p.Owner.AliveChildren--;
                    continue;
                }
                Particles[pWrite++] = p;
            }
            if( pWrite < Particles.Count ) Particles.RemoveRange( pWrite, Particles.Count - pWrite );

            Time += 1;
        }

        /// <summary>How long a node has been there: the oldest one, where there are several.</summary>
        public float? AgeOf( AvfxNode node ) => node switch {
            AvfxTimeline => Timelines.Find( t => t.Node == node ) is { } timeline ? timeline.Done ? Time - timeline.StartedAt : timeline.Age : null,
            AvfxEmitter => Emitters.Find( e => e.Node == node && !e.Dead )?.Age,
            AvfxParticle => Particles.Find( p => p.Node == node )?.Age,
            _ => null,
        };

        // ===== Scheduler / timeline =====

        private void UpdateSchedulers( AvfxMain main ) {
            for( var s = 0; s < main.Schedulers.Count; s++ ) {
                var items = main.Schedulers[s].Items;
                for( var i = 0; i < items.Count; i++ ) {
                    var item = items[i];
                    if( item.Enabled.IsAssigned() && item.Enabled.Value == false ) continue;
                    if( Time < item.StartTime.Value || !StartedScheduleItems.Add( (s, i) ) ) continue;
                    StartTimeline( main, item.TimelineIdx.Value );
                }
            }
        }

        private void StartTimeline( AvfxMain main, int idx ) {
            if( idx < 0 || idx >= main.Timelines.Count || Timelines.Count > 500 ) return;
            var timelineNode = main.Timelines[idx];
            var binderIdx = timelineNode.BinderIdx.IsAssigned() ? timelineNode.BinderIdx.Value : -1;
            Timelines.Add( new TimelineState { Node = timelineNode, StartedAt = Time, Batch = Batch, Binder = binderIdx >= 0 && binderIdx < main.Binders.Count ? main.Binders[binderIdx] : null } );
        }

        private void UpdateTimeline( AvfxMain main, TimelineState timeline ) {
            if( timeline.Done ) return;
            var node = timeline.Node;
            var items = node.Items;
            var lastEnd = 0;

            for( var i = 0; i < items.Count; i++ ) {
                var item = items[i];
                if( item.Enabled.IsAssigned() && item.Enabled.Value == false ) continue;
                if( Soloed.Count > 0 && !Soloed.Contains( item ) && Soloed.Any( o => o.Timeline.File == node.File ) ) continue; // solo within this effect only
                var start = item.StartTime.Value;
                var end = item.EndTime.Value;
                lastEnd = Math.Max( lastEnd, end < 0 && HasDirect( main, item ) ? int.MaxValue / 2 : end ); // lights without an end stay on
                if( timeline.Age >= start && item.ClipIdx.IsAssigned() && item.ClipIdx.Value is var clip and >= 0 && clip < node.Clips.Count && timeline.FiredClips.Add( i ) ) Run( node.Clips[clip], timeline.Batch );
                var emitterIdx = item.EmitterIdx.Value;
                if( emitterIdx < 0 || emitterIdx >= main.Emitters.Count ) continue;

                if( timeline.Age >= start && timeline.StartedItems.Add( i ) ) {
                    var itemBinder = item.BinderIdx.IsAssigned() && item.BinderIdx.Value >= 0 && item.BinderIdx.Value < main.Binders.Count ? main.Binders[item.BinderIdx.Value] : timeline.Binder;
                    var emitter = SpawnEmitter( main.Emitters[emitterIdx], itemBinder, null );
                    if( emitter != null ) ( timeline.ItemEmitters[i] = emitter ).Batch = timeline.Batch;
                    // A row without an end keeps its emitter going whatever its life says: furniture that is always on says 60 frames a
                    // thousand times over, and an effect seen in the game went through 200 frames of its curve with a life of 60.
                    if( emitter != null && end < 0 ) emitter.Life = -1;
                }
                if( end > 0 && timeline.Age >= end && timeline.ItemEmitters.TryGetValue( i, out var running ) ) {
                    running.StopEmittingAt = Math.Min( running.StopEmittingAt, running.Age );
                    if( running.Life < 0 ) running.Dead = true; // infinite emitters end with their timeline item
                }
            }

            timeline.Age += 1;
            var loopStart = node.LoopStart.IsAssigned() ? node.LoopStart.Value : 0;
            var loopEnd = node.LoopEnd.IsAssigned() ? node.LoopEnd.Value : 0;
            if( !timeline.Free && loopEnd > 0 && loopEnd > loopStart && timeline.Age >= loopEnd ) {
                timeline.Age = loopStart;
                timeline.StartedItems.RemoveWhere( i => items.Count > i && items[i].StartTime.Value >= loopStart );
            }
            else if( timeline.Age > lastEnd + 1 && timeline.StartedItems.Count == timeline.ItemEmitters.Count ) {
                timeline.Done = timeline.ItemEmitters.Values.All( x => x.Dead );
            }
        }

        private void UpdateParticle( AvfxMain main, ParticleState p ) {
            if( p.Link.Delay > 0 ) { p.Link.Delay -= 1; return; }
            var node = p.Node;
            var rng = Rng;
            var owner = p.Owner;
            var t = MoveParticle( p );
            p.Kind = KindOf( node );
            p.Base = node.RotationDirectionBaseType.IsAssigned() ? node.RotationDirectionBaseType.Value : RotationDirectionBase.Z;
            p.ModelIndex = p.MorphIndex = -1;
            switch( node.GetData() ) {
                case AvfxParticleDataModel model: {
                    var ids = model.ModelIdx.GetItems();
                    p.ModelIndex = ids.Count > 0 ? ids[0] : -1;
                    // The curve's value is a place in the model list: 1.5 is half way from the second shape to the third.
                    // Past either end the last shape is held; whether the game goes on past it is not known.
                    if( model.IsMorph.On() && ids.Count > 1 ) {
                        var place = Math.Clamp( CurveEval.Eval( model.Morph, t, 0 ), 0, ids.Count - 1 );
                        var from = Math.Min( ( int )place, ids.Count - 2 );
                        (p.ModelIndex, p.MorphIndex, p.MorphBy) = (ids[from], ids[from + 1], place - from);
                    }
                    p.Lit = model.IsLightning.On() && node.DrawModeType.Value is (DrawMode.Blend or DrawMode.Opacity) ? model.DirectionalLightType.Value == DirectionalLightType.HalfLambert ? 2 : 1 : 0;
                    TextureLayers.Fresnel( model, p, t, rng, EvalColor );
                    break;
                }
                case AvfxParticleDataDecalRing ring: {
                    // As the game's shader cuts it: the width goes both ways from a radius of a half (0.5 is a full disc of radius 1),
                    // and the fan is left where cos(angle from the front) >= 1 - 2 * fan (1 is all of it, 0.5 a half, 0.146 is 90°).
                    var width = Math.Clamp( CurveEval.EvalWithRandom( ring.Width, ring.WidthRandom, t, 0.1f, p.RandomUnit, rng ), 0, 0.5f );
                    (p.RingInner, p.RingOuter) = (0.5f - width, 0.5f + width);
                    p.RingArc = 2 * MathF.Acos( 1 - 2 * Math.Clamp( ring.RingFan.IsAssigned() ? ring.RingFan.Value : 1, 0, 1 ) );
                    p.Base = RotationDirectionBase.Y; // decals lie on the ground
                    break;
                }
                case AvfxParticleDataDecal:
                    p.Base = RotationDirectionBase.Y;
                    break;
                case AvfxParticleDataLine line: {
                    p.Length = CurveEval.EvalWithRandom( line.Length, line.LengthRandom, t, 1, p.RandomUnit, rng );
                    p.WidthBegin = p.WidthCenter = p.WidthEnd = 0.03f;
                    p.ColorBegin = EvalColor( line.ColorBegin, t );
                    p.ColorEnd = EvalColor( line.ColorEnd, t );
                    p.ColorCenter = ( p.ColorBegin + p.ColorEnd ) / 2;
                    // Lines stretch along their motion when moving, otherwise along local Y.
                    p.Axis = p.Velocity.LengthSquared() > 1e-8f ? Vector3.Normalize( p.Velocity ) : Vector3.Transform( Vector3.UnitY, p.Orientation );
                    break;
                }
                case AvfxParticleDataLaser laser: {
                    p.Length = CurveEval.EvalWithRandom( laser.Length, laser.LengthRandom, t, 1, p.RandomUnit, rng );
                    var width = CurveEval.EvalWithRandom( laser.Width, laser.WidthRandom, t, 0.2f, p.RandomUnit, rng );
                    p.WidthBegin = p.WidthCenter = p.WidthEnd = width;
                    p.ColorBegin = p.ColorCenter = p.ColorEnd = Vector4.One;
                    p.Axis = Vector3.Transform( Vector3.UnitZ, p.Orientation ); // beams fire forward
                    break;
                }
                case AvfxParticleDataPolyline poly: {
                    p.Length = CurveEval.EvalWithRandom( poly.Length, poly.LengthRandom, t, 1, p.RandomUnit, rng );
                    var width = CurveEval.EvalWithRandom( poly.Width, poly.WidthRandom, t, 0.2f, p.RandomUnit, rng );
                    p.WidthBegin = width * CurveEval.EvalWithRandom( poly.WidthBegin, poly.WidthBeginRandom, t, 1, p.RandomUnit, rng );
                    p.WidthCenter = width * CurveEval.EvalWithRandom( poly.WidthCenter, poly.WidthCenterRandom, t, 1, p.RandomUnit, rng );
                    p.WidthEnd = width * CurveEval.EvalWithRandom( poly.WidthEnd, poly.WidthEndRandom, t, 1, p.RandomUnit, rng );
                    p.ColorBegin = EvalColor( poly.ColorBegin, t );
                    p.ColorCenter = EvalColor( poly.ColorCenter, t );
                    p.ColorEnd = EvalColor( poly.ColorEnd, t );
                    p.Edged = poly.UseEdge.On();
                    if( p.Edged ) (p.EdgeBegin, p.EdgeCenter, p.EdgeEnd) = (EvalColor( poly.ColorEdgeBegin, t ), EvalColor( poly.ColorEdgeCenter, t ), EvalColor( poly.ColorEdgeEnd, t ));
                    // The centre is one of its points, by number; without one it goes straight from begin to end.
                    int points = Math.Clamp( Int( poly.PointCount, 2 ), 2, 128 ), middle = Int( poly.PointCountCenter );
                    p.Pieces = points - 1;
                    p.CenterAt = middle > 0 && middle < points - 1 ? middle / ( float )( points - 1 ) : 0.5f;
                    if( middle <= 0 ) {
                        p.WidthCenter = ( p.WidthBegin + p.WidthEnd ) / 2;
                        p.ColorCenter = ( p.ColorBegin + p.ColorEnd ) / 2;
                        p.EdgeCenter = ( p.EdgeBegin + p.EdgeEnd ) / 2;
                    }
                    p.Smooth = poly.IsSpline.On();
                    p.Axis = Vector3.Transform( Vector3.UnitY, p.Orientation );
                    p.ConnectTo = null;
                    if( poly.CreateLineType.Value == LineCreateType.PositionHistory ) {
                        p.Trail ??= [];
                        p.Trail.Insert( 0, p.Position );
                        var most = Math.Clamp( Int( poly.PointCount, 2 ), 2, 256 );
                        if( p.Trail.Count > most ) p.Trail.RemoveRange( most, p.Trail.Count - most );
                    }
                    if( poly.ConnectTarget.On() ) {
                        var target = Scene.Goal( RootBinder( p.Owner ), p.Age );
                        p.ConnectTo = poly.ConnectTargetReverse.On() ? p.Position : target;
                        if( poly.ConnectTargetReverse.On() ) p.Position = target;
                    }
                    break;
                }
                case AvfxParticleDataPolygon polygon:
                    p.PolygonSides = Math.Clamp( ( int )MathF.Round( CurveEval.EvalWithRandom( polygon.Count, polygon.CountRandom, t, 6, p.RandomUnit, rng ) ), 3, 64 );
                    break;
                case AvfxParticleDataLightModel lightModel:
                    p.ModelIndex = lightModel.ModelIdx.Value;
                    break;
                case AvfxParticleDataModelSkin skin: {
                    // Coloured by facing, as a model is: the first colour at the edges, the second where it faces the camera.
                    p.Fresnel = FresnelType.Camera;
                    p.FresnelPower = CurveEval.Eval( skin.FresnelCurve, t, 1 );
                    (p.ColorBegin, p.ColorEnd) = (EvalColor( skin.ColorBegin, t ), EvalColor( skin.ColorEnd, t ));
                    break;
                }
                case AvfxParticleDataDissolve:
                    p.ColorBegin = Vector4.One;
                    break;
                case AvfxParticleDataDisc disc: {
                    // A band bent around the axis. Begin and end are the two ends of its arc (the game's own are nearly always the same);
                    // the radius is its outer edge, and the width goes inwards from there: as wide as its radius, it is a full disc.
                    float At( VFXEditor.Formats.AvfxFormat.Curve.AvfxCurve1Axis curve, VFXEditor.Formats.AvfxFormat.Curve.AvfxCurve1Axis random, float fallback ) => CurveEval.EvalWithRandom( curve, random, t, fallback, p.RandomUnit, rng );
                    p.RingOuter = At( disc.RadiusBegin, disc.RadiusBeginRandom, 1 );
                    p.RingOuterEnd = At( disc.RadiusEnd, disc.RadiusEndRandom, p.RingOuter );
                    var wide = At( disc.WidthBegin, disc.WidthBeginRandom, 1 );
                    p.RingInner = p.RingOuter - wide;
                    p.RingInnerEnd = p.RingOuterEnd - At( disc.WidthEnd, disc.WidthEndRandom, wide );
                    p.RingHeights = new( At( disc.HeightBeginInner, disc.HeightBeginInnerRandom, 0 ), At( disc.HeightBeginOuter, disc.HeightBeginOuterRandom, 0 ),
                        At( disc.HeightEndInner, disc.HeightEndInnerRandom, 0 ), At( disc.HeightEndOuter, disc.HeightEndOuterRandom, 0 ) );
                    (p.ColorBegin, p.ColorEnd) = (EvalColor( disc.ColorEdgeInner, t ), EvalColor( disc.ColorEdgeOuter, t ));
                    var arc = MathF.Abs( CurveEval.EvalWithRandom( disc.Angle, disc.AngleRandom, t, 0, p.RandomUnit, rng ) );
                    p.RingArc = arc > 0.001f ? arc : MathF.PI * 2;
                    break;
                }
            }

            // Colour: RGB * brightness, alpha from A.
            var color = node.Color;
            var rgb = CurveEval.EvalColor( color?.RGB, t, Vector3.One );
            var alpha = CurveEval.Eval( color?.A, t, 1 );
            var bright = CurveEval.Eval( color?.Bri, t, 1 );
            var sc = new Vector4( CurveEval.Eval( color?.SclR, t, 1 ), CurveEval.Eval( color?.SclG, t, 1 ), CurveEval.Eval( color?.SclB, t, 1 ), CurveEval.Eval( color?.SclA, t, 1 ) );
            p.Color = new Vector4( rgb * bright, alpha ) * sc * Tint * ParentColor( p.Link );
            if( Faded( owner ) is < 1 and var left ) p.Color.W *= left;

            p.UvRect = new Vector4( 0, 0, 1, 1 );
            if( p.Kind is ParticleType.Powder or ParticleType.Line && node.SimpleAnimEnable.On() && node.Simple != null ) {
                p.Simple ??= new SimpleParticles( main, node.Simple, new Random( p.Seed ) );
                p.Simple.Step( p.World );
                if( p.Simple.Finished ) p.Dead = true;
            }

            TextureLayers.Evaluate( node, p, t, rng );

            p.Mode = node.DrawModeType.IsAssigned() ? node.DrawModeType.Value : DrawMode.Blend;
            p.Priority = node.DrawPriority.IsAssigned() ? node.DrawPriority.Value : 0;
            p.DepthWrite = p.Mode is (DrawMode.Blend or DrawMode.Opacity) && node.IsDepthWrite.On();
            p.DepthTest = !node.IsDepthTest.IsAssigned() || node.IsDepthTest.Value != false;
            p.Lift = p.Kind is ParticleType.Decal or ParticleType.DecalRing || !node.DepthOffset.IsAssigned() ? 0 : node.DepthOffset.Value;
            p.Cull = p.Kind is ParticleType.Model or ParticleType.LightModel && node.CullingTypeType.Value is CullingType.Front or CullingType.Back or CullingType.Double ? node.CullingTypeType.Value : CullingType.None;
            var fadeFrom = node.ClipBasePointType.Value == ClipBasePoint.Caster ? 1 : 0;
            p.Near = node.ClipNearEnable.On() ? new( node.ClipNearStart.Value, node.ClipNearEnd.Value, 1, fadeFrom ) : default;
            p.Far = node.ClipFarEnable.On() ? new( node.ClipFarStart.Value, node.ClipFarEnd.Value, 1, fadeFrom ) : default;

            p.Age += 1;
            var ownerDead = owner == null || owner.Dead || ( owner.Life >= 0 && owner.Age > owner.Life + 1 );
            if( p.Life >= 0 ? p.Age > p.Life : ownerDead ) p.Dead = true;
        }

        private static AvfxBinder RootBinder( EmitterState e ) {
            while( e.Link != null ) e = e.Link.Parent;
            return e.Binder;
        }

        /// <summary>Colour curve as a multiplier: RGB x brightness, alpha. Unassigned = white.</summary>
        private static Vector4 EvalColor( AvfxCurveColor color, float t ) {
            if( color == null || !color.IsAssigned() ) return Vector4.One;
            var rgb = CurveEval.EvalColor( color.RGB, t, Vector3.One );
            return new Vector4( rgb * CurveEval.Eval( color.Bri, t, 1 ), CurveEval.Eval( color.A, t, 1 ) );
        }

        private static float Lerp( float a, float b, float u ) => a + ( b - a ) * u;

        private float NextUnit() => ( float )( Rng.NextDouble() * 2 - 1 );

        private Vector3 RandomDirection() {
            var z = ( float )( Rng.NextDouble() * 2 - 1 );
            var a = ( float )( Rng.NextDouble() * Math.PI * 2 );
            var r = MathF.Sqrt( 1 - z * z );
            return new Vector3( r * MathF.Cos( a ), z, r * MathF.Sin( a ) );
        }
    }
}
