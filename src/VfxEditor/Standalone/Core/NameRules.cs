using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace VfxEditor.Standalone.Core {
    /// <summary>What the name of a file says it is: a texture's kind by how the name ends (shirt-D.png), whose model it is by a word in it. The words can be changed.</summary>
    public static class NameRules {
        public sealed class Rule {
            /// <summary>A texture's role, or a race such as c0201.</summary>
            public string Id;
            public string Name;
            public List<string> Words = [];
            [JsonIgnore] public bool Race => Id.Length == 5 && Id[0] == 'c' && char.IsDigit( Id[1] );
        }

        public static List<Rule> Default() {
            List<Rule> rules = [
                new() { Id = "base", Name = "颜色（漫反射）¦Colour (diffuse)", Words = ["d", "base", "diff", "diffuse", "color", "colour", "albedo", "basecolor", "col", "漫反射", "颜色", "固有色"] },
                new() { Id = "normal", Name = "法线¦Normal", Words = ["n", "norm", "normal", "nrm", "nor", "法线"] },
                new() { Id = "mask", Name = "遮罩¦Mask", Words = ["m", "mask", "mult", "multi", "orm", "遮罩"] },
                new() { Id = "id", Name = "染色编号¦Dye index", Words = ["id", "index", "染色"] },
                new() { Id = "specular", Name = "高光¦Specular", Words = ["s", "spec", "specular", "高光"] },
            ];
            (string English, string Chinese)[] races = [("midlander", "人族"), ("highlander", "高地"), ("elezen", "精灵"), ("miqote", "猫魅"), ("roegadyn", "鲁加"), ("lalafell", "拉拉菲尔"), ("aura", "敖龙"), ("hrothgar", "硌狮"), ("viera", "维埃拉")];
            for( var i = 0; i < races.Length; i++ ) foreach( var male in new[] { true, false } ) {
                var (english, chinese) = races[i];
                List<string> words = [$"{english}{( male ? "male" : "female" )}", $"{chinese}{( male ? "男" : "女" )}", $"{chinese}族{( male ? "男" : "女" )}"];
                if( chinese.EndsWith( '族' ) ) words.RemoveAt( 2 );
                if( i == 0 ) words.InsertRange( 0, male ? ["male", "男"] : ["female", "女"] );
                rules.Add( new() { Id = $"c{i * 2 + ( male ? 1 : 2 ):00}01", Name = $"{chinese}{( chinese.EndsWith( '族' ) ? "" : "族" )}{( male ? "男" : "女" )}¦{char.ToUpper( english[0] )}{english[1..]} {( male ? "♂" : "♀" )}", Words = [.. words.Distinct()] } );
            }
            return rules;
        }

        private static string FilePath => Path.Combine( Dalamud.PluginInterface?.ConfigDirectory?.ToString() ?? ".", "name-rules.json" );
        private static List<Rule> rules;

        public static List<Rule> All {
            get {
                if( rules != null ) return rules;
                var made = Default();
                try {
                    // Only the words are the user's; kinds and names are the program's
                    if( File.Exists( FilePath ) && JsonConvert.DeserializeObject<Dictionary<string, List<string>>>( File.ReadAllText( FilePath ) ) is { } saved )
                        foreach( var rule in made ) if( saved.TryGetValue( rule.Id, out var words ) && words != null ) rule.Words = words;
                }
                catch( Exception e ) { Dalamud.Error( e, "Could not read the naming rules" ); }
                return rules = made;
            }
        }

        /// <summary>Changes a rule's words ("d, diffuse"); null puts every rule back as it came.</summary>
        public static void Set( Rule rule, string words ) {
            if( rule == null ) rules = Default();
            else rule.Words = [.. words.Split( [',', '，', '、', ' ', ';', '；'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries ).Select( w => w.Trim( '-', '_', '.' ).ToLowerInvariant() ).Where( w => w.Length > 0 ).Distinct()];
            try { File.WriteAllText( FilePath, JsonConvert.SerializeObject( All.ToDictionary( r => r.Id, r => r.Words ), Formatting.Indented ) ); }
            catch( Exception e ) { Dalamud.Error( e, "Could not save the naming rules" ); }
        }

        // Says how large or which try it is, not what: shirt_D_2k_v3.png
        private static readonly Regex Aside = new( @"^(?:\d+k?|v\d+|final|copy|new|hr1|dx\d*|gl|opengl|directx|副本|最终)$", RegexOptions.IgnoreCase );
        private static readonly Regex Code = new( @"c(\d{2}01)(?!\d)", RegexOptions.IgnoreCase );
        private static bool Chinese( string word ) => word.Any( c => c >= 0x3400 && c <= 0x9FFF );

        /// <summary>base, normal, mask, id, specular, or other when nothing says.</summary>
        public static string Texture( string file ) {
            var stem = Path.GetFileNameWithoutExtension( file ).ToLowerInvariant();
            var tokens = Regex.Split( stem, @"[_\-\s.()（）\[\]]+" ).Where( t => t.Length > 0 ).ToList();
            while( tokens.Count > 1 && Aside.IsMatch( tokens[^1] ) ) tokens.RemoveAt( tokens.Count - 1 );
            if( tokens.Count == 0 ) return "other";
            var end = tokens[^1];
            var textures = All.Where( r => !r.Race ).ToList();
            return ( textures.Find( r => r.Words.Contains( end ) )
                // JacketBaseColor, 外套法线: longer words also without a gap before them
                ?? textures.SelectMany( r => r.Words.Where( w => Chinese( w ) ? stem.Contains( w ) : w.Length > 3 && end.EndsWith( w ) ).Select( w => (Rule: r, w.Length) ) ).OrderByDescending( x => x.Length ).FirstOrDefault().Rule )?.Id ?? "other";
        }

        /// <summary>The race a model is for, such as c0201; null when the name does not say.</summary>
        public static string Race( string file ) {
            var stem = Path.GetFileNameWithoutExtension( file ).ToLowerInvariant();
            if( Code.Match( stem ) is { Success: true } m && All.Any( r => r.Id == $"c{m.Groups[1].Value}" ) ) return $"c{m.Groups[1].Value}";
            var plain = Regex.Replace( stem, @"[_\-\s.'’]+", "" );
            return All.Where( r => r.Race ).SelectMany( r => r.Words.Where( w => plain.Contains( w ) ).Select( w => (r.Id, w.Length) ) ).OrderByDescending( x => x.Length ).FirstOrDefault().Id;
        }
    }
}
