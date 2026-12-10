using System.Numerics;
using Hexa.NET.ImGui;
using VfxEditor.Standalone.Core;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.App;

/// <summary>Browses the open effect mod by option; clicking a file opens it in its editor.</summary>
internal sealed class ModWindow( Action<string, string> openFile, Action<string> playSkill ) {
    private static readonly string[] Extensions = ["avfx", "tmb", "pap", "atex", "tex", "scd", "phyb", "sklb", "skp", "eid", "atch", "kdb", "pbd", "mdl", "mtrl", "shpk", "uld"];
    private const string Title = "特效模组¦Effect mod###EffectMod";
    private string Query = "";
    private string Extension = "avfx";
    private List<IGrouping<string, ModPackage.Entry>> Groups = [];
    public bool IsOpen;

    public void Open( string path ) {
        EffectMod.Use( path );
        IsOpen = true;
        (Query, Extension) = ("", EffectMod.Files( "avfx" ).Any() ? "avfx" : Extensions.FirstOrDefault( e => EffectMod.Files( e ).Any() ) ?? "avfx");
        Refresh();
        // With one effect in it there is nothing to choose.
        if( Extension == "avfx" && EffectMod.Files( "avfx" ).DistinctBy( e => e.FilePath ).ToList() is [var only] && Skills.Count == 0 ) openFile( EffectMod.Extract( only ), only.GamePath );
        else Gui.ToFront( Title );
    }

    private Dictionary<string, List<string>> Skills = [];

    private void Refresh() {
        Skills = EffectMod.Files( "tmb" ).Where( e => Standalone.Preview.SkillTimeline.IsSkill( e.GamePath ) ).GroupBy( e => e.Option ).ToDictionary( g => g.Key, g => g.Select( e => e.GamePath ).ToList() );
        Groups = Groups = [.. EffectMod.Files( Extension, Query ).GroupBy( e => e.Option )];
    }

    public void Draw() {
        if( !IsOpen || EffectMod.Current == null ) return;
        ImGui.SetNextWindowSize( new Vector2( 620, 560 ) * ImGuiHelpers.GlobalScale, ImGuiCond.FirstUseEver );
        if( Gui.Begin( Title, ref IsOpen ) ) {
            Gui.TextUnformatted( EffectMod.Current.Name );
            ImGui.SameLine();
            if( Gui.SmallButton( "关闭模组¦Close mod" ) ) {
                EffectMod.Use( null );
                ImGui.End();
                return;
            }
            ImGui.SetNextItemWidth( 100 * ImGuiHelpers.GlobalScale );
            if( Gui.BeginCombo( "##ext", Extension ) ) {
                foreach( var ext in Extensions ) if( Gui.Selectable( ext, ext == Extension ) ) { Extension = ext; Refresh(); }
                ImGui.EndCombo();
            }
            ImGui.SameLine();
            ImGui.SetNextItemWidth( -1 );
            if( Gui.InputTextWithHint( "##query", "搜索技能或文件名¦Search", ref Query, 128 ) ) Refresh();
            ImGui.BeginChild( "##files" );
            foreach( var group in Groups ) {
                if( !ImGui.TreeNodeEx( group.Key, Query.Length > 0 || Groups.Count == 1 ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None ) ) continue;
                if( Skills.TryGetValue( group.Key, out var skills ) ) foreach( var skill in skills ) {
                    if( Gui.SmallButton( $"播放技能 {Path.GetFileNameWithoutExtension( skill )}¦Play {Path.GetFileNameWithoutExtension( skill )}##{skill}" ) ) playSkill( skill );
                }
                foreach( var entry in group ) {
                    if( Gui.Selectable( $"{Path.GetFileName( entry.GamePath )}##{entry.FilePath}" ) ) openFile( EffectMod.Extract( entry ), entry.GamePath );
                    if( ImGui.IsItemHovered() ) Gui.SetTooltip( entry.GamePath );
                }
                ImGui.TreePop();
            }
            ImGui.EndChild();
        }
        ImGui.End();
    }
}
