using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using VfxEditor.Standalone.Core;
using VfxEditor.TmbFormat;
using VfxEditor.TmbFormat.Entries;

namespace VfxEditor.Standalone.Preview {
    /// <summary>
    /// A skill as the game plays it: the action timeline (chara/action/….tmb) starts animations by clip name, and each
    /// animation's own embedded timeline starts more effects. Flattened into one list of events at 30 frames per second.
    /// </summary>
    public sealed class SkillTimeline {
        public const int FramesPerSecond = 30;

        public sealed record Motion( float Start, float Length, PapClips.Clip Clip, float From, float Speed, HavokSkeleton Tracks, bool OwnRace );
        public sealed record Effect( float Start, float Length, string Path, BindUser Origin, BindUser Goal, BindType Part, short BindPoint, Vector3 Scale, Vector3 Rotation, Vector3 Position, Vector4 Color, string From, int Actor );

        public string Source { get; private init; } = "";
        public readonly List<Motion> Motions = [];
        public readonly List<Effect> Effects = [];
        public readonly List<string> Notes = [];
        public float Length { get; private set; }
        /// <summary>Animation folder of the weapon it is performed with (bt_2kt_emp, …), or null.</summary>
        public string Weapon => WeaponMounts.FolderOf( Key );

        private string Race, Key;
        private readonly Dictionary<string, PapClips> Paps = [];
        private Dictionary<string, (PapClips.Clip Clip, string Race)> ModClips;

        /// <summary>Action timelines worth offering: the open mod's, or the game's matching a search.</summary>
        public static bool IsSkill( string path ) => path.StartsWith( "chara/action/", StringComparison.OrdinalIgnoreCase ) && path.EndsWith( ".tmb", StringComparison.OrdinalIgnoreCase );

        public static SkillTimeline Load( string tmbPath, string race ) {
            var data = FormatRegistry.ReadBytes( tmbPath, out _ );
            var tmb = new TmbFile( new BinaryReader( new MemoryStream( data ) ), false );
            var key = tmbPath.Replace( '\\', '/' );
            var at = key.IndexOf( "chara/action/", StringComparison.OrdinalIgnoreCase );
            var skill = new SkillTimeline { Source = tmbPath, Race = race, Key = at < 0 ? Path.GetFileNameWithoutExtension( key ) : key[( at + 13 )..^4].ToLowerInvariant() };
            skill.Add( tmb, 0, 0, float.MaxValue, 1, "tmb", 0 );
            try { skill.FindStance(); }
            catch( Exception e ) { skill.Notes.Add( "idle: " + e.Message ); }
            skill.Length = Math.Max( Value<int>( tmb.HeaderTmdh, "Length", 0 ),
                skill.Motions.Select( m => m.Start + m.Length ).Concat( skill.Effects.Select( e => e.Start + e.Length ) ).DefaultIfEmpty( 0 ).Max() );
            return skill;
        }

        /// <summary>Upstream keeps entry fields private for its editor.</summary>
        private static T Value<T>( object entry, string field, T fallback = default ) {
            for( var type = entry.GetType(); type != null; type = type.BaseType ) {
                var parsed = type.GetField( field, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public )?.GetValue( entry );
                if( parsed == null ) continue;
                var value = ( parsed.GetType().GetProperty( "Value" )?.GetValue( parsed ) ) ?? parsed.GetType().GetField( "Value" )?.GetValue( parsed );
                return value is T t ? t : value is IConvertible && typeof( T ).IsPrimitive ? ( T )Convert.ChangeType( value, typeof( T ) ) : fallback;
            }
            return fallback;
        }

        /// <summary>Adds a timeline's events: frames [from, to) of it, starting at a skill frame and running at a speed.</summary>
        private void Add( TmbFile tmb, float start, float from, float to, float speed, string source, int depth ) {
            for( var a = 0; a < tmb.Actors.Count; a++ ) {
                foreach( var entry in tmb.Actors[a].Tracks.SelectMany( t => t.Entries ) ) {
                    float time = Value<short>( entry, "Time" );
                    if( time < from || time >= to ) continue;
                    var at = start + ( time - from ) / speed;
                    switch( entry ) {
                        case C010: AddMotion( entry, at, depth ); break;
                        case C012:
                            Effects.Add( new Effect( at, Math.Max( 1, Value<int>( entry, "Duration", 30 ) ), Value<string>( entry, "Path", "" ).TrimEnd( ( char )0 ),
                                Value<BindUser>( entry, "BindOrigin1" ), Value<BindUser>( entry, "BindOrigin2" ), Value<BindType>( entry, "BindType1" ), Value<short>( entry, "BindId1" ),
                                Value( entry, "Scale", Vector3.One ), Value<Vector3>( entry, "Rotation" ), Value<Vector3>( entry, "Position" ), Value( entry, "RGBA", Vector4.One ), source, a ) );
                            break;
                        case C173:
                            Effects.Add( new Effect( at, 30, Value<string>( entry, "Path", "" ).TrimEnd( ( char )0 ),
                                Value<BindUser>( entry, "BindOrigin1" ), BindUser.Default, Value<BindType>( entry, "BindType1" ), Value<short>( entry, "BindId1" ),
                                Vector3.One, Vector3.Zero, Vector3.Zero, Vector4.One, source, a ) );
                            break;
                    }
                }
            }
        }

        private void AddMotion( TmbEntry entry, float at, int depth ) {
            var name = Value<string>( entry, "Path", "" ).TrimEnd( ( char )0 );
            // cf… clips are facial expressions; the preview animates the body.
            if( name.StartsWith( "cf" ) || depth > 0 ) return;
            if( FindClip( name ) is not { } found ) { Notes.Add( $"动作未找到 animation not found: {name}" ); return; }
            var frames = found.Clip.Animation.Duration * FramesPerSecond;
            float from = 0, speed = 1, length = frames;
            if( ( Value<AnimationFlags>( entry, "Flags" ) & AnimationFlags.Time_Control_Enabled ) != 0 ) {
                // Plays a stretch of the animation over the entry's duration.
                var end = Value<float>( entry, "AnimationEnd" );
                from = Value<float>( entry, "AnimationStart" );
                length = Math.Max( 1, Value<int>( entry, "Duration", 50 ) );
                if( end > from ) speed = ( end - from ) / length;
            }
            Motions.Add( new Motion( at, length, found.Clip, from, speed, CharacterSetup.LoadSkeleton( found.Race, vanilla: true ), found.Race == Race ) );
            Add( found.Clip.Timeline, at, from, from + length * speed, speed, name, depth + 1 );
        }

        // ===== Animations =====

        /// <summary>Animation folders of the weapon the skill belongs to: named in its key (ws/bt_2kt_emp/…) or implied (ability/2kt_samrai/…).</summary>
        private IEnumerable<string> WeaponFolders() {
            if( WeaponMounts.FolderOf( Key ) is { } folder ) yield return folder;
        }

        /// <summary>The stance the skill starts from and returns to: the weapon's battle idle.</summary>
        public Motion Stance { get; private set; }

        private void FindStance() {
            foreach( var folder in WeaponFolders() ) foreach( var race in CharacterSetup.Ancestry( Race ) ) {
                var clip = Pap( $"chara/human/{race}/animation/a0001/{folder}/resident/idle.pap" )?.Clips.FirstOrDefault( c => !c.IsFace && c.Name == "cbbm_id0" );
                if( clip == null ) continue;
                Stance = new Motion( 0, clip.Animation.Duration * FramesPerSecond, clip, 0, 1, CharacterSetup.LoadSkeleton( race, vanilla: true ), race == Race );
                return;
            }
        }

        private static byte[] Read( string path ) => EffectMod.Resolve( path ) is { } file ? File.ReadAllBytes( file )
            : Dalamud.GameFileExists( path ) ? Dalamud.DataManager.GetFile( path ).Data : null;

        private PapClips Pap( string path ) {
            if( Paps.TryGetValue( path, out var pap ) ) return pap;
            try { pap = Read( path ) is { } data ? new PapClips( data, path ) : null; }
            catch( Exception e ) { Notes.Add( $"{Path.GetFileName( path )}: {e.Message}" ); }
            return Paps[path] = pap;
        }

        /// <summary>
        /// A body clip by name: from the skill's own .pap (shared or weapon-specific folder) or another one in the open mod,
        /// for this race or the nearest one it borrows animations from.
        /// </summary>
        private (PapClips.Clip Clip, string Race)? FindClip( string name ) {
            var races = CharacterSetup.Ancestry( Race ).ToList();
            var folders = WeaponFolders().Append( "bt_common" ).ToList();
            foreach( var pack in new[] { Key, "resident/sub", "resident/action" } ) foreach( var race in races ) foreach( var folder in folders ) {
                var clip = Pap( $"chara/human/{race}/animation/a0001/{folder}/{pack}.pap" )?.Clips.FirstOrDefault( c => c.Name == name && !c.IsFace );
                if( clip != null ) return (clip, race);
            }
            if( ModClips == null ) {
                ModClips = [];
                foreach( var entry in EffectMod.Files( "pap" ).OrderByDescending( e => e.Default ) ) {
                    var race = races.FirstOrDefault( r => entry.GamePath.Contains( $"/{r}/" ) );
                    if( race == null ) continue;
                    try {
                        foreach( var clip in new PapClips( File.ReadAllBytes( EffectMod.Extract( entry ) ), entry.GamePath ).Clips.Where( c => !c.IsFace ) )
                            if( !ModClips.TryGetValue( clip.Name, out var other ) || races.IndexOf( race ) < races.IndexOf( other.Race ) ) ModClips[clip.Name] = (clip, race);
                    }
                    catch( Exception e ) { Notes.Add( $"{Path.GetFileName( entry.GamePath )}: {e.Message}" ); }
                }
            }
            return ModClips.TryGetValue( name, out var found ) ? found : null;
        }
    }
}
