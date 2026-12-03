using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using VfxEditor.AvfxFormat;
using VfxEditor.Standalone.Core;
using VfxEditor.TmbFormat.Entries;

namespace VfxEditor.Standalone.Preview {
    /// <summary>Plays a whole skill on the preview character: its animations, and every effect at its moment.</summary>
    public sealed class SkillPlayer {
        private const float BlendFrames = 5;

        public readonly SkillTimeline Skill;
        public readonly PreviewScene Scene;
        public readonly List<AvfxRuntime> Effects = [];
        /// <summary>Frames played so far (30 per second).</summary>
        public float Time { get; private set; }
        public bool Finished => Time >= Skill.Length + 90 || Time >= Skill.Length && Effects.All( e => e.Particles.Count == 0 );

        /// <summary>Lets an editor supply the file it has open for an effect path, so edits show while the skill plays.</summary>
        public Func<string, AvfxFile> OpenFile;

        private readonly Dictionary<string, AvfxFile> Files = [];
        private readonly List<SkillTimeline.Effect> Order;
        private int Next;

        public SkillPlayer( SkillTimeline skill, float targetDistance = 6 ) {
            Skill = skill;
            CharacterSetup.HoldWeapon( skill.Weapon );
            Scene = new PreviewScene { TargetDistance = targetDistance };
            Order = [.. skill.Effects.OrderBy( e => e.Start )];
            // Parse every effect up front, so playback does not stop for files.
            foreach( var path in Order.Select( e => e.Path ).Distinct() ) Load( path );
            Pose( 0 );
        }

        public void Reset() {
            Time = 0;
            Next = 0;
            Effects.Clear();
            Pose( 0 );
        }

        /// <summary>Advances one frame.</summary>
        public void Step() {
            Scene.Refresh();
            Pose( Time );
            for( ; Next < Order.Count && Order[Next].Start <= Time; Next++ ) Start( Order[Next] );
            foreach( var effect in Effects ) effect.Step();
            Effects.RemoveAll( e => e.Finished );
            Time += 1;
        }

        private void Start( SkillTimeline.Effect e ) {
            var file = OpenFile?.Invoke( e.Path ) ?? Load( e.Path );
            if( file == null ) return;
            ActorRig Actor( BindUser user, ActorRig fallback ) => user switch { BindUser.Caster => Scene.Caster, BindUser.Target => Scene.Target, _ => fallback };
            var origin = Actor( e.Origin, Scene.Caster );
            if( e.Part is BindType.Weapon or BindType.Offhand ) origin = origin.Weapon( e.Part == BindType.Offhand );
            var scene = new PreviewScene( origin, Actor( e.Goal, Scene.Target ), e.Scale.X, e.Rotation, e.Position );
            Effects.Add( new AvfxRuntime( file, 1234 + Next, scene ) { Tint = e.Color } );
        }

        private AvfxFile Load( string path ) {
            if( Files.TryGetValue( path, out var file ) ) return file;
            try { file = FormatRegistry.Parse( FormatRegistry.ReadBytes( path, out _ ), path, verify: false ) as AvfxFile; }
            catch( Exception e ) { Skill.Notes.Add( $"{path}: {e.Message}" ); }
            return Files[path] = file;
        }

        /// <summary>Poses the caster for a moment of the skill, easing between its stance and the animations.</summary>
        public void Pose( float time ) {
            var skeleton = Scene.Caster.Skeleton;
            if( skeleton == null ) return;
            var pose = Local( skeleton, Skill.Stance, Skill.Stance == null ? 0 : time % Skill.Stance.Length );
            foreach( var motion in Skill.Motions.OrderBy( m => m.Start ) ) {
                var age = time - motion.Start;
                if( age < 0 || age > motion.Length + BlendFrames ) continue;
                var next = Local( skeleton, motion, Math.Min( age, motion.Length ) );
                var weight = Math.Clamp( Math.Min( motion.Start == 0 ? 1 : ( age + 1 ) / BlendFrames, 1 - ( age - motion.Length ) / BlendFrames ), 0, 1 );
                for( var i = 0; i < pose.Length; i++ ) pose[i] = BoneTransform.Blend( pose[i], next[i], weight );
            }
            Scene.Caster.SetPose( skeleton.WorldMatrices( pose ) );
        }

        private static BoneTransform[] Local( HavokSkeleton skeleton, SkillTimeline.Motion motion, float frame ) {
            var local = ( BoneTransform[] )( motion == null ? PreviewScene.ActorIdle ?? skeleton.ReferencePose : skeleton.ReferencePose ).Clone();
            if( motion != null ) CharacterSetup.ApplyAnimation( local, skeleton, motion.Clip.Animation, ( motion.From + frame * motion.Speed ) / SkillTimeline.FramesPerSecond, motion.Tracks, motion.OwnRace );
            return local;
        }
    }
}
