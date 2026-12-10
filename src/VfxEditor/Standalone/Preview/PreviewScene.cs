using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using VfxEditor.AvfxFormat;
using VfxEditor.EidFormat;
using VfxEditor.Standalone.Core;
using static VfxEditor.AvfxFormat.Enums;

namespace VfxEditor.Standalone.Preview {
    /// <summary>
    /// A preview character (facing +Z, its right hand at -X): the race's real skeleton from the game (.sklb) when
    /// available, else approximate hand-placed bones of a ~1.75 m Hyur male, plus the race's bind point table (eid)
    /// that maps bind point ids to bone + offset.
    /// </summary>
    public sealed class ActorRig {
        public Vector3 Position;
        public Quaternion Rotation = Quaternion.Identity;

        // Approximate local positions (metres) of the bones the c0101 bind points refer to.
        public static readonly Dictionary<string, Vector3> Bones = new() {
            ["n_root"] = new( 0, 0, 0 ),
            ["j_kosi"] = new( 0, 1.00f, 0 ),
            ["n_hara"] = new( 0, 1.00f, 0 ),
            ["n_hara_noanim_trans"] = new( 0, 1.00f, 0 ),
            ["j_sebo_b"] = new( 0, 1.15f, 0 ),
            ["j_sebo_c"] = new( 0, 1.30f, 0.02f ),
            ["j_kubi"] = new( 0, 1.52f, 0 ),
            ["j_kao"] = new( 0, 1.62f, 0.02f ),
            ["j_sako_r"] = new( -0.06f, 1.45f, 0.02f ),
            ["j_sako_l"] = new( 0.06f, 1.45f, 0.02f ),
            ["j_ude_a_r"] = new( -0.20f, 1.40f, 0 ),
            ["j_ude_a_l"] = new( 0.20f, 1.40f, 0 ),
            ["j_ude_b_r"] = new( -0.36f, 1.18f, 0.02f ),
            ["j_ude_b_l"] = new( 0.36f, 1.18f, 0.02f ),
            ["j_te_r"] = new( -0.48f, 0.98f, 0.06f ),
            ["j_te_l"] = new( 0.48f, 0.98f, 0.06f ),
            ["n_buki_r"] = new( -0.50f, 0.95f, 0.10f ),
            ["n_buki_l"] = new( 0.50f, 0.95f, 0.10f ),
            ["j_asi_a_r"] = new( -0.10f, 0.95f, 0 ),
            ["j_asi_a_l"] = new( 0.10f, 0.95f, 0 ),
            ["j_asi_c_r"] = new( -0.12f, 0.50f, 0.02f ),
            ["j_asi_c_l"] = new( 0.12f, 0.50f, 0.02f ),
            ["j_asi_d_r"] = new( -0.13f, 0.08f, 0 ),
            ["j_asi_d_l"] = new( 0.13f, 0.08f, 0 ),
            ["n_throw"] = new( 0, 1.30f, 0.30f ),
        };

        /// <summary>Bone segments drawn as the reference figure.</summary>
        public static readonly (string, string)[] Segments = [
            ("j_kosi", "j_sebo_c"), ("j_sebo_c", "j_kubi"), ("j_kubi", "j_kao"),
            ("j_sebo_c", "j_sako_r"), ("j_sako_r", "j_ude_a_r"), ("j_ude_a_r", "j_ude_b_r"), ("j_ude_b_r", "j_te_r"),
            ("j_sebo_c", "j_sako_l"), ("j_sako_l", "j_ude_a_l"), ("j_ude_a_l", "j_ude_b_l"), ("j_ude_b_l", "j_te_l"),
            ("j_kosi", "j_asi_a_r"), ("j_asi_a_r", "j_asi_c_r"), ("j_asi_c_r", "j_asi_d_r"),
            ("j_kosi", "j_asi_a_l"), ("j_asi_a_l", "j_asi_c_l"), ("j_asi_c_l", "j_asi_d_l"),
        ];

        public Dictionary<int, (string Bone, Vector3 Offset, Vector3 Rotation)> BindPoints;

        // Per-actor skeleton, model-space bone matrices: the race's real skeleton (.sklb, posed) when loaded, else
        // the built-in table; bones exported with an FBX/glTF character override both.
        private readonly Dictionary<string, Matrix4x4> BoneMatrices = new( StringComparer.OrdinalIgnoreCase );
        public CharacterModel Model { get; private set; }
        public bool HasRealSkeleton => Skeleton != null;
        public HavokSkeleton Skeleton { get; private set; }
        /// <summary>Model-space bone matrices the character is drawn in.</summary>
        public Matrix4x4[] Pose { get; private set; }

        public void SetPose( Matrix4x4[] pose ) {
            Pose = pose;
            for( var i = 0; i < Skeleton.Count; i++ ) {
                // n_throw sits at the origin until an animation places it; keep the built-in hand position.
                if( Skeleton.Names[i] == "n_throw" && pose[i].Translation == Vector3.Zero ) continue;
                BoneMatrices[Skeleton.Names[i]] = pose[i];
            }
        }

        /// <summary>The weapon in this character's hand as an actor of its own, for effects that bind to the weapon.</summary>
        public ActorRig Weapon( bool offhand ) {
            var rig = new ActorRig { Position = Position, Rotation = Rotation, BindPoints = [] };
            rig.WeaponOf = this;
            rig.Mount = CharacterSetup.Mounts.GetValueOrDefault( offhand ? EquipSlot.OffHand : EquipSlot.MainHand ) ?? new WeaponMount { Bone = offhand ? "n_buki_l" : "n_buki_r" };
            return rig;
        }
        private ActorRig WeaponOf;
        private WeaponMount Mount;
        private Matrix4x4 InHand => Mount.Attach * ( WeaponOf.BoneMatrix( Mount.Bone ) ?? Matrix4x4.Identity );

        public void SetModel( CharacterModel model, HavokSkeleton skeleton = null, Matrix4x4[] pose = null ) {
            Model = model;
            BoneMatrices.Clear();
            foreach( var (name, p) in Bones ) BoneMatrices[name] = Matrix4x4.CreateTranslation( p );
            Skeleton = skeleton;
            Pose = null;
            if( skeleton != null ) SetPose( pose ?? skeleton.WorldMatrices() );
            if( model == null ) return;
            foreach( var (name, p) in model.BonePositions ) {
                var r = model.BoneRotations.TryGetValue( name, out var q ) ? q : Quaternion.Identity;
                BoneMatrices[name] = Matrix4x4.CreateFromQuaternion( r ) * Matrix4x4.CreateTranslation( p );
            }
        }

        public bool HasBone( string name ) => !string.IsNullOrEmpty( name ) && BoneMatrices.ContainsKey( name );
        public Matrix4x4? BoneMatrix( string name ) => WeaponOf != null ? Mount.Skeleton?.IndexOf( name ?? "" ) >= 0 ? Mount.BoneMatrix( name ) * InHand : null : BoneMatrices.TryGetValue( name ?? "", out var m ) ? m : null;

        public ActorRig() { }

        public Vector3 ToWorld( Vector3 local ) => Position + Vector3.Transform( local, Rotation );
        public Vector3 Bone( string name ) => ToWorld( BoneMatrices.TryGetValue( name ?? "", out var m ) ? m.Translation : new Vector3( 0, 1, 0 ) );

        /// <summary>The caster wears the equipment, so equipment effects bound to a slot use that slot's model bind points.</summary>
        public bool UsesSlotBindPoints;

        /// <summary>Attachment frame on a bone: rotated about X, then Y, then Z (radians), then offset.</summary>
        public static Matrix4x4 Attachment( Vector3 offset, Vector3 rotation ) =>
            Matrix4x4.CreateRotationX( rotation.X ) * Matrix4x4.CreateRotationY( rotation.Y ) * Matrix4x4.CreateRotationZ( rotation.Z ) * Matrix4x4.CreateTranslation( offset );

        /// <summary>Actor-space transform of a bind point id: its attachment frame on its bone.</summary>
        public Matrix4x4 BindMatrix( int id ) {
            if( WeaponOf != null ) return Mount.BindPoint( id ) * InHand;
            if( UsesSlotBindPoints && CharacterSetup.SlotBindPoints( name => BoneMatrices.TryGetValue( name ?? "", out var b ) ? b : Matrix4x4.Identity ) is { } slotPoints && slotPoints.TryGetValue( id, out var slotPoint ) )
                return slotPoint;
            if( !BindPoints.TryGetValue( id, out var bp ) ) return Matrix4x4.CreateTranslation( 0, 1, 0 );
            if( !BoneMatrices.TryGetValue( bp.Bone, out var bone ) ) return Matrix4x4.CreateTranslation( bp.Offset );
            // Real bones carry their rotation, so the frame is exact; the built-in table has translations only, so its
            // offsets are applied unrotated and halved to stay near the bone.
            return HasRealSkeleton || bp.Bone == "n_root" || Model?.BoneRotations.ContainsKey( bp.Bone ) == true
                ? Attachment( bp.Offset, bp.Rotation ) * bone
                : Matrix4x4.CreateTranslation( bone.Translation + bp.Offset * 0.5f );
        }

        public Vector3 LocalBindPoint( int id ) => BindMatrix( id ).Translation;
        public Vector3 BindPoint( int id ) => ToWorld( LocalBindPoint( id ) );

        // ===== Bind point table =====

        public const string DefaultEidPath = "chara/human/c0101/skeleton/base/b0001/eid_c0101b0001.eid";
        public static string EidPath( string race ) => $"chara/human/{race}/skeleton/base/b0001/eid_{race}b0001.eid";

        /// <summary>Reads the bind points from the game's eid (c0101 by default); falls back to a built-in copy.</summary>
        public static Dictionary<int, (string, Vector3, Vector3)> LoadBindPoints( string eidPath = DefaultEidPath ) {
            try {
                if( Dalamud.DataManager?.FileExists( eidPath ) == true ) {
                    var data = Dalamud.DataManager.GetFile( eidPath ).Data;
                    using var ms = new System.IO.MemoryStream( data );
                    using var reader = new System.IO.BinaryReader( ms );
                    var eid = new EidFile( reader, eidPath, false );
                    var result = new Dictionary<int, (string, Vector3, Vector3)>();
                    foreach( var bp in eid.BindPoints.OfType<EidBindPointNew>() ) result[bp.Id.Value] = (bp.Name.Value.TrimEnd( '\0' ), bp.Position.Value, bp.Rotation.Value);
                    eid.Dispose();
                    if( result.Count > 0 ) return result;
                }
            }
            catch( Exception e ) {
                Dalamud.Error( e, "Could not read bind points, using built-in table" );
            }
            return BuiltIn().ToDictionary( x => x.Key, x => (x.Value.Item1, x.Value.Item2, Vector3.Zero) );
        }

        private static Dictionary<int, (string, Vector3)> BuiltIn() => new() {
            [1] = ("j_kao", new( 0.051f, -0.031f, 0 )), [6] = ("j_sako_r", new( 0.128f, 0.04f, -0.011f )), [7] = ("j_sako_l", new( 0.128f, 0.04f, 0.011f )),
            [8] = ("j_ude_b_r", new( 0.112f, 0, 0 )), [9] = ("j_ude_b_l", new( 0.112f, 0, 0 )), [10] = ("j_asi_c_r", new( 0.186f, 0, 0 )), [11] = ("j_asi_c_l", new( 0.186f, 0, 0 )),
            [16] = ("n_root", new( 0, 1.28f, 0.75f )), [18] = ("n_hara", Vector3.Zero), [25] = ("j_kao", new( -0.028f, -0.151f, 0 )), [26] = ("j_kao", new( -0.023f, -0.032f, 0 )),
            [27] = ("j_kao", new( 0.051f, -0.031f, 0 )), [28] = ("j_sebo_c", new( 0, 0.124f, 0 )), [29] = ("n_root", new( 0, 1.045f, 0.04f )),
            [30] = ("n_hara_noanim_trans", new( 0, -0.032f, 0.04f )), [31] = ("j_kosi", Vector3.Zero), [32] = ("j_te_r", new( 0.06f, 0, 0 )), [33] = ("j_te_l", new( 0.06f, 0, 0 )),
            [34] = ("j_asi_d_r", new( 0.058f, 0.074f, 0 )), [35] = ("j_asi_d_l", new( 0.058f, 0.074f, 0 )), [42] = ("n_root", new( 0, 1.765f, 0 )),
            [43] = ("j_kao", new( 0.051f, -0.032f, -0.028f )), [44] = ("j_kao", new( 0.051f, -0.032f, 0.028f )), [45] = ("n_root", new( 0, 1.865f, 0 )),
            [46] = ("n_root", new( 0, 1.045f, 0 )), [47] = ("n_root", new( 0, 1.077f, 0 )), [48] = ("n_root", new( 0, 0.962f, 0 )), [49] = ("n_root", new( 0, 1.325f, 0 )),
            [50] = ("n_root", new( 0, 0.955f, 0 )), [51] = ("n_root", new( 0, 1.638f, 0 )), [52] = ("n_root", new( 0, 1.295f, 0.214f )), [53] = ("n_root", new( 0, 1.514f, 0.136f )),
            [54] = ("n_root", new( 0, 1.127f, 0.208f )), [55] = ("n_root", new( 0, 0.947f, 0.222f )), [62] = ("n_root", new( 0, 1.5f, -0.414f )), [63] = ("n_root", new( 0, 1.05f, 0 )),
            [64] = ("n_root", new( 0, 1.35f, 0 )), [66] = ("n_root", new( 0, 1.17f, -0.3f )), [67] = ("n_root", new( 0, 0.68f, 0.15f )), [68] = ("n_root", new( 0, 1.018f, 0 )),
            [70] = ("n_root", new( 0, 1.646f, 0 )), [71] = ("n_root", Vector3.Zero), [76] = ("n_root", new( 0, 1.564f, 0 )), [77] = ("n_buki_r", Vector3.Zero),
            [78] = ("n_buki_l", Vector3.Zero), [81] = ("n_root", new( 0, 1.454f, 0 )), [97] = ("n_root", new( 0, 2.214f, 0 )), [98] = ("n_root", new( 0, 1.945f, 0 )),
            [107] = ("n_throw", Vector3.Zero), [159] = ("j_kao", new( 0.009f, -0.086f, 0.084f )),
        };
    }

    /// <summary>Caster at the origin facing +Z, target in front of it facing back; binders resolve against both.</summary>
    public sealed class PreviewScene {
        /// <summary>Other meshes around the caster, with where each of their bones is.</summary>
        public readonly List<(CharacterModel Model, Matrix4x4[] Bones)> Props = [];
        /// <summary>Character model shared by every preview (desktop and offscreen); null = built-in stick figure.</summary>
        public static CharacterModel ActorModel { get; set; }
        /// <summary>The character's real skeleton and its current model-space pose; null = built-in bone table.</summary>
        public static HavokSkeleton ActorSkeleton { get; set; }
        public static Matrix4x4[] ActorPose { get; set; }
        /// <summary>The standing pose as local bone transforms.</summary>
        public static BoneTransform[] ActorIdle { get; set; }
        /// <summary>Bind point table (eid) of the character's race.</summary>
        public static string ActorEidPath { get; set; } = ActorRig.DefaultEidPath;
        /// <summary>Bumped whenever the character changes, so running previews pick up the new model.</summary>
        public static int Generation;
        private int AppliedGeneration;

        public void Refresh() {
            if( Borrowed || AppliedGeneration == Generation ) return;
            AppliedGeneration = Generation;
            Apply();
        }

        private void Apply() {
            var bindPoints = ActorRig.LoadBindPoints( ActorEidPath );
            foreach( var actor in new[] { Caster, Target } ) {
                actor.BindPoints = bindPoints;
                actor.SetModel( ActorModel, ActorSkeleton, ActorPose );
            }
        }

        // A view of other scene's actors for one effect of a skill, with the placement its timeline entry gives it.
        private readonly bool Borrowed;
        private readonly float EffectScale = 1;
        private readonly Vector3 EffectOffset;
        private readonly Quaternion EffectTurn = Quaternion.Identity;

        public PreviewScene( ActorRig caster, ActorRig target, float scale, Vector3 rotation, Vector3 offset ) {
            Borrowed = true;
            Caster = caster;
            Target = target;
            EffectScale = scale;
            EffectOffset = offset;
            EffectTurn = Quaternion.CreateFromRotationMatrix( Matrix4x4.CreateRotationX( rotation.X ) * Matrix4x4.CreateRotationY( rotation.Y ) * Matrix4x4.CreateRotationZ( rotation.Z ) );
        }

        public readonly ActorRig Caster;
        public readonly ActorRig Target;
        public float TargetDistance {
            get => Target.Position.Z;
            set => Target.Position = new Vector3( 0, 0, value );
        }

        public PreviewScene() {
            Caster = new ActorRig();
            Target = new ActorRig() { Position = new Vector3( 0, 0, 6 ), Rotation = Quaternion.CreateFromAxisAngle( Vector3.UnitY, MathF.PI ) };
            Apply();
            Caster.UsesSlotBindPoints = true;
            AppliedGeneration = Generation;
        }

        /// <summary>Where a binder's "goal" is, for strips that connect to it.</summary>
        public Vector3 Goal( AvfxBinder binder, float age ) => binder != null && binder.PropGoal.IsAssigned() ? PropertyPoint( binder.PropGoal, age ) : Target.Bone( "j_sebo_c" );

        /// <summary>The game's attachment scale of effects on each race (effects opt in with "VFX Scale").</summary>
        private static readonly Dictionary<string, float> RaceVfxScale = new() {
            ["c0101"] = 1f, ["c0201"] = 0.9f, ["c0301"] = 1.12f, ["c0401"] = 1.05f, ["c0501"] = 1.16f, ["c0601"] = 1.1f, ["c0701"] = 0.98f, ["c0801"] = 0.93f,
            ["c0901"] = 1.82f, ["c1001"] = 1.2f, ["c1101"] = 0.6f, ["c1201"] = 0.6f, ["c1301"] = 1.16f, ["c1401"] = 0.9f, ["c1501"] = 1.6f, ["c1601"] = 1.1f,
            ["c1701"] = 1.025f, ["c1801"] = 1.05f,
        };

        /// <summary>Scale an effect gets from its binder and its timeline entry.</summary>
        public float BinderScale( AvfxBinder binder ) => BoundScale( binder ) * EffectScale;

        private float BoundScale( AvfxBinder binder ) {
            if( binder == null || binder.GetData() is not (null or AvfxBinderDataPoint) ) return 1;
            var bone = 1f;
            if( binder.TransformScale.IsAssigned() && binder.TransformScale.Value != 0 ) {
                var m = PropertyMatrix( binder.PropStart, out _ );
                bone = new Vector3( m.M11, m.M12, m.M13 ).Length();
            }
            var bias = binder.VfxScaleBias.IsAssigned() ? binder.VfxScaleBias.Value : 1;
            var separate = binder.BET.On();
            if( !binder.VfxScaleEnabled.On() && ( separate || bias == 1 ) ) return bone;
            var vfx = binder.VfxScaleEnabled.On() ? RaceVfxScale.GetValueOrDefault( CharacterSetup.Current.Race, 1 ) : 1;
            return separate ? bone * ( ( vfx - 1 ) * bias + 1 ) : ( bone * vfx - 1 ) * bias + 1;
        }

        /// <summary>Actor-space frame of a binder property's target (bone by name, else bind point id; identity for ground / origin).</summary>
        private Matrix4x4 PropertyMatrix( AvfxBinderProperties prop, out ActorRig actor ) {
            actor = prop.BindPointType.IsAssigned() && prop.BindPointType.Value == BindPoint.Target ? Target : Caster;
            var kind = prop.BindTargetPointType.IsAssigned() ? prop.BindTargetPointType.Value : BindTargetPoint.ByName;
            if( kind != BindTargetPoint.ByName ) return Matrix4x4.Identity;
            return actor.BoneMatrix( prop.BinderName.Value?.TrimEnd( '\0' ) ) ?? actor.BindMatrix( prop.BindPointId.IsAssigned() ? prop.BindPointId.Value : 3 );
        }

        private static Quaternion RotationOf( Matrix4x4 matrix ) => Matrix4x4.Decompose( matrix, out _, out var rotation, out _ ) ? rotation : Quaternion.Identity;

        private Vector3 PropertyPoint( AvfxBinderProperties prop, float t, bool followOrientation = false ) {
            var frame = PropertyMatrix( prop, out var actor );
            var offset = CurveEval.Eval3( prop.Position, t, Vector3.Zero, Vector3.Zero, Shared );
            // The offset is in the bone's frame only when the binder follows its orientation, else in the actor's.
            if( followOrientation ) offset = Vector3.Transform( offset, RotationOf( frame ) );
            return actor.ToWorld( frame.Translation + offset );
        }

        private static readonly Random Shared = new( 7 );

        /// <summary>
        /// Binder position and orientation at a timeline age: Point/Camera sit on the start point, Linear moves from
        /// start to goal over the binder's life, Spline passes through start, 1, 2 and goal.
        /// </summary>
        public (Vector3 Position, Quaternion Rotation) Evaluate( AvfxBinder binder, float age ) {
            var (position, rotation) = EvaluateBinder( binder, age );
            return Borrowed ? (position + Vector3.Transform( EffectOffset, rotation ), rotation * EffectTurn) : (position, rotation);
        }

        private (Vector3 Position, Quaternion Rotation) EvaluateBinder( AvfxBinder binder, float age ) {
            if( binder == null ) return (Caster.Position, Caster.Rotation);
            var follow = binder.FollowingTargetOrientation.On() && binder.GetData() is (null or AvfxBinderDataPoint);
            var start = PropertyPoint( binder.PropStart, age, follow );
            // Life is the travel time in frames; -1 (tethers, auras) means the binder stays on its start point.
            var life = binder.Life.IsAssigned() ? binder.Life.Value : -1;
            var u = life > 0 ? Math.Clamp( age / life, 0, 1 ) : 0;

            switch( binder.GetData() ) {
                case AvfxBinderDataLinear:
                case AvfxBinderDataLinearAdjust: {
                    var goal = PropertyPoint( binder.PropGoal, age );
                    return (Vector3.Lerp( start, goal, u ), Facing( goal - start ));
                }
                case AvfxBinderDataSpline: {
                    var goal = PropertyPoint( binder.PropGoal, age );
                    // Control points left out lie on the straight way, so the path still reaches the goal evenly
                    var p1 = binder.Prop1.IsAssigned() ? PropertyPoint( binder.Prop1, age ) : Vector3.Lerp( start, goal, 1 / 3f );
                    var p2 = binder.Prop2.IsAssigned() ? PropertyPoint( binder.Prop2, age ) : Vector3.Lerp( start, goal, 2 / 3f );
                    var w = 1 - u;
                    var pos = w * w * w * start + 3 * w * w * u * p1 + 3 * w * u * u * p2 + u * u * u * goal;
                    return (pos, Facing( goal - start ));
                }
                default:
                    if( !follow ) return (start, Caster.Rotation);
                    var frame = PropertyMatrix( binder.PropStart, out var actor );
                    return (start, actor.Rotation * RotationOf( frame ));
            }
        }

        private Quaternion Facing( Vector3 direction ) {
            direction.Y = 0;
            if( direction.LengthSquared() < 1e-6f ) return Caster.Rotation;
            return Quaternion.CreateFromAxisAngle( Vector3.UnitY, MathF.Atan2( direction.X, direction.Z ) );
        }
    }
}
