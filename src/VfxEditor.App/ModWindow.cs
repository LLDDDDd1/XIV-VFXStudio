using System.Numerics;
using Hexa.NET.ImGui;
using VfxEditor.Standalone.Core;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.App;

/// <summary>Browses the open effect mod by option; clicking a file opens it in its editor.</summary>
internal sealed class ModWindow( Action<string, string> openFile, Action<string> playSkill ) {
    private static readonly string[] Extensions = ["", "avfx", "tmb", "pap", "atex", "tex", "scd", "phyb", "sklb", "skp", "eid", "atch", "kdb", "pbd", "mdl", "mtrl", "shpk", "uld"];
    private const string Title = "特效模组¦Effect mod###EffectMod";
    private string Query = "";
    private string Extension = "";
    private List<IGrouping<string, ModPackage.Entry>> Groups = [];
    private Dictionary<string, int> Counts = new( StringComparer.OrdinalIgnoreCase );
    public bool IsOpen;

    public void Open( string path ) {
        EffectMod.Use( path );
        IsOpen = true;
        // Default to showing all files in the mod.
        (Query, Extension) = ("", "");
        Refresh();
        // Only auto-open directly when the entire mod contains a single effect file.
        var all = EffectMod.Files().ToList();
        if( all is [var only] && only.GamePath.EndsWith( ".avfx", StringComparison.OrdinalIgnoreCase ) && Skills.Count == 0 ) openFile( EffectMod.Extract( only ), only.GamePath );
        else Gui.ToFront( Title );
    }

    private Dictionary<string, List<string>> Skills = [];

    private void Refresh() {
        Skills = EffectMod.Files( "tmb" ).Where( e => Standalone.Preview.SkillTimeline.IsSkill( e.GamePath ) ).GroupBy( e => e.Option ).ToDictionary( g => g.Key, g => g.Select( e => e.GamePath ).ToList() );
        Counts.Clear();
        var all = EffectMod.Files().ToList();
        Counts[""] = all.Count;
        foreach( var e in all ) {
            var ext = Path.GetExtension( e.GamePath ).TrimStart( '.' ).ToLowerInvariant();
            if( ext.Length > 0 ) Counts[ext] = Counts.GetValueOrDefault( ext ) + 1;
        }
        Groups = [.. EffectMod.Files( string.IsNullOrEmpty( Extension ) ? null : Extension, Query ).GroupBy( e => e.Option )];
    }

    private string FilterLabel( string ext ) {
        var count = Counts.GetValueOrDefault( ext );
        var name = string.IsNullOrEmpty( ext ) ? Gui.T( "全部¦All" ) : ext;
        return count > 0 ? $"{name} ({count})" : name;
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
            ImGui.SetNextItemWidth( 120 * ImGuiHelpers.GlobalScale );
            if( Gui.BeginCombo( "##ext", FilterLabel( Extension ) ) ) {
                foreach( var ext in Extensions ) {
                    if( ext.Length > 0 && Counts.GetValueOrDefault( ext ) == 0 && ext != Extension ) continue;
                    if( Gui.Selectable( FilterLabel( ext ) + $"##ext_{ext}", ext == Extension ) ) { Extension = ext; Refresh(); }
                }
                ImGui.EndCombo();
            }
            ImGui.SameLine();
            ImGui.SetNextItemWidth( -1 );
            if( Gui.InputTextWithHint( "##query", "搜索技能或文件名¦Search", ref Query, 128 ) ) Refresh();
            ImGui.BeginChild( "##files" );
            foreach( var group in Groups ) {
                if( !ImGui.TreeNodeEx( $"{group.Key} ({group.Count()})###grp_{group.Key}", Query.Length > 0 || Groups.Count <= 2 ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None ) ) continue;
                if( Skills.TryGetValue( group.Key, out var skills ) ) foreach( var skill in skills ) {
                    if( Gui.SmallButton( $"播放技能 {Path.GetFileNameWithoutExtension( skill )}¦Play {Path.GetFileNameWithoutExtension( skill )}##{skill}" ) ) playSkill( skill );
                }
                foreach( var entry in group ) {
                    var extTag = Path.GetExtension( entry.GamePath ).TrimStart( '.' ).ToUpperInvariant();
                    var label = string.IsNullOrEmpty( Extension ) && extTag.Length > 0
                        ? $"[{extTag}] {Path.GetFileName( entry.GamePath )}##{entry.FilePath}"
                        : $"{Path.GetFileName( entry.GamePath )}##{entry.FilePath}";
                    if( Gui.Selectable( label, false, ImGuiSelectableFlags.AllowDoubleClick ) ) openFile( EffectMod.Extract( entry ), entry.GamePath );
                    if( ImGui.IsItemHovered() ) Gui.SetTooltip( entry.GamePath );
                }
                ImGui.TreePop();
            }
            ImGui.EndChild();
        }
        ImGui.End();
    }
}
