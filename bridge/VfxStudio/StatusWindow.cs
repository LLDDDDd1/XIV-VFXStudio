using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace VfxStudio;

/// <summary>/vfxstudio: what the editor sent last, what plays, and what went wrong; with buttons to play again, stop and take back.</summary>
internal sealed class StatusWindow : Window {
    private readonly Plugin plugin;

    public StatusWindow( Plugin plugin ) : base( "VFX Studio###VfxStudioStatus" ) {
        this.plugin = plugin;
        Size = new( 460, 320 );
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw() {
        var state = plugin.State;
        ImGui.TextUnformatted( state.LastRequest == DateTime.MinValue ? "编辑器还没有连过来 / no word from the editor yet"
            : $"编辑器上次连接 / last from the editor: {( DateTime.Now - state.LastRequest ).TotalSeconds:0} 秒前 / s ago" );
        if( plugin.Player.Missing.Length > 0 ) ImGui.TextColored( new System.Numerics.Vector4( 1, 0.6f, 0.3f, 1 ), $"无法播放 / cannot play {plugin.Player.Missing}" );
        ImGui.Separator();
        ImGui.TextUnformatted( $"临时模组 / temporary mod: {state.Files.Count} 个文件 / files" );
        foreach( var file in state.Files.Take( 12 ) ) ImGui.BulletText( file );
        if( state.Files.Count > 12 ) ImGui.TextDisabled( $"… +{state.Files.Count - 12}" );
        ImGui.TextUnformatted( $"正在播放 / playing: {( state.Playing.Length > 0 ? state.Playing : "-" )}" );
        if( state.Error.Length > 0 ) ImGui.TextColored( new System.Numerics.Vector4( 1, 0.45f, 0.4f, 1 ), state.Error );
        ImGui.Separator();
        ImGui.BeginDisabled( state.LastPlay == null );
        if( ImGui.Button( "再播放一次 / Play again" ) ) plugin.Try( () => plugin.Play( state.LastPlay! ) );
        ImGui.EndDisabled();
        ImGui.SameLine();
        if( ImGui.Button( "停止 / Stop" ) ) plugin.Try( () => plugin.Player.Stop() );
        ImGui.SameLine();
        if( ImGui.Button( "撤回改动 / Take back" ) ) plugin.Try( plugin.Clear );
    }
}
