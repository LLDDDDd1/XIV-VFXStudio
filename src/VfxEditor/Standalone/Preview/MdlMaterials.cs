using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace VfxEditor.Standalone.Preview {
    /// <summary>
    /// Finds the colour texture of a model's material: where the .mtrl is (a model names character materials by file name
    /// only), and which of its textures holds the colour.
    /// </summary>
    public static class MdlMaterials {
        private static readonly Dictionary<string, string> Known = new( StringComparer.OrdinalIgnoreCase );
        private static readonly Regex Name = new( @"^mt_([cdmw])(\d{4})([abefhtwzd])(\d{4})", RegexOptions.IgnoreCase );

        /// <summary>The colour texture's game path, or null.</summary>
        /// <param name="material">As the model names it.</param>
        /// <param name="model">Where the model came from: a file on disk or a game path.</param>
        public static string Texture( string material, string model ) {
            if( string.IsNullOrEmpty( material ) ) return null;
            var key = material + "|" + Path.GetDirectoryName( model );
            if( Known.TryGetValue( key, out var known ) ) return known;
            string found = null;
            try {
                foreach( var path in Places( material, model ) ) {
                    if( Read( path ) is not { } data ) continue;
                    found = Colour( Textures( data ) );
                    break;
                }
            }
            catch( Exception e ) { Dalamud.Error( e, $"Could not read material {material}" ); }
            return Known[key] = found;
        }

        /// <summary>Where the material may be.</summary>
        private static IEnumerable<string> Places( string material, string model ) {
            var file = material.TrimStart( '/' );
            if( file.Contains( '/' ) ) { yield return file; yield break; } // a full game path (scenery)
            // Beside a model on disk, or in a "material" folder next to it
            if( File.Exists( model ) ) {
                var dir = Path.GetDirectoryName( model ) ?? "";
                yield return Path.Combine( dir, file );
                yield return Path.Combine( dir, "material", file );
                yield return Path.Combine( Path.GetDirectoryName( dir ) ?? "", "material", file );
                yield return Path.Combine( Path.GetDirectoryName( dir ) ?? "", "material", "v0001", file );
            }
            else if( model.Contains( '/' ) ) {
                var dir = model[..model.LastIndexOf( '/' )];
                var up = dir.EndsWith( "/model" ) ? dir[..^6] : dir;
                yield return $"{up}/material/v0001/{file}";
                yield return $"{up}/material/{file}";
            }
            var m = Name.Match( file );
            if( !m.Success ) yield break;
            var (kind, id, part, number) = (m.Groups[1].Value.ToLowerInvariant(), m.Groups[2].Value, m.Groups[3].Value.ToLowerInvariant(), m.Groups[4].Value);
            switch( kind ) {
                case "c" when part == "e":
                    yield return $"chara/equipment/e{number}/material/v0001/{file}";
                    break;
                case "c" when part == "a":
                    yield return $"chara/accessory/a{number}/material/v0001/{file}";
                    break;
                case "c": {
                    var folder = part switch { "b" => "body", "f" => "face", "h" => "hair", "t" => "tail", "z" => "zear", _ => "body" };
                    yield return $"chara/human/c{id}/obj/{folder}/{part}{number}/material/v0001/{file}";
                    yield return $"chara/human/c{id}/obj/{folder}/{part}{number}/material/{file}";
                    break;
                }
                case "w":
                    yield return $"chara/weapon/w{id}/obj/body/b{number}/material/v0001/{file}";
                    break;
                case "m":
                    yield return $"chara/monster/m{id}/obj/body/b{number}/material/v0001/{file}";
                    break;
                case "d":
                    yield return $"chara/demihuman/d{id}/obj/equipment/e{number}/material/v0001/{file}";
                    break;
            }
        }

        private static byte[] Read( string path ) {
            if( File.Exists( path ) ) return File.ReadAllBytes( path );
            if( path.Contains( ':' ) || !Dalamud.GameFileExists( path ) ) return null;
            return Dalamud.DataManager.GetFile( path )?.Data;
        }

        /// <summary>The texture paths in a .mtrl file.</summary>
        public static List<string> Textures( byte[] data ) {
            using var reader = new BinaryReader( new MemoryStream( data ) );
            reader.ReadUInt32(); // version
            reader.ReadUInt16(); // file size
            reader.ReadUInt16(); // data set size
            var stringsSize = reader.ReadUInt16();
            reader.ReadUInt16(); // shader package name
            int textures = reader.ReadByte(), uvSets = reader.ReadByte(), colorSets = reader.ReadByte();
            reader.ReadByte(); // additional data size
            var offsets = new List<int>();
            for( var i = 0; i < textures; i++ ) { offsets.Add( reader.ReadUInt16() ); reader.ReadUInt16(); }
            reader.BaseStream.Position += ( uvSets + colorSets ) * 4;
            var strings = reader.ReadBytes( stringsSize );
            return [.. offsets.Where( o => o < strings.Length ).Select( o => {
                var end = Array.IndexOf( strings, ( byte )0, o );
                return Encoding.UTF8.GetString( strings, o, ( end < 0 ? strings.Length : end ) - o );
            } )];
        }

        private static readonly string[] Colours = ["_base.tex", "_d.tex", "_diff.tex", "_dif.tex", "_col.tex", "_a.tex"];
        private static readonly string[] NotColour = ["_n.tex", "_norm.tex", "_s.tex", "_m.tex", "_mask.tex", "_id.tex", "_ms.tex", "_e.tex", "dummy", "_mul.tex", "_o.tex"];

        /// <summary>The texture that holds the colour, by how the game names them.</summary>
        public static string Colour( List<string> textures ) {
            foreach( var ending in Colours ) if( textures.FirstOrDefault( t => t.EndsWith( ending, StringComparison.OrdinalIgnoreCase ) ) is { } found ) return found;
            return textures.FirstOrDefault( t => !NotColour.Any( n => t.Contains( n, StringComparison.OrdinalIgnoreCase ) ) );
        }
    }
}
