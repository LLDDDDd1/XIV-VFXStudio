using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// The game's saved appearance preset (FFXIV_CHARA_NN.dat, 212 bytes): header, XOR checksum, the 26 customize
    /// bytes and a comment. Read-only. Layout and identity rules follow the offline glamour previewer's reviewed
    /// reader (presets.py / cn_character.py).
    /// </summary>
    public sealed class CharaDat {
        public const uint Magic = 0x2013ff14;

        public static readonly string[] Fields = [
            "race", "gender", "body_type", "height", "tribe", "face", "hair",
            "highlight_flags", "skin_color", "right_eye_color", "hair_color",
            "highlight_color", "facial_features", "facial_feature_color", "eyebrows",
            "left_eye_color", "eyes", "nose", "jaw", "mouth", "lip_color_or_fur_pattern",
            "ear_muscle_tail_size", "tail_or_ear_type", "bust", "face_paint", "face_paint_color",
        ];

        public static readonly string[] RaceNames = ["", "人族 Hyur", "精灵族 Elezen", "拉拉菲尔族 Lalafell", "猫魅族 Miqo'te", "鲁加族 Roegadyn", "敖龙族 Au Ra", "硌狮族 Hrothgar", "维埃拉族 Viera"];

        public string Source { get; private init; } = "";
        public uint Version { get; private init; }
        public byte[] Customize { get; private init; } = [];
        public string Comment { get; private init; } = "";

        public int this[string field] => Customize[Array.IndexOf( Fields, field )];
        public int Race => Customize[0];
        public int Gender => Customize[1];
        public int Tribe => Customize[4];
        public int Face => Customize[5];
        public int Hair => Customize[6];
        public int TailOrEar => Customize[22];

        public static CharaDat Read( string path ) => Parse( File.ReadAllBytes( path ), path );

        public static CharaDat Parse( byte[] raw, string source = "" ) {
            if( raw.Length != 212 ) throw new InvalidDataException( "Not a 212-byte appearance preset / 不是 212 字节的外观预设" );
            var magic = BitConverter.ToUInt32( raw, 0 );
            var version = BitConverter.ToUInt32( raw, 4 );
            var saved = BitConverter.ToUInt32( raw, 8 );
            if( magic != Magic ) throw new InvalidDataException( "Wrong preset magic / 预设文件标识不正确" );
            ulong checksum = 0;
            for( var i = 16; i < raw.Length; i++ ) checksum ^= ( ulong )raw[i] << ( ( i - 16 ) % 24 );
            if( saved != ( uint )checksum ) throw new InvalidDataException( "Preset checksum mismatch / 预设校验和不正确" );
            var comment = raw.AsSpan( 48 );
            var end = comment.IndexOf( ( byte )0 );
            return new CharaDat {
                Source = source,
                Version = version,
                Customize = raw[16..42],
                Comment = Encoding.UTF8.GetString( end < 0 ? comment : comment[..end] ),
            };
        }

        /// <summary>Model race code (c0101 …) of the race / clan / gender.</summary>
        public string RaceCode {
            get {
                var baseId = Race switch {
                    1 => Tribe == 2 ? 3 : 1,  // Midlander c0101/0201, Highlander c0301/0401
                    2 => 5, 3 => 11, 4 => 7, 5 => 9, 6 => 13, 7 => 15, 8 => 17,
                    _ => throw new InvalidDataException( $"Unknown race {Race} / 未知种族" ),
                };
                return $"c{( baseId + Gender ):00}01";
            }
        }

        /// <summary>Face model ids to try: clans with a second face set use +100 for their second clan.</summary>
        public IEnumerable<int> FaceIds {
            get {
                var face = Face & 0x7f;
                var secondClan = Tribe % 2 == 0;
                if( secondClan && Race != 7 && Race != 8 && !( Race == 6 && Gender == 0 ) ) yield return face + 100;
                yield return face;
                if( face != 1 ) yield return 1;
            }
        }

        /// <summary>Tail (Miqo'te, Au Ra, Hrothgar) or ear (Viera) model, or null.</summary>
        public (string Kind, int Id)? TailOrEarModel => Race switch {
            4 or 6 or 7 => ("tail", TailOrEar),
            8 => ("zear", TailOrEar),
            _ => null,
        };

        public string Describe() =>
            $"{RaceNames.ElementAtOrDefault( Race ) ?? Race.ToString()} {( Gender == 0 ? "♂" : "♀" )} {RaceCode}, face {Face & 0x7f}, hair {Hair}" +
            ( TailOrEarModel is { } t ? $", {t.Kind} {t.Id}" : "" ) + ( Comment.Length > 0 ? $" \"{Comment}\"" : "" );

        /// <summary>Preset folders of an install: next to the game (CN client) and in Documents.</summary>
        public static IEnumerable<string> PresetFolders( string gamePath ) {
            const string sub = "My Games/FINAL FANTASY XIV - A Realm Reborn";
            if( !string.IsNullOrEmpty( gamePath ) ) {
                // The CN client keeps them under the install root (the folder holding game/); accept game/ too.
                yield return Path.Combine( gamePath, sub );
                var parent = Path.GetDirectoryName( gamePath.TrimEnd( '/', '\\' ) );
                if( parent != null ) yield return Path.Combine( parent, sub );
            }
            yield return Path.Combine( Environment.GetFolderPath( Environment.SpecialFolder.MyDocuments ), sub );
        }

        public static List<string> FindPresets( string gamePath ) =>
            PresetFolders( gamePath ).Where( Directory.Exists )
                .SelectMany( d => Directory.GetFiles( Path.GetFullPath( d ), "FFXIV_CHARA_*.dat" ) ).OrderBy( p => p, StringComparer.OrdinalIgnoreCase ).ToList();
    }
}
