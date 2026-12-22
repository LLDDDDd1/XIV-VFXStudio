using System;
using System.IO;
using System.Linq;
using VfxEditor.Standalone.Preview;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// Creates minimal valid blank files for standalone editors so authors can start from scratch (notably .pap, .avfx,
    /// .tmb, .phyb, .scd, .sklb, .eid) and export them as standalone files.
    /// </summary>
    public static class BlankFiles {
        /// <summary>Current reference character race code (e.g. "c0101").</summary>
        public static Func<string> CurrentRace = () => CharacterSetup.Current?.Race ?? "c0101";

        public static bool CanCreate( string extension ) => extension?.TrimStart( '.' ).ToLowerInvariant() switch {
            "avfx" or "pap" or "tmb" or "scd" or "phyb" or "eid" or "sklb" or "atch" or "skp" or "pbd" or "mtrl" or "mdl" or "uld" or "kdb" or "shpk" or "shcd" => true,
            _ => false,
        };

        /// <summary>Formats with no empty form of their own: "new" copies a file of the game (so it needs the game's data).</summary>
        public static bool IsTemplate( string extension ) => extension?.TrimStart( '.' ).ToLowerInvariant() switch {
            "scd" or "sklb" or "atch" or "skp" or "pbd" or "mtrl" or "mdl" or "uld" or "kdb" or "shpk" or "shcd" => true,
            _ => false,
        };

        /// <summary>Whether a new file of this kind can be made now: all but the bundled ones are built from the game's files.</summary>
        public static bool Available( string extension ) => Dalamud.DataManager != null || extension?.TrimStart( '.' ).ToLowerInvariant() is "avfx" or "tmb" or "phyb" or "eid";

        /// <summary>The button that makes a new file: a blank one, or a copy of a game file to start from.</summary>
        public static string NewLabel( string extension ) {
            var ext = extension?.TrimStart( '.' );
            return IsTemplate( ext ) ? $"从游戏模板新建 .{ext}¦New .{ext} from a game template" : $"新建空白 .{ext}¦New blank .{ext}";
        }

        public static string NewShortLabel( string extension ) => IsTemplate( extension ) ? "+ 模板¦+ Template" : "+ 空白¦+ Blank";

        public static string NewTooltip( string extension ) {
            var ext = extension?.TrimStart( '.' );
            if( !Available( ext ) ) return $"新建 .{ext} 要用到游戏里的文件，但没有找到游戏目录（在 界面 > 设置游戏目录 里指定）¦A new .{ext} is built from the game's files, and no game install was found (set it in View > Game Folder)";
            return IsTemplate( ext )
                ? $"复制一个游戏自带的 .{ext} 作为起点，可编辑并单独导出（需要游戏数据）¦Copy one of the game's .{ext} files to start from; edit and export it (needs the game's data)"
                : $"新建一个空白的 .{ext} 文件，可编辑并单独导出¦Create a blank .{ext} file that can be edited and exported";
        }

        /// <summary>Builds a minimal editable file for the given extension, returning its bytes and a suggested base name.</summary>
        public static (byte[] Data, string Name) Create( string extension, string race = null ) {
            var ext = extension.TrimStart( '.' ).ToLowerInvariant();
            race = string.IsNullOrWhiteSpace( race ) ? ( CurrentRace?.Invoke() ?? "c0101" ) : race;
            if( !race.StartsWith( 'c' ) ) race = "c0101";

            switch( ext ) {
                case "avfx":
                    return (Bundled( "default_vfx.avfx" ), "blank.avfx");

                case "tmb":
                    return (Bundled( "default_pap_tmb.tmb" ), "blank.tmb");

                case "scd":
                    return (GameStarter( "sound/vfx/SE_VFX_common.scd", "sound/system/SE_UI.scd" ), "blank.scd");

                case "phyb":
                    return (EmptyPhyb(), "blank.phyb");

                case "eid":
                    return (EmptyEid(), "blank.eid");

                case "pap":
                    return (BlankPap( race ), $"blank_{race}.pap");

                case "sklb":
                    return (GameStarter(
                        $"chara/human/{race}/skeleton/base/b0001/skl_{race}b0001.sklb",
                        "chara/human/c0101/skeleton/base/b0001/skl_c0101b0001.sklb" ), $"blank_{race}.sklb");

                case "atch":
                    return (GameStarter(
                        $"chara/xls/attachoffset/{race}.atch",
                        "chara/xls/attachoffset/c0101.atch" ), $"blank_{race}.atch");

                case "skp":
                    return (GameStarter(
                        $"chara/human/{race}/skeleton/base/b0001/skl_{race}b0001.skp",
                        "chara/human/c0101/skeleton/base/b0001/skl_c0101b0001.skp" ), $"blank_{race}.skp");

                case "pbd":
                    return (GameStarter( "chara/xls/boneDeformer/human.pbd" ), "blank.pbd");

                case "mtrl":
                    return (GameStarter( "chara/human/c0101/obj/body/b0001/material/v0001/mt_c0101b0001_a.mtrl" ), "blank.mtrl");

                case "mdl":
                    return (GameStarter( "chara/human/c0101/obj/body/b0001/model/c0101b0001_top.mdl" ), "blank.mdl");

                case "uld":
                    return (GameStarter( "ui/uld/actionmenu.uld" ), "blank.uld");

                case "kdb":
                    return (GameStarter( "chara/human/c0101/skeleton/base/b0001/kdi_c0101b0001.kdb" ), "blank.kdb");

                case "shpk":
                    return (GameStarter( "shader/sm5/shpk/character.shpk" ), "blank.shpk");

                case "shcd":
                    return (GameStarter( "shader/sm5/shcd/primitiveuidiffuseps.shcd" ), "blank.shcd");

                default:
                    throw new NotSupportedException( $"暂不支持新建空白 .{ext} 文件 / Blank .{ext} is not supported" );
            }
        }

        private static byte[] Bundled( string fileName ) {
            var path = Path.Combine( Plugin.RootLocation, "Files", fileName );
            if( !File.Exists( path ) ) throw new FileNotFoundException( $"缺少内置模板文件 / Missing bundled template: {fileName}", path );
            return File.ReadAllBytes( path );
        }

        private static byte[] EmptyPhyb() {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter( ms );
            w.Write( 0x00010000 ); // Version (non-zero so simulators & collisions serialize)
            w.Write( 1u );         // DataType = 1 (active)
            w.Write( 0x10u );      // collisionOffset == simOffset -> empty collision
            w.Write( 0x10u );      // simOffset == ephbPos -> empty simulation
            return ms.ToArray();
        }

        private static byte[] EmptyEid() {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter( ms );
            w.Write( ( byte )'e' );
            w.Write( ( byte )'i' );
            w.Write( ( byte )'d' );
            w.Write( ( byte )0 );
            w.Write( ( short )0x3132 ); // "21" (NewData format)
            w.Write( ( short )0x3031 ); // "10"
            w.Write( 0 );               // 0 bind points
            w.Write( 0u );              // unk1
            return ms.ToArray();
        }

        private static byte[] GameStarter( params string[] candidates ) {
            foreach( var path in candidates ) {
                if( Dalamud.DataManager?.FileExists( path ) == true && Dalamud.DataManager.GetFile( path ) is { } file ) {
                    return file.Data;
                }
            }
            throw new InvalidOperationException( "需要已安装游戏数据才能创建此格式的空白模板 / Game data is required to create a template for this format" );
        }

        /// <summary>
        /// Builds a valid single-clip 60-frame standing .pap for the requested race by cloning a minimal game .pap's Havok
        /// container, creating one clean rest-pose clip ("blank") and removing the original clips.
        /// </summary>
        private static byte[] BlankPap( string race ) {
            string[] sources = [
                $"chara/human/{race}/animation/a0001/bt_common/emote/clap.pap",
                $"chara/human/{race}/animation/a0001/bt_common/emote/pose01.pap",
                "chara/human/c0101/animation/a0001/bt_common/emote/clap.pap",
                "chara/human/c0101/animation/a0001/bt_common/emote/pose01.pap",
            ];
            byte[] raw = null;
            string usedRace = race;
            foreach( var path in sources ) {
                if( Dalamud.DataManager?.FileExists( path ) == true && Dalamud.DataManager.GetFile( path ) is { } f ) {
                    raw = f.Data;
                    usedRace = path.Contains( $"/{race}/" ) ? race : "c0101";
                    break;
                }
            }
            if( raw == null ) throw new InvalidOperationException( "未找到基础动作模板（需要游戏数据） / Game data is required to create a blank .pap" );

            var edit = new PapEdit( raw );
            var skelPath = $"chara/human/{usedRace}/skeleton/base/b0001/skl_{usedRace}b0001.sklb";
            HavokSkeleton skel = null;
            if( Dalamud.DataManager?.FileExists( skelPath ) == true && Dalamud.DataManager.GetFile( skelPath ) is { } sf ) {
                try { skel = HavokSkeleton.FromSklb( sf.Data, skelPath ); } catch { }
            }
            edit.Skeleton = skel;
            var anim = edit.Animation( 0 );
            BoneTransform Rest( int bone ) => skel != null && bone >= 0 && bone < skel.Count
                ? skel.ReferencePose[bone]
                : ( anim.Bones.Contains( bone ) ? anim.Sample( 0 )[Array.IndexOf( anim.Bones, bone )] : BoneTransform.Identity );

            var blankIndex = edit.NewClip( 0, "blank", 60, Rest );
            for( var i = blankIndex - 1; i >= 0; i-- ) edit.Remove( i );
            while( edit.Clips.Count > 1 ) edit.Remove( edit.Clips.Count - 1 );
            return edit.ToBytes();
        }
    }
}
