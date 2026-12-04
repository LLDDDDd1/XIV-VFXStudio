using System.Numerics;
using Hexa.NET.ImGui;
using VfxEditor.Standalone.Core;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.App;

/// <summary>Makes one skill look like another, and lists the replacements made so far.</summary>
internal sealed class SkillReplaceWindow( Action<string> playSkill, Action export ) {
    private sealed class Picker {
        public string Query = "";
        public SkillCatalog.Skill? Chosen;
        public List<SkillCatalog.Skill>? Found;
    }

    private static readonly (SkillReplace.Part Part, string Label)[] Parts = [(SkillReplace.Part.All, "动作和特效 Both"), (SkillReplace.Part.Motion, "只换动作 Animation"), (SkillReplace.Part.Effects, "只换特效 Effects")];

    public bool IsOpen;
    private readonly Picker Target = new(), Source = new();
    private SkillReplace.Part What;
    private string Error = "";

    /// <summary>Self-test: "target=source".</summary>
    public void Open( string? pair = null ) {
        IsOpen = true;
        if( pair?.Split( '=', 2 ) is not [var target, var source] ) return;
        Target.Chosen = SkillCatalog.Resolve( target );
        Source.Chosen = SkillCatalog.Resolve( source );
        Apply();
    }

    public void Draw() {
        if( !IsOpen ) return;
        ImGui.SetNextWindowSize( new Vector2( 820, 600 ) * ImGuiHelpers.GlobalScale, ImGuiCond.FirstUseEver );
        if( ImGui.Begin( "技能替换 Replace skill###ReplaceSkill", ref IsOpen ) ) DrawBody();
        ImGui.End();
    }

    private void DrawBody() {
        var scale = ImGuiHelpers.GlobalScale;
        var width = ( ImGui.GetContentRegionAvail().X - ImGui.GetStyle().ItemSpacing.X ) / 2;
        var height = Math.Max( 160 * scale, ImGui.GetContentRegionAvail().Y * 0.5f );
        DrawPicker( "target", "要改的技能 Skill to change", Target, new Vector2( width, height ) );
        ImGui.SameLine();
        DrawPicker( "source", "换成 Make it look like", Source, new Vector2( width, height ) );

        foreach( var (part, label) in Parts ) {
            if( ImGui.RadioButton( label, What == part ) ) What = part;
            ImGui.SameLine();
        }
        ImGui.BeginDisabled( Target.Chosen == null || Source.Chosen == null );
        if( ImGui.Button( "替换 Replace" ) ) Apply();
        ImGui.EndDisabled();
        if( Error.Length > 0 ) ImGui.TextColored( new Vector4( 1, 0.5f, 0.4f, 1 ), Error );

        ImGui.Separator();
        if( SkillReplace.Changes.Count == 0 ) {
            ImGui.TextDisabled( "还没有替换 / No replacements yet" );
            return;
        }
        if( ImGui.Button( "导出模组… Export mod" ) ) export();
        ImGui.BeginChild( "##changes" );
        foreach( var change in SkillReplace.Changes.ToList() ) {
            ImGui.PushID( change.Target.Timeline );
            if( ImGui.SmallButton( "播放 Play" ) ) playSkill( change.Target.Timeline );
            ImGui.SameLine();
            if( ImGui.SmallButton( "撤销 Remove" ) ) {
                SkillReplace.Remove( change.Target.Timeline );
                playSkill( change.Target.Timeline );
            }
            ImGui.SameLine();
            ImGui.TextUnformatted( $"{change.Target.Name} → {change.Source.Name}   {Parts.First( p => p.Part == change.What ).Label}" );
            foreach( var note in change.Notes ) {
                ImGui.Indent();
                ImGui.PushStyleColor( ImGuiCol.Text, new Vector4( 1, 0.8f, 0.45f, 1 ) );
                ImGui.TextWrapped( note );
                ImGui.PopStyleColor();
                ImGui.Unindent();
            }
            ImGui.PopID();
        }
        ImGui.EndChild();
    }

    private void Apply() {
        Error = "";
        try {
            SkillReplace.Apply( Target.Chosen!.Timeline, Source.Chosen!.Timeline, What );
            playSkill( Target.Chosen.Timeline );
        }
        catch( Exception e ) { Error = e.Message; }
    }

    private static void DrawPicker( string id, string title, Picker picker, Vector2 size ) {
        ImGui.BeginChild( id, size, ImGuiChildFlags.Borders );
        ImGui.TextUnformatted( picker.Chosen == null ? title : $"{title}: {picker.Chosen.Name}" );
        ImGui.SetNextItemWidth( -1 );
        if( ImGui.InputTextWithHint( "##query", "技能名或职业 Skill or job", ref picker.Query, 64 ) || picker.Found == null ) picker.Found = [.. SkillCatalog.Search( picker.Query ).Take( 300 )];
        ImGui.BeginChild( "##list" );
        foreach( var skill in picker.Found ) {
            if( ImGui.Selectable( $"{skill.Name}##{skill.Id}", picker.Chosen == skill ) ) picker.Chosen = skill;
            ImGui.SameLine();
            ImGui.TextDisabled( skill.Pvp ? $"{skill.Job} PvP" : skill.Job );
        }
        ImGui.EndChild();
        ImGui.EndChild();
    }
}
