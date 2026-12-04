using System;
using System.Linq;
using System.Text.Json.Nodes;
using VfxEditor.Automation;

namespace VfxEditor.Standalone.Core {
    /// <summary>Finding skills by name and making one look like another.</summary>
    public sealed partial class EditorSession {
        private static JsonObject Describe( SkillCatalog.Skill s ) => new() { ["id"] = s.Id, ["name"] = s.Name, ["job"] = s.Job, ["pvp"] = s.Pvp, ["timeline"] = s.Timeline, ["hit"] = s.Hit };

        public JsonObject FindSkills( string query, int limit ) => Run( () => {
            var found = SkillCatalog.Search( query ).ToList();
            return Wire.Success( new JsonObject { ["total"] = found.Count, ["skills"] = new JsonArray( found.Take( limit ).Select( s => ( JsonNode )Describe( s ) ).ToArray() ) } );
        } );

        public JsonObject ReplaceSkill( string target, string source, string part, bool remove ) => Run( () => {
            if( remove ) {
                if( string.IsNullOrEmpty( target ) ) foreach( var change in SkillReplace.Changes.ToList() ) SkillReplace.Remove( change.Target.Timeline );
                else SkillReplace.Remove( SkillCatalog.Resolve( target ).Timeline );
            }
            else if( !string.IsNullOrEmpty( target ) ) SkillReplace.Apply( target, source ?? throw new ArgumentException( "source is required / 需要来源技能" ), Enum.Parse<SkillReplace.Part>( part, true ) );
            return Wire.Success( new JsonObject {
                ["replacements"] = new JsonArray( SkillReplace.Changes.Select( c => ( JsonNode )new JsonObject {
                    ["target"] = Describe( c.Target ), ["source"] = Describe( c.Source ), ["part"] = c.What.ToString().ToLowerInvariant(),
                    ["files"] = new JsonArray( c.Files.Keys.Select( f => ( JsonNode )f ).ToArray() ), ["notes"] = new JsonArray( c.Notes.Select( n => ( JsonNode )n ).ToArray() ),
                } ).ToArray() ),
            } );
        } );
    }
}
