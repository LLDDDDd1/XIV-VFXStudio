using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using VfxEditor.Standalone.Core;

namespace VfxEditor.Standalone.Preview {
    /// <summary>
    /// Rigid-body bone chain physics for the pose editor: lets animators attach dynamic rigid bodies with mass, radius,
    /// spring stiffness, damping, gravity, wind response, cone limits, ground collision (with bounce/friction) and character
    /// body capsule collisions to any bone or bone chain, preview live, and bake into a PoseLayer.
    /// </summary>
    public static class PoseRigidBody {
        public sealed class Body {
            public string Name { get; set; } = "";
            public string RootBone { get; set; } = "";
            public int ChainLength { get; set; } = 3;
            public bool Enabled { get; set; } = true;
            public float Mass { get; set; } = 1.0f;
            public float Radius { get; set; } = 0.045f;
            public float Stiffness { get; set; } = 14.0f;
            public float Damping { get; set; } = 0.12f;
            public float GravityScale { get; set; } = 1.0f;
            public float WindScale { get; set; } = 1.0f;
            public float Bounciness { get; set; } = 0.25f;
            public float Friction { get; set; } = 0.35f;
            public float MaxAngleDeg { get; set; } = 65f;
            public bool CollideGround { get; set; } = true;
            public bool CollideBody { get; set; } = true;
        }

        public sealed class Collider {
            public string Name { get; set; } = "";
            public string BoneA { get; set; } = "";
            public string BoneB { get; set; } = "";
            public Vector3 OffsetA { get; set; }
            public Vector3 OffsetB { get; set; }
            public float Radius { get; set; } = 0.11f;
            public bool Enabled { get; set; } = true;
        }

        public sealed record LiveCollider( string Name, Vector3 A, Vector3 B, float Radius );
        public sealed record LiveBody( Body Config, int[] Bones, Vector3[] Points );

        private sealed class State {
            public Vector3[] Pos = [];
            public Vector3[] Vel = [];
            public int[] Bones = [];
        }

        public static bool Enabled { get; set; } = true;
        public static bool ShowDebug { get; set; } = true;
        public static float Gravity { get; set; } = -9.81f;
        public static List<Body> Bodies { get; } = [];
        public static List<Collider> Colliders { get; } = [];

        private static readonly Dictionary<Body, State> States = new( ReferenceEqualityComparer.Instance );
        private static readonly Dictionary<int, Quaternion> Turn = [];
        private static readonly List<LiveBody> DrawnBodies = [];
        private static readonly List<LiveCollider> DrawnColliders = [];

        public static IReadOnlyDictionary<int, Quaternion> Turns => Turn;
        public static IReadOnlyList<LiveBody> LiveBodies => DrawnBodies;
        public static IReadOnlyList<LiveCollider> LiveColliders => DrawnColliders;

        public static void Reset() {
            States.Clear();
            Turn.Clear();
            DrawnBodies.Clear();
            DrawnColliders.Clear();
        }

        /// <summary>Resolves the chain of bone indices starting from RootBone down to descendants (first child at each step).</summary>
        public static int[] ResolveBones( HavokSkeleton skeleton, Body body ) {
            var root = skeleton.IndexOf( body.RootBone );
            if( root < 0 ) return [];
            var list = new List<int> { root };
            var maxLen = Math.Clamp( body.ChainLength, 1, 16 );
            var cur = root;
            for( var step = 1; step < maxLen; step++ ) {
                var child = -1;
                for( var i = 0; i < skeleton.Count; i++ ) {
                    if( skeleton.Parents[i] == cur ) { child = i; break; }
                }
                if( child < 0 ) break;
                list.Add( child );
                cur = child;
            }
            return [.. list];
        }

        /// <summary>Creates a rigid body starting at <paramref name="bone"/>, automatically counting descendants.</summary>
        public static Body AddFromBone( HavokSkeleton skeleton, string bone ) {
            var idx = skeleton.IndexOf( bone );
            var depth = 1;
            var cur = idx;
            while( cur >= 0 && depth < 10 ) {
                var next = -1;
                for( var i = 0; i < skeleton.Count; i++ ) if( skeleton.Parents[i] == cur ) { next = i; break; }
                if( next < 0 ) break;
                cur = next;
                depth++;
            }
            var body = new Body {
                Name = bone,
                RootBone = bone,
                ChainLength = Math.Max( 2, depth ),
                Mass = 1.0f,
                Radius = 0.045f,
                Stiffness = 14f,
                Damping = 0.14f,
                GravityScale = 1.0f,
                WindScale = 1.0f,
                MaxAngleDeg = 65f,
            };
            Bodies.Add( body );
            return body;
        }

        /// <summary>Auto-detects common secondary-motion chains (hair, tail, skirt, cloth, accessories) on the skeleton.</summary>
        public static int AutoDetect( HavokSkeleton skeleton ) {
            var added = 0;
            var existing = Bodies.Select( b => b.RootBone ).ToHashSet( StringComparer.OrdinalIgnoreCase );
            bool IsSecondary( string name ) =>
                name.Contains( "kami", StringComparison.OrdinalIgnoreCase ) ||
                name.Contains( "sippo", StringComparison.OrdinalIgnoreCase ) ||
                name.Contains( "sk_", StringComparison.OrdinalIgnoreCase ) ||
                name.Contains( "ex_h", StringComparison.OrdinalIgnoreCase ) ||
                name.Contains( "ex_c", StringComparison.OrdinalIgnoreCase ) ||
                name.Contains( "mimi", StringComparison.OrdinalIgnoreCase ) ||
                name.Contains( "ribbon", StringComparison.OrdinalIgnoreCase );

            for( var i = 0; i < skeleton.Count; i++ ) {
                var name = skeleton.Names[i];
                if( !IsSecondary( name ) || existing.Contains( name ) ) continue;
                var parent = skeleton.Parents[i];
                if( parent >= 0 && IsSecondary( skeleton.Names[parent] ) ) continue; // only chain roots
                var hasChild = false;
                for( var j = 0; j < skeleton.Count; j++ ) if( skeleton.Parents[j] == i ) { hasChild = true; break; }
                if( !hasChild ) continue;
                var b = AddFromBone( skeleton, name );
                if( name.Contains( "kami", StringComparison.OrdinalIgnoreCase ) || name.Contains( "ex_h", StringComparison.OrdinalIgnoreCase ) ) {
                    b.Mass = 0.5f; b.WindScale = 1.6f; b.Stiffness = 18f; b.Radius = 0.03f;
                }
                else if( name.Contains( "sippo", StringComparison.OrdinalIgnoreCase ) ) {
                    b.Mass = 1.2f; b.WindScale = 1.0f; b.Stiffness = 12f; b.Radius = 0.05f;
                }
                existing.Add( name );
                added++;
            }
            return added;
        }

        /// <summary>Builds active body colliders (default torso/head/pelvis/thigh capsules plus user-defined colliders).</summary>
        public static List<LiveCollider> BuildColliders( HavokSkeleton skeleton, Matrix4x4[] world ) {
            var list = new List<LiveCollider>();
            void Capsule( string name, string a, string b, Vector3 oa, Vector3 ob, float r ) {
                int ia = skeleton.IndexOf( a ), ib = string.IsNullOrEmpty( b ) ? ia : skeleton.IndexOf( b );
                if( ia < 0 || ib < 0 || ia >= world.Length || ib >= world.Length ) return;
                list.Add( new( name, Vector3.Transform( oa, world[ia] ), Vector3.Transform( ob, world[ib] ), r ) );
            }
            // Default anatomical body colliders so hair/skirts/weapons bounce off the character cleanly
            Capsule( "头部¦Head", "j_kao", "j_kao", new( 0, 0.04f, 0.01f ), new( 0, 0.12f, 0.01f ), 0.11f );
            Capsule( "胸腔¦Chest", "j_sebo_b", "j_sebo_c", Vector3.Zero, new( 0, 0.08f, 0 ), 0.135f );
            Capsule( "骨盆¦Pelvis", "j_kosi", "j_sebo_a", new( 0, -0.04f, 0 ), Vector3.Zero, 0.13f );
            Capsule( "左大腿¦L Thigh", "j_asi_a_l", "j_asi_c_l", Vector3.Zero, Vector3.Zero, 0.085f );
            Capsule( "右大腿¦R Thigh", "j_asi_a_r", "j_asi_c_r", Vector3.Zero, Vector3.Zero, 0.085f );
            Capsule( "左上臂¦L Arm", "j_ude_a_l", "j_ude_b_l", Vector3.Zero, Vector3.Zero, 0.055f );
            Capsule( "右上臂¦R Arm", "j_ude_a_r", "j_ude_b_r", Vector3.Zero, Vector3.Zero, 0.055f );

            foreach( var c in Colliders ) {
                if( c.Enabled ) Capsule( c.Name, c.BoneA, c.BoneB, c.OffsetA, c.OffsetB, Math.Max( 0.01f, c.Radius ) );
            }
            return list;
        }

        private static Vector3 TipOf( int lastBone, int prevBone, Matrix4x4[] world ) {
            var pos = world[lastBone].Translation;
            if( prevBone >= 0 && prevBone < world.Length ) {
                var dir = pos - world[prevBone].Translation;
                if( dir.LengthSquared() > 1e-6f ) return pos + Vector3.Normalize( dir ) * Math.Clamp( dir.Length() * 0.7f, 0.05f, 0.25f );
            }
            return pos + Vector3.TransformNormal( new Vector3( 0, -0.12f, 0 ), world[lastBone] );
        }

        /// <summary>Advances all enabled rigid bodies by one frame (1/30 s) using 4 physics substeps (120 Hz).</summary>
        public static void Advance( BoneTransform[] local, HavokSkeleton skeleton, float timeSec ) {
            Turn.Clear();
            DrawnBodies.Clear();
            DrawnColliders.Clear();
            if( !Enabled || Bodies.Count == 0 || skeleton == null ) return;

            var world = skeleton.WorldMatrices( local );
            var colliders = BuildColliders( skeleton, world );
            DrawnColliders.AddRange( colliders );

            const int substeps = 4;
            const float dt = ( 1f / 30f ) / substeps;

            foreach( var body in Bodies ) {
                if( !body.Enabled ) continue;
                var bones = ResolveBones( skeleton, body );
                if( bones.Length == 0 ) continue;

                // Points: bones[0..N-1] + virtual tip point (so even a single-bone rigid body can swing!)
                int nPts = bones.Length + 1;
                var animated = new Vector3[nPts];
                for( var i = 0; i < bones.Length; i++ ) animated[i] = world[bones[i]].Translation;
                animated[nPts - 1] = TipOf( bones[^1], bones.Length >= 2 ? bones[^2] : skeleton.Parents[bones[0]], world );

                var lengths = new float[nPts];
                for( var i = 1; i < nPts; i++ ) lengths[i] = Math.Max( 0.01f, Vector3.Distance( animated[i - 1], animated[i] ) );

                if( !States.TryGetValue( body, out var state ) || state.Pos.Length != nPts || !state.Bones.SequenceEqual( bones ) ) {
                    state = new State { Pos = ( Vector3[] )animated.Clone(), Vel = new Vector3[nPts], Bones = bones };
                    States[body] = state;
                }

                float invMass = 1f / Math.Max( 0.1f, body.Mass );
                float damp = MathF.Pow( Math.Clamp( 1f - body.Damping, 0.01f, 1f ), 1f / substeps );
                float maxAngleRad = Math.Clamp( body.MaxAngleDeg, 2f, 179f ) * ( MathF.PI / 180f );
                float radius = Math.Max( 0.005f, body.Radius );

                for( var step = 0; step < substeps; step++ ) {
                    float tSub = timeSec + step * dt;
                    state.Pos[0] = animated[0];
                    state.Vel[0] = Vector3.Zero;

                    for( var i = 1; i < nPts; i++ ) {
                        var grav = new Vector3( 0, Gravity * body.GravityScale, 0 );
                        var windVel = PoseWind.SampleAt( state.Pos[i], tSub );
                        // Aerodynamic drag force proportional to (wind - vel) * WindScale / Mass
                        var windAcc = PoseWind.Enabled ? ( windVel - state.Vel[i] ) * ( Math.Max( 0f, body.WindScale ) * 1.8f * invMass ) : Vector3.Zero;
                        // Spring restoration toward animated pose
                        var springAcc = ( animated[i] - state.Pos[i] ) * ( Math.Max( 0f, body.Stiffness ) * invMass );

                        state.Vel[i] = ( state.Vel[i] + ( grav + windAcc + springAcc ) * dt ) * damp;
                        // Clamp runaway velocities
                        if( state.Vel[i].LengthSquared() > 225f ) state.Vel[i] = Vector3.Normalize( state.Vel[i] ) * 15f;
                        state.Pos[i] += state.Vel[i] * dt;
                    }

                    // Position-based constraints: collisions + segment length + cone limit
                    for( var iter = 0; iter < 3; iter++ ) {
                        for( var i = 1; i < nPts; i++ ) {
                            // Ground collision (y = 0) with restitution & tangential friction
                            if( body.CollideGround && state.Pos[i].Y < radius ) {
                                state.Pos[i].Y = radius;
                                if( state.Vel[i].Y < 0 ) {
                                    state.Vel[i].Y = -state.Vel[i].Y * Math.Clamp( body.Bounciness, 0f, 0.95f );
                                    float keepTan = Math.Clamp( 1f - body.Friction, 0f, 1f );
                                    state.Vel[i].X *= keepTan;
                                    state.Vel[i].Z *= keepTan;
                                }
                            }
                            // Character body capsule collisions
                            if( body.CollideBody ) {
                                foreach( var col in colliders ) {
                                    var push = PushOutCapsule( state.Pos[i], radius, col.A, col.B, col.Radius, out var normal );
                                    if( push.LengthSquared() > 1e-10f ) {
                                        state.Pos[i] += push;
                                        var vn = Vector3.Dot( state.Vel[i], normal );
                                        if( vn < 0 ) state.Vel[i] -= ( 1f + Math.Clamp( body.Bounciness, 0f, 0.8f ) ) * vn * normal;
                                    }
                                }
                            }
                            // Segment length + cone angle constraint relative to parent animated direction
                            var prev = state.Pos[i - 1];
                            var dir = state.Pos[i] - prev;
                            var animDir = animated[i] - animated[i - 1];
                            dir = dir.LengthSquared() < 1e-10f ? ( animDir.LengthSquared() > 1e-10f ? Vector3.Normalize( animDir ) : -Vector3.UnitY ) : Vector3.Normalize( dir );
                            if( animDir.LengthSquared() > 1e-10f && maxAngleRad < MathF.PI - 0.02f ) {
                                var refDir = Vector3.Normalize( animDir );
                                var dot = Math.Clamp( Vector3.Dot( refDir, dir ), -1f, 1f );
                                var angle = MathF.Acos( dot );
                                if( angle > maxAngleRad ) {
                                    dir = Vector3.Normalize( Vector3.Transform( refDir, Quaternion.Slerp( Quaternion.Identity, PoseIk.FromTo( refDir, dir ), maxAngleRad / angle ) ) );
                                }
                            }
                            var corrected = prev + dir * lengths[i];
                            state.Vel[i] += ( corrected - state.Pos[i] ) * ( 0.35f / dt );
                            state.Pos[i] = corrected;
                        }
                    }
                }

                // Convert simulated point chain back into bone local rotations
                var parentMat = skeleton.Parents[bones[0]] < 0 ? Matrix4x4.Identity : world[skeleton.Parents[bones[0]]];
                for( var i = 0; i < bones.Length; i++ ) {
                    int b = bones[i];
                    var restMat = local[b].ToMatrix() * parentMat;
                    var invRest = Matrix4x4.Invert( restMat, out var inv ) ? inv : Matrix4x4.Identity;
                    var animLocalDir = Vector3.TransformNormal( animated[i + 1] - animated[i], invRest );
                    var simLocalDir = Vector3.TransformNormal( state.Pos[i + 1] - state.Pos[i], invRest );
                    if( animLocalDir.LengthSquared() > 1e-10f && simLocalDir.LengthSquared() > 1e-10f ) {
                        var delta = PoseIk.FromTo( animLocalDir, simLocalDir );
                        Turn[b] = delta;
                        var posed = local[b] with { Rotation = Quaternion.Normalize( local[b].Rotation * delta ) };
                        parentMat = posed.ToMatrix() * parentMat;
                    }
                    else {
                        parentMat = restMat;
                    }
                }

                DrawnBodies.Add( new LiveBody( body, bones, ( Vector3[] )state.Pos.Clone() ) );
            }
        }

        private static Vector3 PushOutCapsule( Vector3 p, float r, Vector3 a, Vector3 b, float cr, out Vector3 normal ) {
            var ab = b - a;
            var len2 = ab.LengthSquared();
            var t = len2 < 1e-8f ? 0f : Math.Clamp( Vector3.Dot( p - a, ab ) / len2, 0f, 1f );
            var closest = a + ab * t;
            var diff = p - closest;
            var dist = diff.Length();
            var minDist = r + cr;
            if( dist >= minDist ) { normal = Vector3.UnitY; return Vector3.Zero; }
            normal = dist > 1e-6f ? diff / dist : Vector3.UnitY;
            return normal * ( minDist - dist );
        }

        /// <summary>Applies the rotations solved by the last <see cref="Advance"/> step onto a local pose.</summary>
        public static void Apply( BoneTransform[] local ) {
            if( !Enabled ) return;
            foreach( var (bone, turn) in Turn ) {
                if( bone >= 0 && bone < local.Length ) local[bone].Rotation = Quaternion.Normalize( local[bone].Rotation * turn );
            }
        }

        /// <summary>
        /// Bakes all enabled rigid bodies (with live wind) over [from..to] into a new PoseLayer on top, then simplifies keys
        /// and turns off live rigid body simulation so it doesn't double-apply.
        /// </summary>
        public static (int Frames, int Bones, int Keys)? BakeToLayer( HavokSkeleton skeleton, Func<int, BoneTransform[]> poseAtFrame, int from, int to, string layerName, float tolerance = 0.3f ) {
            if( skeleton == null || Bodies.All( b => !b.Enabled ) || to <= from ) return null;
            var wasEnabled = Enabled;
            Enabled = true;
            Reset();
            var turns = new Dictionary<int, List<(int Frame, Quaternion Turn)>>();

            var first = poseAtFrame( from );
            for( var i = 0; i < 45; i++ ) Advance( ( BoneTransform[] )first.Clone(), skeleton, from / 30f );

            for( var frame = from; frame <= to; frame++ ) {
                var pose = poseAtFrame( frame );
                Advance( pose, skeleton, frame / 30f );
                foreach( var (bone, delta) in Turn ) {
                    var rot = pose[bone].Rotation;
                    var layerTurn = Quaternion.Normalize( rot * delta * Quaternion.Inverse( rot ) );
                    if( !turns.TryGetValue( bone, out var list ) ) turns[bone] = list = [];
                    list.Add( (frame, layerTurn) );
                }
            }

            if( turns.Count == 0 ) { Enabled = wasEnabled; return null; }
            PoseLayer.Choose( PoseLayer.Layers.Count - 1 );
            PoseLayer.AddLayer( layerName );
            var names = new List<string>();
            foreach( var (bone, list) in turns ) {
                var name = skeleton.Names[bone];
                names.Add( name );
                if( list[0].Frame > from ) PoseLayer.Set( name, from, Vector3.Zero, Vector3.Zero, true, channels: PoseLayer.TurnKey );
                foreach( var (frame, q) in list ) PoseLayer.Set( name, frame, PoseLayer.Degrees( q ), Vector3.Zero, true, channels: PoseLayer.TurnKey );
            }
            PoseLayer.Reduce( names, tolerance );
            Enabled = false;
            Reset();
            return (to - from + 1, names.Count, names.Sum( n => PoseLayer.Bones.TryGetValue( n, out var k ) ? k.Count : 0 ));
        }
    }
}
