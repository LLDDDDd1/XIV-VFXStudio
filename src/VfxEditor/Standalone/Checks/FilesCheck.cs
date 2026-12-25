using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using VfxEditor.AvfxFormat;
using VfxEditor.FileBrowser;
using VfxEditor.Formats.TextureFormat.Textures;
using VfxEditor.Interop.Havok;
using VfxEditor.ScdFormat;
using VfxEditor.SklbFormat;
using VfxEditor.Standalone.Core;
using VfxEditor.TmbFormat;

namespace VfxEditor.Standalone.Checks {
    /// <summary>
    /// Saving where it cannot be saved and importing what cannot be read: it is said, nothing is changed and nothing breaks off;
    /// and what is exported is what was edited.
    /// </summary>
    public static class FilesCheck {
        private const string Skeleton = "chara/human/c0101/skeleton/met/m0239/skl_c0101m0239.sklb", Timeline = "chara/action/ws/bt_2sw_emp/ws_s01.tmb", Sound = "sound/battle/wep/2katana_02.scd";

        public static int Run( string blank, string folder, Action<string> say ) {
            var problems = 0;
            void Wrong( string text ) { problems++; say( $"FAIL {text}" ); }
            void Part( string name, Action check ) {
                var before = problems;
                try { check(); }
                catch( Exception e ) { Wrong( $"{name}: {e}" ); }
                say( $"{name}: {problems - before} problems" );
            }
            var told = new List<Notices.Notice>();
            void Hear( Notices.Notice notice ) { lock( told ) told.Add( notice ); }
            Notices.Told += Hear;
            Directory.CreateDirectory( folder );
            try {
                Part( "opening", () => Opening( folder, Wrong ) );
                Part( "saving", () => Saving( folder, told, Wrong ) );
                Part( "skeleton", () => Bones( folder, Wrong ) );
                Part( "timeline", () => Timelines( folder, Wrong ) );
                Part( "sound", () => Sounds( folder, told, Wrong ) );
                Part( "texture", () => Textures( folder, Wrong ) );
                Part( "effect", () => Effects( blank, folder, Wrong ) );
            }
            finally {
                Notices.Told -= Hear;
                FileBrowserManager.SaveWindow = null;
            }
            return problems;
        }

        private static byte[] Game( string path ) => FormatRegistry.ReadBytes( path, out _ );

        /// <summary>Files that are not what their name says: nothing, noise, and a good one cut short.</summary>
        private static IEnumerable<(string What, string Path)> Bad( string folder, string extension, byte[] good ) {
            var noise = new byte[5000];
            new Random( 7 ).NextBytes( noise );
            foreach( var (what, data) in new[] { ("empty", Array.Empty<byte>()), ("noise", noise), ("cut", good[..( good.Length / 3 )]) } ) {
                var path = Path.Combine( folder, $"{what}.{extension}" );
                File.WriteAllBytes( path, data );
                yield return (what, path);
            }
        }

        private static bool Throws( Action action ) {
            try { action(); return false; }
            catch( Exception e ) when( e is not ( NullReferenceException or OutOfMemoryException ) ) { return true; }
        }

        /// <summary>Every format, given something that is not one: refused, neither opened as an empty file nor read forever.</summary>
        private static void Opening( string folder, Action<string> wrong ) {
            foreach( var format in FormatRegistry.Formats ) foreach( var (what, path) in Bad( folder, format.Extension, new byte[300] ) ) {
                var taken = true;
                var reading = new Thread( () => {
                    try { FormatRegistry.Parse( File.ReadAllBytes( path ), path, verify: false ); }
                    catch( Exception ) { taken = false; }
                } ) { IsBackground = true };
                reading.Start();
                if( !reading.Join( 10000 ) ) wrong( $"{what} .{format.Extension} is read forever" );
                else if( taken ) wrong( $"{what} .{format.Extension} is opened" );
            }
        }

        private static void Saving( string folder, List<Notices.Notice> told, Action<string> wrong ) {
            var (answer, asked, answered) = ("", 0, new List<bool>());
            FileBrowserManager.SaveWindow = ( _, _ ) => { asked++; return answer; };
            void Save( string to ) {
                answer = to;
                told.Clear();
                FileBrowserManager.SaveFileDialog( "", ".bin", "name", "bin", ( ok, path ) => { answered.Add( ok ); if( ok ) File.WriteAllBytes( path, [1, 2, 3] ); } );
                FileBrowserManager.Draw();
            }
            var good = Path.Combine( folder, "good.bin" );
            Save( good );
            if( !File.Exists( good ) || told.Count != 1 || told[0].Written != good || told[0].Problem ) wrong( "a file that was written is not told" );
            Save( Path.Combine( folder, "missing", "x.bin" ) );
            if( told.Count != 1 || !told[0].Problem || told[0].Again == null ) { wrong( "a folder that is not there is not told, or there is no second try" ); return; }
            var before = asked;
            answer = Path.Combine( folder, "second.bin" );
            told[0].Again();
            FileBrowserManager.Draw();
            if( asked != before + 1 || !File.Exists( answer ) ) wrong( "another place does not write it" );
            var held = Path.Combine( folder, "held.bin" );
            File.WriteAllBytes( held, [9] );
            using( new FileStream( held, FileMode.Open, FileAccess.Read, FileShare.None ) ) Save( held );
            if( told.Count != 1 || !told[0].Problem || !File.ReadAllBytes( held ).SequenceEqual( new byte[] { 9 } ) ) wrong( "a file in use is not told, or was changed" );
            answered.Clear();
            Save( "" );
            if( told.Count != 0 || !answered.SequenceEqual( [false] ) ) wrong( "giving up is not taken as such" );
        }

        private static void Bones( string folder, Action<string> wrong ) {
            var file = ( SklbFile )FormatRegistry.Parse( Game( Skeleton ), Skeleton, verify: false );
            var bone = file.Bones.Named( "j_ex_met_a" ) ?? throw new InvalidDataException( "no j_ex_met_a" );
            var place = bone.Position.Value;
            bone.Position.Value = place with { Y = 0.6f };
            var hkx = Path.Combine( folder, "bones.hkx" );
            File.WriteAllBytes( hkx, file.Bones.HavokBytes() );
            var read = new HavokBones( hkx, true ).Bones;
            if( read.Count != file.Bones.Bones.Count || MathF.Abs( read.First( b => b.Name.Value == "j_ex_met_a" ).Position.Value.Y - 0.6f ) > 1e-5f ) wrong( "the .hkx has not the bones as edited" );
            foreach( var (what, path) in Bad( folder, "hkx", File.ReadAllBytes( hkx ) ) ) if( new HavokBones( path, true ).Bones.Count != 0 ) wrong( $"{what} .hkx gives bones" );
        }

        private static void Timelines( string folder, Action<string> wrong ) {
            var data = Game( Timeline );
            foreach( var (what, path) in Bad( folder, "tmb", data ) ) if( !Throws( () => TmbFile.FromPapEmbedded( path, null ) ) ) wrong( $"{what} .tmb is taken" );
            var good = Path.Combine( folder, "good.tmb" );
            File.WriteAllBytes( good, data );
            if( !TmbFile.FromPapEmbedded( good, null ).ToBytes().SequenceEqual( data ) ) wrong( "a good .tmb is not read" );
            var file = ( TmbFile )FormatRegistry.Parse( data, Timeline, verify: false );
            var before = file.ToBytes();
            foreach( var (what, path) in Bad( folder, "tmbtrack", file.Actors[0].Tracks[0].ToBytes() ) ) {
                if( !Throws( () => file.Actors[0].ImportTrack( File.ReadAllBytes( path ) ) ) ) wrong( $"{what} .tmbtrack is taken" );
                if( !file.ToBytes().SequenceEqual( before ) ) wrong( $"{what} .tmbtrack changed the timeline" );
            }
        }

        private static void Sounds( string folder, List<Notices.Notice> told, Action<string> wrong ) {
            var file = ( ScdFile )FormatRegistry.Parse( Game( Sound ), Sound, verify: false );
            var before = file.ToBytes();
            var entry = file.Audio.First( a => a.DataLength > 0 );
            foreach( var (what, path) in Bad( folder, "wav", new byte[400] ).Append( ("other", Path.Combine( folder, "good.bin" )) ) ) {
                lock( told ) told.Clear();
                file.Import( path, entry );
                if( !SpinWait.SpinUntil( () => { lock( told ) return told.Count > 0; }, 10000 ) ) wrong( $"{what} sound is not told" );
                else if( !told[0].Problem ) wrong( $"{what} sound is taken" );
                if( !file.ToBytes().SequenceEqual( before ) ) wrong( $"{what} sound changed the file" );
            }
        }

        private static void Textures( string folder, Action<string> wrong ) {
            const string game = "vfx/common/texture/check.atex";
            var good = Path.Combine( folder, "good.png" );
            File.WriteAllBytes( good, Preview.FrameCapture.EncodePng( 16, 16, [.. Enumerable.Repeat( ( byte )200, 16 * 16 * 4 )] ) );
            var place = Path.Combine( folder, "texture.atex" );
            var texture = new TextureReplace( game, place );
            texture.ImportFile( good );
            var before = File.ReadAllBytes( place );
            foreach( var extension in new[] { "png", "atex", "dds" } ) foreach( var (what, path) in Bad( folder, extension, extension == "png" ? File.ReadAllBytes( good ) : before[..60] ) ) {
                if( !Throws( () => texture.ImportFile( path ) ) ) wrong( $"{what} .{extension} is taken" );
                if( !File.ReadAllBytes( place ).SequenceEqual( before ) ) wrong( $"{what} .{extension} took the picture's place" );
            }
            if( Directory.GetFiles( folder, "*.new*" ).Length > 0 ) wrong( "half made textures stay behind" );
        }

        private static void Effects( string blank, string folder, Action<string> wrong ) {
            var file = ( AvfxFile )FormatRegistry.Parse( File.ReadAllBytes( blank ), blank, verify: false );
            var particle = new EffectLinks( file ).CreateLasting();
            var path = Path.Combine( folder, "good.vfxedit2" );
            AvfxFile.Export( [particle], path, true );
            var good = File.ReadAllBytes( path );
            var before = file.ToBytes();
            foreach( var (what, bad) in Bad( folder, "vfxedit2", good ) ) {
                if( !Throws( () => file.Import( bad ) ) ) wrong( $"{what} .vfxedit2 is taken" );
                if( !file.ToBytes().SequenceEqual( before ) ) wrong( $"{what} .vfxedit2 changed the effect" );
            }
            file.Import( path );
            if( file.Main.Particles.Count != 2 ) wrong( "a good .vfxedit2 is not imported after bad ones" );
        }
    }
}
