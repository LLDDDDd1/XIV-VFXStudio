using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using VfxEditor.FileManager;
using VfxEditor.Formats.AtchFormat;
using VfxEditor.Formats.EidFormat;
using VfxEditor.Formats.KdbFormat;
using VfxEditor.Formats.MdlFormat;
using VfxEditor.Formats.MtrlFormat;
using VfxEditor.Formats.PbdFormat;
using VfxEditor.Formats.PhybFormat;
using VfxEditor.Formats.ScdFormat;
using VfxEditor.Formats.ShcdFormat;
using VfxEditor.Formats.ShpkFormat;
using VfxEditor.Formats.SkpFormat;
using VfxEditor.Formats.TmbFormat;
using VfxEditor.Formats.UldFormat;
using VfxEditor.AvfxFormat;
using VfxEditor.TmbFormat;
using VfxEditor.EidFormat;
using VfxEditor.ScdFormat;
using VfxEditor.UldFormat;
using VfxEditor.PapFormat;
using VfxEditor.PhybFormat;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// Headless entry point to the upstream file parsers: picks the parser by extension and builds the
    /// parsed object tree without any document window or game process.
    /// </summary>
    public static class FormatRegistry {
        public delegate FileManagerFile Parser( BinaryReader reader, string sourcePath, bool verify );

        public sealed record Format( string Extension, string Description, Parser Parse, string Note = null );

        public static readonly IReadOnlyList<Format> Formats = [
            new( "avfx", "Visual effect", ( r, p, v ) => new AvfxFile( r, v ) ),
            new( "tmb", "Timeline (VFX / sound / animation triggers)", ( r, p, v ) => new TmbFile( r, v ) ),
            new( "eid", "Bind points", ( r, p, v ) => new EidFile( r, p, v ) ),
            new( "atch", "Attachment points", ( r, p, v ) => new AtchFile( r ) ),
            new( "scd", "Sound", ( r, p, v ) => new ScdFile( r, v ) ),
            new( "uld", "UI layout", ( r, p, v ) => new UldFile( r, v ) ),
            new( "phyb", "Physics", ( r, p, v ) => new PhybFile( r, p, v ) ),
            new( "skp", "Skeleton parameters", ( r, p, v ) => new SkpFile( r, v ) ),
            new( "kdb", "Kinedriver", ( r, p, v ) => new KdbFile( r, p, v ) ),
            new( "pbd", "Bone deformer", ( r, p, v ) => new PbdFile( r, v ) ),
            new( "shpk", "Shader package", ( r, p, v ) => new ShpkFile( r, v ) ),
            new( "shcd", "Shader", ( r, p, v ) => new ShcdFile( r, v ) ),
            new( "mtrl", "Material", ( r, p, v ) => new MtrlFile( r, v ) ),
            new( "mdl", "Model", ( r, p, v ) => new MdlFile( r, v ) ),
            new( "pap", "Character animation (its timelines; movement goes through glTF)", ( r, p, v ) => new PapFile( r, p, "", true, v ) ),
            new( "sklb", "Skeleton", ( r, p, v ) => {
                var temp = Path.GetTempFileName();
                try {
                    var skeleton = new VfxEditor.SklbFormat.SklbFile( r, temp, true, v );
                    return skeleton.Bones != null ? skeleton : throw new InvalidDataException( "不认识这个骨架版本 / unknown skeleton version" );
                }
                finally { File.Delete( temp ); }
            } ),
        ];

        public static readonly IReadOnlyList<string> PendingHavokFormats = [];

        public static Format Get( string path ) {
            var ext = Path.GetExtension( path ).TrimStart( '.' ).ToLowerInvariant();
            return Formats.FirstOrDefault( x => x.Extension == ext );
        }

        /// <summary>What files of a kind begin with, as the game has them.</summary>
        private static readonly Dictionary<string, string> Beginnings = new() {
            ["avfx"] = "XFVA", ["tmb"] = "TMLB", ["eid"] = "die\0", ["scd"] = "SEDB", ["uld"] = "uldh", ["skp"] = "plks", ["shpk"] = "ShPk", ["shcd"] = "ShCd", ["pap"] = "pap ", ["sklb"] = "blks",
        };

        /// <summary>
        /// Refuses a file that does not begin as its kind does: the parsers do not look, and make an empty or a senseless file of it.
        /// The kinds without letters at the beginning have a version there, or how many entries there are, and then where things are: never nothing at all.
        /// (A .phyb without physics has version 0.)
        /// </summary>
        public static void CheckBeginning( Stream data, string extension ) {
            var first = new byte[12];
            var got = data.ReadAtLeast( first, first.Length, false );
            data.Seek( -got, SeekOrigin.Current );
            if( got == 0 ) throw new InvalidDataException( "文件是空的¦the file is empty" );
            var number = BitConverter.ToUInt32( first );
            if( Beginnings.TryGetValue( extension, out var letters ) ? System.Text.Encoding.Latin1.GetString( first, 0, 4 ) != letters : first.All( b => b == 0 ) || extension == "pbd" && number > 10000 )
                throw new InvalidDataException( $"内容不是 .{extension}，或文件已损坏¦it is not a .{extension} inside, or it is damaged" );
        }

        /// <summary>Raw bytes of a local file, or of a game file read through Lumina when no local file exists.</summary>
        public static byte[] ReadBytes( string path, out string origin ) {
            if( File.Exists( path ) ) {
                origin = "local";
                return File.ReadAllBytes( path );
            }
            var gamePath = path.Replace( '\\', '/' ).ToLowerInvariant();
            if( EffectMod.Chosen( gamePath ) is { } modFile ) {
                origin = "mod";
                return File.ReadAllBytes( modFile );
            }
            if( Dalamud.DataManager == null ) throw new FileNotFoundException( "Not a local file, and no game install is configured", path );
            var file = Dalamud.DataManager.GetFile( gamePath ) ?? throw new FileNotFoundException( "Not found locally or in the game data", path );
            origin = "game";
            return file.Data;
        }

        public static FileManagerFile Parse( byte[] data, string sourcePath, bool verify ) {
            var format = Get( sourcePath ) ?? throw new NotSupportedException( $"Unsupported file type: {Path.GetExtension( sourcePath )}" );
            using var ms = new MemoryStream( data );
            CheckBeginning( ms, format.Extension );
            using var reader = new BinaryReader( ms );
            return format.Parse( reader, sourcePath, verify );
        }
    }
}
