using System.Numerics;
using System.Text.RegularExpressions;
using Hexa.NET.ImGui;
using VfxEditor.AvfxFormat;
using VfxEditor.Standalone;
using VfxEditor.Standalone.Core;

namespace VfxEditor.App;

/// <summary>
/// The game's limits as a meter in the status bar, always in sight while working: emitters, timeline rows and binders against
/// the most the game's own effects use, and the problems the export check would report. Yellow near a limit, red past it;
/// a click lists the problems, and a click on one goes to the node.
/// </summary>
internal sealed partial class UsageMeter( EffectSelection selection ) {
    // The most any of the game's effects has (from the survey of its 4484 effects); past these the game may crash
    private const int Emitters = 35, TimelineRows = 27, Binders = 13;

    private AvfxFile? For;
    private DateTime Next;
    private int EmitterCount, ParticleCount, RowCount, BinderCount;
    private List<(bool Error, string Message)> Issues = [];

    private void Update( AvfxFile file ) {
        if( file == For && DateTime.Now < Next ) return;
        (For, Next) = (file, DateTime.Now.AddSeconds( 1 ));
        var main = file.Main;
        (EmitterCount, ParticleCount, BinderCount) = (main.Emitters.Count, main.Particles.Count, main.Binders.Count);
        RowCount = main.Timelines.Select( t => t.Items.Count ).DefaultIfEmpty( 0 ).Max();
        try { Issues = ModChecks.CheckEffect( main ); }
        catch( Exception e ) { Issues = [(false, $"检查没能完成¦The check did not finish: {e.Message}")]; }
        if( EmitterCount > Emitters ) Issues.Insert( 0, (false, $"发射器 {EmitterCount} 个，游戏自带的特效最多 {Emitters} 个¦{EmitterCount} emitters; the game's effects have at most {Emitters}") );
        if( RowCount > TimelineRows ) Issues.Insert( 0, (false, $"一条时间轴有 {RowCount} 项，游戏最多 {TimelineRows} 项¦A timeline has {RowCount} rows; the game has at most {TimelineRows}") );
    }

    /// <summary>The width it takes, so the status bar can put it at its right end.</summary>
    public float Width( AvfxFile? file ) {
        if( file == null ) return 0;
        Update( file );
        return Gui.CalcTextSize( Text() ).X + 40;
    }

    private string Text() => $"{Gui.T( "发射器¦Emitters" )} {EmitterCount}/{Emitters}  ·  {Gui.T( "粒子¦Particles" )} {ParticleCount}  ·  {Gui.T( "时间轴项¦Rows" )} {RowCount}/{TimelineRows}  ·  {Gui.T( "绑定点¦Binders" )} {BinderCount}/{Binders}  ·  {Problems()}";

    private string Problems() {
        var errors = Issues.Count( i => i.Error );
        var warnings = Issues.Count - errors;
        return errors > 0 ? $"{Gui.T( "会崩溃¦Crashes" )} {errors}" + ( warnings > 0 ? $" / {Gui.T( "警告¦warnings" )} {warnings}" : "" )
            : warnings > 0 ? $"{Gui.T( "警告¦Warnings" )} {warnings}" : Gui.T( "没有问题¦No problems" );
    }

    private static Vector4 Level( int count, int limit ) => count > limit ? new( 1, 0.35f, 0.35f, 1 ) : count > limit * 0.8f ? new( 1, 0.85f, 0.3f, 1 ) : new( 0.6f, 0.6f, 0.6f, 1 );

    public void Draw( AvfxFile? file ) {
        if( file == null ) return;
        Update( file );
        void Part( string text, Vector4 colour, string help ) {
            Gui.TextColored( colour, text );
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( help );
            if( ImGui.IsItemClicked() ) ImGui.OpenPopup( "##usage" );
            ImGui.SameLine( 0, 0 );
            Gui.TextDisabled( "  ·  " );
            ImGui.SameLine( 0, 0 );
        }
        Part( $"{Gui.T( "发射器¦Emitters" )} {EmitterCount}/{Emitters}", Level( EmitterCount, Emitters ), "游戏自带特效里最多有 35 个发射器，超过时游戏可能崩溃¦The game's effects have at most 35 emitters; more may crash it" );
        Part( $"{Gui.T( "粒子¦Particles" )} {ParticleCount}", new( 0.6f, 0.6f, 0.6f, 1 ), "粒子节点的数量¦Particle nodes" );
        Part( $"{Gui.T( "时间轴项¦Rows" )} {RowCount}/{TimelineRows}", Level( RowCount, TimelineRows ), "一条时间轴最多 27 项（取项目最多的那条）¦A timeline holds at most 27 rows (the fullest one counts)" );
        Part( $"{Gui.T( "绑定点¦Binders" )} {BinderCount}/{Binders}", Level( BinderCount, Binders ), "游戏自带特效里最多有 13 个绑定点¦The game's effects have at most 13 binders" );
        var errors = Issues.Count( i => i.Error );
        var colour = errors > 0 ? new Vector4( 1, 0.35f, 0.35f, 1 ) : Issues.Count > 0 ? new Vector4( 1, 0.85f, 0.3f, 1 ) : new Vector4( 0.5f, 0.85f, 0.55f, 1 );
        Gui.TextColored( colour, Problems() );
        if( ImGui.IsItemHovered() ) Gui.SetTooltip( Issues.Count > 0 ? "点一下看是哪些，再点一条跳到那个节点¦Click to list them; click one to go to its node" : "导出检查不会报任何问题¦The export check finds nothing" );
        if( ImGui.IsItemClicked() ) ImGui.OpenPopup( "##usage" );

        if( ImGui.BeginPopup( "##usage" ) ) {
            if( Issues.Count == 0 ) Gui.TextDisabled( "没有问题¦No problems" );
            foreach( var (error, message, i) in Issues.Select( ( x, i ) => (x.Error, x.Message, i) ) ) {
                ImGui.PushStyleColor( ImGuiCol.Text, error ? 0xFF6060FF : 0xFF50D8FF );
                var go = ImGui.Selectable( $"{( error ? "✖" : "!" )}  {Gui.T( message )}##{i}" );
                ImGui.PopStyleColor();
                if( go && NodeIn( file, message ) is { } node ) {
                    selection.Set( [node] );
                    file.SelectItem( node );
                }
            }
            ImGui.EndPopup();
        }
    }

    [GeneratedRegex( @"(粒子 particle|发射器 emitter|模型 model)\s+(\d+)" )]
    private static partial Regex Place();

    /// <summary>The node a message names ("粒子 particle 3"…), if any.</summary>
    private static AvfxNode? NodeIn( AvfxFile file, string message ) {
        if( Place().Match( message ) is not { Success: true } m ) return null;
        var i = int.Parse( m.Groups[2].Value );
        var main = file.Main;
        return m.Groups[1].Value[0] switch {
            '粒' when i < main.Particles.Count => main.Particles[i],
            '发' when i < main.Emitters.Count => main.Emitters[i],
            '模' when i < main.Models.Count => main.Models[i],
            _ => null,
        };
    }
}
