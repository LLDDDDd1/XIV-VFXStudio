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
        /// <summary>Live bytes of a .mtrl currently open in the material editor, so edits show immediately on 3D models.</summary>
        public static Func<string, byte[]> OpenMtrl;

        /// <summary>Infers the matching .mdl game path for a character/equipment/weapon .mtrl path, or null when none exists.</summary>
        public static string ModelForMaterial( string mtrlPath ) {
            if( string.IsNullOrEmpty( mtrlPath ) ) return null;
            var norm = mtrlPath.Replace( '\\', '/' ).TrimStart( '/' );
            var file = Path.GetFileName( norm );
            if( !file.EndsWith( ".mtrl", StringComparison.OrdinalIgnoreCase ) ) return null;
            var stem = file.StartsWith( "mt_", StringComparison.OrdinalIgnoreCase ) ? file[3..^5] : file[..^5];
            // Strip material variant suffix (_a, _b, _c, ...)
            var noVar = Regex.Replace( stem, @"_[a-z]$", "", RegexOptions.IgnoreCase );
            var candidates = new List<string>();
            var matIdx = norm.IndexOf( "/material/", StringComparison.OrdinalIgnoreCase );
            if( matIdx > 0 ) {
                var root = norm[..matIdx];
                candidates.Add( $"{root}/model/{noVar}.mdl" );
                var noPart = Regex.Replace( noVar, @"_[a-z]{3}$", "", RegexOptions.IgnoreCase );
                if( noPart != noVar ) candidates.Add( $"{root}/model/{noPart}.mdl" );
            }
            var m = Name.Match( file );
            if( m.Success ) {
                var (kind, id, part, number) = (m.Groups[1].Value.ToLowerInvariant(), m.Groups[2].Value, m.Groups[3].Value.ToLowerInvariant(), m.Groups[4].Value);
                if( kind == "c" && part == "e" ) candidates.Add( $"chara/equipment/e{number}/model/{noVar}.mdl" );
                else if( kind == "c" && part == "a" ) candidates.Add( $"chara/accessory/a{number}/model/{noVar}.mdl" );
                else if( kind == "w" ) candidates.Add( $"chara/weapon/w{id}/obj/body/b{number}/model/{noVar}.mdl" );
            }
            foreach( var c in candidates.Distinct( StringComparer.OrdinalIgnoreCase ) ) {
                if( Core.EffectMod.Resolve( c ) != null || Core.GameOverlay.Resolve( c ) != null || Dalamud.GameFileExists( c ) ) return c;
            }
            return null;
        }

        /// <summary>The colour texture's game path, or null.</summary>
        /// <param name="material">As the model names it.</param>
        /// <param name="model">Where the model came from: a file on disk or a game path.</param>
        public static string Texture( string material, string model ) {
            if( string.IsNullOrEmpty( material ) ) return null;
            var key = material + "|" + Path.GetDirectoryName( model );
            if( Known.TryGetValue( key, out var known ) ) return known;
            string found = null;
            try {
                // A model often names a variant of its material (_b, _e) that only the game's variant table points elsewhere
                // for; the first one (_a) has the textures
                var places = Places( material, model ).ToList();
                if( Regex.Match( material, @"_[b-z]\.mtrl$", RegexOptions.IgnoreCase ).Success ) places.AddRange( Places( material[..^6] + "a.mtrl", model ) );
                foreach( var path in places ) {
                    if( Read( path ) is not { } data ) continue;
                    var textures = Textures( data );
                    // Dawntrail materials colour their texture (or nothing) by the table rows the id texture picks
                    found = BakeFromTable( data, textures, Colour( textures ) ) ?? Colour( textures ) ?? Flat( data );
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
            // First check the currently loaded mod for any matching .mtrl (handles custom variants like v0002 or option-scoped materials).
            if( Core.EffectMod.Current is { } mod ) {
                var modelNorm = ( model ?? "" ).Replace( '\\', '/' );
                var modelRoot = modelNorm.Contains( "/model/" ) ? modelNorm[..modelNorm.IndexOf( "/model/", StringComparison.OrdinalIgnoreCase )] : "";
                var suffix = "/" + file;
                var modMatches = mod.Entries
                    .Where( e => e.GamePath.EndsWith( suffix, StringComparison.OrdinalIgnoreCase ) || e.GamePath.Equals( file, StringComparison.OrdinalIgnoreCase ) )
                    .OrderByDescending( e => modelRoot.Length > 0 && e.GamePath.StartsWith( modelRoot, StringComparison.OrdinalIgnoreCase ) )
                    .ThenByDescending( e => e.Default )
                    .Select( e => e.GamePath )
                    .Distinct( StringComparer.OrdinalIgnoreCase );
                foreach( var mp in modMatches ) yield return mp;
            }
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

        public static void Forget() => Known.Clear();

        private static byte[] Read( string path ) {
            if( OpenMtrl?.Invoke( path ) is { } live ) return live;
            if( File.Exists( path ) ) return File.ReadAllBytes( path );
            if( Core.EffectMod.Resolve( path ) is { } modLocal ) return File.ReadAllBytes( modLocal );
            if( Core.GameOverlay.Resolve( path ) is { } local ) return File.ReadAllBytes( local );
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

        /// <summary>
        /// A material whose colour is not in a texture, as "#rrggbb": hair takes the character's hair colour (a dark brown here),
        /// gear the first row of its colour table (dyes and the id map pick other rows in the game).
        /// </summary>
        public static string Flat( byte[] data ) {
            try {
                using var reader = new BinaryReader( new MemoryStream( data ) );
                reader.ReadUInt32();
                reader.ReadUInt16();
                int dataSetSize = reader.ReadUInt16(), stringsSize = reader.ReadUInt16(), shaderName = reader.ReadUInt16();
                int textures = reader.ReadByte(), uvSets = reader.ReadByte(), colorSets = reader.ReadByte(), additional = reader.ReadByte();
                reader.BaseStream.Position += ( textures + uvSets + colorSets ) * 4;
                var strings = reader.ReadBytes( stringsSize );
                var end = Array.IndexOf( strings, ( byte )0, Math.Min( shaderName, strings.Length ) );
                var shader = shaderName < strings.Length ? Encoding.UTF8.GetString( strings, shaderName, ( end < 0 ? strings.Length : end ) - shaderName ) : "";
                if( shader.StartsWith( "hair", StringComparison.OrdinalIgnoreCase ) ) return "#4a3628";
                if( shader.StartsWith( "iris", StringComparison.OrdinalIgnoreCase ) ) return "#3a5a7a";
                reader.BaseStream.Position += additional;
                if( dataSetSize < 32 ) return null;
                // Row 0 begins with its diffuse colour as three halves, kept squared (linear)
                var r = ( float )BitConverter.ToHalf( reader.ReadBytes( 2 ) );
                var g = ( float )BitConverter.ToHalf( reader.ReadBytes( 2 ) );
                var b = ( float )BitConverter.ToHalf( reader.ReadBytes( 2 ) );
                static int Byte( float v ) => ( int )Math.Round( Math.Clamp( MathF.Sqrt( Math.Max( v, 0 ) ), 0, 1 ) * 255 );
                return $"#{Byte( r ):x2}{Byte( g ):x2}{Byte( b ):x2}";
            }
            catch { return null; }
        }

        /// <summary>
        /// A colour texture for a material that keeps its colours in its colour table (Dawntrail gear, the scrolling
        /// "characterscroll" shader): the id texture's red picks a pair of rows, its green blends between the two, as the
        /// game does. Written once as a plain .tex in the cache and served under a made-up game path; null when the
        /// material has no id texture or table.
        /// </summary>
        public static string BakeFromTable( byte[] data, List<string> textures, string basePath = null ) {
            try {
                if( textures.FirstOrDefault( t => t.EndsWith( "_id.tex", StringComparison.OrdinalIgnoreCase ) ) is not { } idPath ) return null;
                if( TableOf( data ) is not { } table ) return null;
                var idLocal = Core.EffectMod.Resolve( idPath ) ?? Core.GameOverlay.Resolve( idPath );
                var baseLocal = basePath != null ? ( Core.EffectMod.Resolve( basePath ) ?? Core.GameOverlay.Resolve( basePath ) ) : null;
                static string Stamp( string p ) => p != null && File.Exists( p ) ? $"{p}:{new FileInfo( p ).Length}:{File.GetLastWriteTimeUtc( p ).Ticks}" : "";
                var hashKey = $"{idPath}|{basePath}|{Stamp( idLocal )}|{Stamp( baseLocal )}|v3";
                var hash = Convert.ToHexString( System.Security.Cryptography.SHA1.HashData( [.. data, .. Encoding.UTF8.GetBytes( hashKey )] ) )[..20];
                var gamePath = $"vfxstudio/baked/{hash}.tex";
                var folder = Path.Combine( Environment.GetFolderPath( Environment.SpecialFolder.LocalApplicationData ), "VfxEditorStandalone", "Baked" );
                var local = Path.Combine( folder, hash + ".tex" );
                if( !File.Exists( local ) ) {
                    if( Load( idPath ) is not { } id ) return null;
                    var under = basePath != null ? Load( basePath ) : null;
                    // The picture's size: the colour texture's when there is one (the id is read at the same place)
                    var (width, height) = under != null ? (under.Header.Width, under.Header.Height) : (id.Header.Width, id.Header.Height);
                    var step = 1;
                    while( width / step > 1024 || height / step > 1024 ) step *= 2;
                    var pixels = id.ImageData; // R G B A
                    var basePixels = under?.ImageData;
                    int w = width / step, h = height / step, idW = id.Header.Width, idH = id.Header.Height;
                    var bgra = new byte[w * h * 4];
                    for( var y = 0; y < h; y++ )
                        for( var x = 0; x < w; x++ ) {
                            var at = ( Math.Min( idH - 1, y * idH / h ) * idW + Math.Min( idW - 1, x * idW / w ) ) * 4;
                            var pair = Math.Clamp( ( int )MathF.Round( pixels[at] / 17f ), 0, table.Length / 2 - 1 );
                            var blend = pixels[at + 1] / 255f;
                            var colour = System.Numerics.Vector3.Lerp( table[pair * 2], table[pair * 2 + 1], blend );
                            byte alpha = 255;
                            if( basePixels != null ) {
                                // The texture (kept as sRGB) times the row's colour (linear)
                                var b = ( y * step * width + x * step ) * 4;
                                colour *= new System.Numerics.Vector3( Linear( basePixels[b] ), Linear( basePixels[b + 1] ), Linear( basePixels[b + 2] ) );
                                alpha = basePixels[b + 3];
                            }
                            var o = ( y * w + x ) * 4;
                            (bgra[o], bgra[o + 1], bgra[o + 2], bgra[o + 3]) = (Gamma( colour.Z ), Gamma( colour.Y ), Gamma( colour.X ), alpha);
                        }
                    Directory.CreateDirectory( folder );
                    File.WriteAllBytes( local, PlainTex( w, h, bgra ) );
                }
                Core.GameOverlay.AddMade( gamePath, local );
                return gamePath;
            }
            catch( Exception e ) {
                Dalamud.Error( e, "Could not bake a material's colour table" );
                return null;
            }
        }

        private static float Linear( byte value ) => value / 255f * ( value / 255f );

        private static Formats.TextureFormat.TextureDataFile Load( string gamePath ) {
            var local = Core.EffectMod.Resolve( gamePath ) ?? Core.GameOverlay.Resolve( gamePath );
            var file = local != null ? Formats.TextureFormat.TextureDataFile.LoadFromLocal( local )
                : Dalamud.GameFileExists( gamePath ) ? Dalamud.DataManager.GetFile<Formats.TextureFormat.TextureDataFile>( gamePath ) : null;
            return file is { ValidFormat: true } ? file : null;
        }

        private static byte Gamma( float linear ) => ( byte )Math.Round( Math.Clamp( MathF.Sqrt( Math.Max( linear, 0 ) ), 0, 1 ) * 255 );

        /// <summary>The diffuse colour of each colour table row (linear), or null without one.</summary>
        public static System.Numerics.Vector3[] TableOf( byte[] data ) {
            using var reader = new BinaryReader( new MemoryStream( data ) );
            reader.ReadUInt32();
            reader.ReadUInt16();
            int dataSetSize = reader.ReadUInt16(), stringsSize = reader.ReadUInt16();
            reader.ReadUInt16();
            int textures = reader.ReadByte(), uvSets = reader.ReadByte(), colorSets = reader.ReadByte(), additional = reader.ReadByte();
            if( colorSets == 0 || dataSetSize < 512 ) return null;
            reader.BaseStream.Position += ( textures + uvSets + colorSets ) * 4 + stringsSize + additional;
            // Dawntrail tables: 32 rows of 32 halves; older ones: 16 rows of 16
            var (rows, rowBytes) = dataSetSize >= 2048 ? (32, 64) : (16, 32);
            var start = reader.BaseStream.Position;
            var result = new System.Numerics.Vector3[rows];
            for( var r = 0; r < rows; r++ ) {
                reader.BaseStream.Position = start + r * rowBytes;
                result[r] = new( ( float )BitConverter.ToHalf( reader.ReadBytes( 2 ) ), ( float )BitConverter.ToHalf( reader.ReadBytes( 2 ) ), ( float )BitConverter.ToHalf( reader.ReadBytes( 2 ) ) );
            }
            return result;
        }

        /// <summary>An uncompressed 2D .tex (A8R8G8B8, one mip) from B G R A pixels.</summary>
        private static byte[] PlainTex( int width, int height, byte[] bgra ) {
            using var stream = new MemoryStream();
            using var w = new BinaryWriter( stream );
            w.Write( 0x00800000u ); // a 2D texture
            w.Write( 0x1450u );     // A8R8G8B8
            w.Write( ( ushort )width ); w.Write( ( ushort )height ); w.Write( ( ushort )1 );
            w.Write( ( byte )1 ); w.Write( ( byte )0 );
            w.Write( 0u ); w.Write( 0u ); w.Write( 0u ); // lods
            w.Write( 80u ); for( var i = 1; i < 13; i++ ) w.Write( 0u );
            w.Write( bgra );
            return stream.ToArray();
        }

        /// <summary>A flat colour Flat gave, or null for a texture path.</summary>
        public static System.Numerics.Vector3? FlatColour( string texture ) =>
            texture is { Length: 7 } && texture[0] == '#' && int.TryParse( texture[1..], System.Globalization.NumberStyles.HexNumber, null, out var rgb )
                ? new( ( rgb >> 16 & 255 ) / 255f, ( rgb >> 8 & 255 ) / 255f, ( rgb & 255 ) / 255f ) : null;

        private static readonly string[] Colours = ["_base.tex", "_d.tex", "_diff.tex", "_dif.tex", "_col.tex", "_a.tex"];
        private static readonly string[] NotColour = ["_n.tex", "_norm.tex", "_s.tex", "_m.tex", "_mask.tex", "_id.tex", "_ms.tex", "_e.tex", "dummy", "_mul.tex", "_o.tex"];

        /// <summary>The texture that holds the colour, by how the game names them.</summary>
        public static string Colour( List<string> textures ) {
            foreach( var ending in Colours ) if( textures.FirstOrDefault( t => t.EndsWith( ending, StringComparison.OrdinalIgnoreCase ) ) is { } found ) return found;
            return textures.FirstOrDefault( t => !NotColour.Any( n => t.Contains( n, StringComparison.OrdinalIgnoreCase ) ) );
        }
    }
}
