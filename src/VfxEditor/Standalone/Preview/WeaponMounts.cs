using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using VfxEditor.Standalone.Core;

namespace VfxEditor.Standalone.Preview {
    /// <summary>A weapon in a character's hand: where it hangs, its own skeleton in its drawn pose, and its bind points.</summary>
    public sealed class WeaponMount {
        public string Bone = "n_buki_r";                   // character bone
        public Matrix4x4 Attach = Matrix4x4.Identity;      // weapon space -> that bone
        public HavokSkeleton Skeleton;
        public Matrix4x4[] Bind = [], Pose = [];
        public CharacterModel Model;

        public Matrix4x4 BoneMatrix( string name ) {
            var i = Skeleton?.IndexOf( name ) ?? -1;
            return i >= 0 ? Pose[i] : Matrix4x4.Identity;
        }

        /// <summary>A bind point of the weapon's model in weapon space (its model stores degrees), or its root.</summary>
        public Matrix4x4 BindPoint( int id ) => Model != null && Model.Eids.TryGetValue( ( uint )id, out var eid )
            ? ActorRig.Attachment( eid.Translation, eid.Rotation * ( MathF.PI / 180 ) ) * BoneMatrix( eid.Bone ) : Matrix4x4.Identity;

        /// <summary>How the weapon's mesh follows the character: through its own pose, then the bone it hangs from.</summary>
        public (Matrix4x4, int)[] Rig( int characterBone ) {
            if( Model.Skin.Count == 0 || Skeleton == null ) return [(Attach, characterBone)];
            return [.. Model.SkinBones.Select( name => {
                var i = Math.Max( 0, Skeleton.IndexOf( name ) );
                return (Matrix4x4.Invert( Bind[i], out var inverse ) ? inverse * Pose[i] * Attach : Attach, characterBone);
            } )];
        }
    }

    /// <summary>
    /// Which weapons belong to which animations, and where they hang, from the game's own tables: motion.wtd (model → animation
    /// type), attach.wtd (model → attach type) and each race's .atch. Rules as in the offline glamour previewer.
    /// </summary>
    public static class WeaponMounts {
        private static readonly Regex ModelPath = new( @"chara/weapon/w(\d{4})/obj/body/b\d{4}/model/", RegexOptions.IgnoreCase );
        private static List<(int Model, string Type)> motions, attaches;
        private static Dictionary<string, List<string>> folders; // "bt_2kt_emp" -> model paths (main, then off hand)

        private static byte[] Game( string path ) => Dalamud.GameFileExists( path ) ? Dalamud.DataManager.GetFile( path ).Data : null;

        private static List<(int, string)> Table( string path ) {
            var result = new List<(int, string)>();
            if( Game( path ) is not { } data ) return result;
            for( var i = 0; i < BitConverter.ToUInt16( data, 2 ); i++ ) result.Add( (BitConverter.ToInt32( data, 4 + i * 8 ), Code( data, 8 + i * 8 )) );
            return result;
        }

        private static string Code( byte[] data, int at ) => new( [.. Encoding.ASCII.GetString( data, at, 4 ).Where( c => c != 0 ).Reverse()] );

        private static string Lookup( List<(int Model, string Type)> table, int model ) => table.LastOrDefault( r => r.Model <= model ).Type;
        private static string Motion( int model ) => model == 0 ? "emp" : Lookup( motions ??= Table( "chara/xls/weapontype/motion.wtd" ), model ) ?? "emp";

        /// <summary>The weapons that go with each animation folder: the first real item of each kind.</summary>
        private static Dictionary<string, List<string>> Folders {
            get {
                if( folders != null ) return folders;
                folders = [];
                if( Dalamud.DataManager == null ) return folders;
                static string Path( ulong word ) => $"chara/weapon/w{word & 65535:0000}/obj/body/b{word >> 16 & 65535:0000}/model/w{word & 65535:0000}b{word >> 16 & 65535:0000}.mdl";
                string shield = null;
                foreach( var item in Dalamud.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Item>() ) {
                    var slots = item.EquipSlotCategory.ValueNullable;
                    if( slots == null || item.ModelMain == 0 ) continue;
                    var main = ( int )( item.ModelMain & 65535 );
                    if( slots.Value.OffHand == 1 && slots.Value.MainHand != 1 ) {
                        if( shield == null && Motion( main ) == "sld" && Dalamud.GameFileExists( Path( item.ModelMain ) ) ) shield = Path( item.ModelMain );
                        continue;
                    }
                    if( slots.Value.MainHand != 1 ) continue;
                    var off = item.ModelSub;
                    // Fist weapons pair with their mirrored model, 50 further on; their second entry is a glove.
                    if( Motion( main ) == "clw" ) off = item.ModelMain + 50;
                    var folder = $"bt_{Motion( main )}_{Motion( ( int )( off & 65535 ) )}";
                    if( folders.ContainsKey( folder ) || !Dalamud.GameFileExists( Path( item.ModelMain ) ) ) continue;
                    folders[folder] = [Path( item.ModelMain )];
                    if( off != 0 && Dalamud.GameFileExists( Path( off ) ) ) folders[folder].Add( Path( off ) );
                }
                if( shield != null ) foreach( var one in new[] { "swd", "stf", "jst" } )
                    if( folders.TryGetValue( $"bt_{one}_emp", out var weapon ) ) folders[$"bt_{one}_sld"] = [weapon[0], shield];
                return folders;
            }
        }

        // Limit breaks are named after jobs.
        private static readonly (string Name, string Code)[] Jobs = [("samurai", "2kt"), ("finalheaven", "clw"), ("monk", "clw"), ("knight", "swd"), ("warrior", "2ax"), ("dark", "2sw"), ("gunbreaker", "2gb"),
            ("dragoon", "2sp"), ("ninja", "dgr"), ("reaper", "2km"), ("viper", "bld"), ("bard", "2bw"), ("machine", "2gn"), ("dancer", "chk"), ("black", "2st"), ("summon", "2bk"), ("red", "2rp"), ("picto", "brs"),
            ("white", "2st"), ("scholar", "2bk"), ("astro", "2gl"), ("sage", "2ff")];

        /// <summary>The animation folder of the weapon a skill belongs to: named in its key (ws/bt_2kt_emp/…) or implied (ability/2kt_samrai/…, limitbreak/lbk_samurai_…).</summary>
        public static string FolderOf( string key ) {
            var parts = key.Split( '/' );
            if( parts.FirstOrDefault( p => p.StartsWith( "bt_" ) && p != "bt_common" ) is { } named ) return named;
            var code = parts.Skip( 1 ).Select( p => p.Split( '_' )[0] ).FirstOrDefault( c => Folders.Keys.Any( f => f.StartsWith( $"bt_{c}_" ) ) );
            if( code == null && parts[0] == "limitbreak" ) code = Jobs.FirstOrDefault( j => key.Contains( j.Name ) ).Code;
            // With a shield if that is how the weapon is carried.
            return code == null ? null : Folders.Keys.Where( f => f.StartsWith( $"bt_{code}_" ) ).OrderByDescending( f => f.EndsWith( "_sld" ) ).FirstOrDefault();
        }

        public static List<string> WeaponsFor( string folder ) => folder != null && Folders.TryGetValue( folder, out var weapons ) ? weapons : [];

        /// <summary>Where a weapon hangs on a race when drawn, with the weapon's skeleton posed as it is in battle.</summary>
        /// <param name="state">Which of the weapon's places: 0 in hand, 1 put away, …</param>
        public static WeaponMount Mount( CharacterModel model, string path, string race, bool second, int state = 0 ) {
            var mount = new WeaponMount { Model = model, Bone = second ? "n_buki_l" : "n_buki_r" };
            var match = ModelPath.Match( path );
            if( !match.Success ) return mount;
            var id = int.Parse( match.Groups[1].Value );
            Hang( mount, Lookup( attaches ??= Table( "chara/xls/weapontype/attach.wtd" ), id ), race, second, state );

            if( Game( $"chara/weapon/w{id:0000}/skeleton/base/b0001/skl_w{id:0000}b0001.sklb" ) is not { } skeleton ) return mount;
            mount.Skeleton = HavokSkeleton.FromSklb( skeleton );
            mount.Bind = mount.Pose = mount.Skeleton.WorldMatrices();
            if( Game( $"chara/weapon/w{id:0000}/animation/a0001/wp_common/resident/weapon.pap" ) is { } pap && new PapClips( pap, path ).Clips.FirstOrDefault( c => c.Name == "cbbw_id0" ) is { } idle ) {
                var local = ( BoneTransform[] )mount.Skeleton.ReferencePose.Clone();
                CharacterSetup.ApplyAnimation( local, mount.Skeleton, idle.Animation, 0, mount.Skeleton, true );
                mount.Pose = mount.Skeleton.WorldMatrices( local );
            }
            return mount;
        }

        private static void Hang( WeaponMount mount, string type, string race, bool second, int state ) {
            var data = Game( $"chara/xls/attachoffset/{race}.atch" ) ?? Game( "chara/xls/attachoffset/c0101.atch" );
            if( data == null || type == null ) return;
            int count = BitConverter.ToUInt16( data, 0 ), states = BitConverter.ToUInt16( data, 2 );
            for( var i = 0; i < count; i++ ) {
                if( Code( data, 4 + i * 4 ) != type ) continue;
                var at = 4 + count * 4 + 32 + ( i * states + Math.Clamp( state, 0, states - 1 ) ) * 32;
                float F( int n ) => BitConverter.ToSingle( data, at + 4 + n * 4 );
                var name = BitConverter.ToInt32( data, at );
                mount.Bone = Encoding.ASCII.GetString( data, name, Array.IndexOf( data, ( byte )0, name ) - name );
                Vector3 offset = new( F( 1 ), F( 2 ), F( 3 ) ), rotation = new( F( 4 ), F( 5 ), F( 6 ) );
                // The second of a pair hangs mirrored on the other side.
                if( ( data[4 + count * 4 + i / 8] & ( 1 << ( i % 8 ) ) ) != 0 != second ) {
                    if( mount.Bone.EndsWith( "_r" ) ) mount.Bone = mount.Bone[..^1] + "l";
                    else if( mount.Bone.EndsWith( "_l" ) ) mount.Bone = mount.Bone[..^1] + "r";
                    offset.Z = -offset.Z;
                    rotation.X = -rotation.X;
                    rotation.Y = -rotation.Y;
                }
                mount.Attach = Matrix4x4.CreateScale( F( 0 ) ) * ActorRig.Attachment( offset, rotation );
                return;
            }
        }
    }
}
