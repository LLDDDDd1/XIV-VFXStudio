using System.Numerics;
using Hexa.NET.ImGui;
using VfxEditor.AvfxFormat;
using VfxEditor.Standalone.Core;
using VfxEditor.Standalone.Preview;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.App;

/// <summary>Placing lights by a model: at its bones and bind points, or where it is clicked.</summary>
internal sealed class LightWindow( nint owner, PreviewWindow preview ) {
    public bool IsOpen;
    private string ModelPath = "", Filter = "", Status = "";
    private readonly List<StagePoint> Chosen = [];
    private Vector3 Color = new( 1, 0.75f, 0.45f);
    private float Power = 2, Range = 3, Away = 0.2f;
    private bool Follow, Always;

    private static Stage? Model => Stage.Current;

    public int Front; // frames to ask for the front: a new tab joins its dock late

    public void Load( string path ) {
        Chosen.Clear();
        try {
            Stage.Current = Stage.Load( path );
            ModelPath = path;
            var guessed = Model!.Points.Count( p => p.Estimated );
            Status = $"{Model.Points.Count} 个点" + ( guessed > 0 ? $"，其中 {guessed} 个没有骨架，位置是按模型估算的" : "" ) + $"¦{Model.Points.Count} points" + ( guessed > 0 ? $", {guessed} estimated from the mesh" : "" );
        }
        catch( Exception e ) { Status = e.Message; }
    }

    public void Draw() {
        var tools = preview.Tools;
        tools.Overlay = IsOpen ? DrawPoints : null;
        if( !IsOpen ) {
            if( tools.Place == PlaceAt ) tools.Place = null;
            return;
        }
        if( Front > 0 ) { Front--; ImGui.SetNextWindowFocus(); }
        ImGui.SetNextWindowSize( new Vector2( 460, 640 ) * ImGuiHelpers.GlobalScale, ImGuiCond.FirstUseEver );
        if( Gui.Begin( "灯光¦Lights###Lights", ref IsOpen ) ) {
            DrawModel();
            DrawLight( tools );
        }
        ImGui.End();
    }

    private void DrawModel() {
        if( Gui.Button( "打开模型…¦Open model…" ) && NativeDialogs.OpenFile( owner, "模型¦Models", "*.mdl;*.fbx;*.glb;*.gltf;*.obj" ) is { } file ) Load( file );
        ImGui.SameLine();
        ImGui.SetNextItemWidth( -1 );
        if( Gui.InputTextWithHint( "##model", "或输入游戏里的 .mdl 路径，回车¦Or a .mdl path in the game, then Enter", ref ModelPath, 256, ImGuiInputTextFlags.EnterReturnsTrue ) ) Load( ModelPath.Trim() );
        var hide = Stage.HideActors;
        if( Gui.Checkbox( "隐藏角色¦Hide characters", ref hide ) ) Stage.HideActors = hide;
        if( Model == null ) {
            if( Status.Length > 0 ) Gui.TextWrapped( Status );
            return;
        }
        ImGui.SameLine();
        if( Gui.Button( "移除模型¦Remove model" ) ) { Stage.Current = null; Chosen.Clear(); Status = ""; return; }
        if( Status.Length > 0 ) Gui.TextWrapped( Status );
        ImGui.SetNextItemWidth( -1 );
        Gui.InputTextWithHint( "##filter", "筛选骨骼和绑定点¦Filter bones and bind points", ref Filter, 64 );
        if( ImGui.BeginChild( "##points", new Vector2( 0, 230 * ImGuiHelpers.GlobalScale ), ImGuiChildFlags.Borders ) )
            foreach( var point in Model.Points.Where( p => p.Name.Contains( Filter, StringComparison.OrdinalIgnoreCase ) ) ) {
                if( ImGui.Selectable( $"{point.Name}##{point.BindId}", Chosen.Contains( point ) ) ) {
                    if( !ImGui.GetIO().KeyCtrl && !ImGui.GetIO().KeyShift ) Chosen.Clear();
                    if( !Chosen.Remove( point ) ) Chosen.Add( point );
                }
                ImGui.SameLine();
                Gui.TextDisabled( $"{point.At.X:0.##}, {point.At.Y:0.##}, {point.At.Z:0.##}{( point.Estimated ? " ~" : "" )}" );
            }
        ImGui.EndChild();
    }

    private void DrawLight( ViewportTools tools ) {
        Gui.SeparatorText( "新的灯¦New lights" );
        ImGui.PushItemWidth( 180 * ImGuiHelpers.GlobalScale );
        Gui.ColorEdit3( "颜色¦Colour", ref Color );
        Gui.SliderFloat( "亮度¦Brightness", ref Power, 0, 10, "%.2f" );
        Gui.SliderFloat( "照射范围（米）¦Range (m)", ref Range, 0.1f, 30, "%.1f" );
        Gui.SliderFloat( "离表面（米）¦Off the surface (m)", ref Away, 0, 2, "%.2f" );
        ImGui.PopItemWidth();
        Gui.Checkbox( "跟随角色的骨骼¦Follows the character's bones", ref Follow );
        if( ImGui.IsItemHovered() ) Gui.SetTooltip( "关：固定在场景里。开：挂到最近的绑定点，偏移自动算好¦Off: fixed in the scene. On: hangs on the nearest bind point, offset worked out" );
        Gui.Checkbox( "一直亮¦Stays on", ref Always );
        if( ImGui.IsItemHovered() ) Gui.SetTooltip( "关：和特效其他部分一起结束¦Off: ends with the rest of the effect" );

        if( preview.Selection.File == null || preview.Effect == null ) { Gui.TextDisabled( "先打开一个特效¦Open an effect first" ); return; }
        ImGui.BeginDisabled( Chosen.Count == 0 );
        if( Gui.Button( $"在选中的点放灯（{Chosen.Count}）¦Light the chosen points ({Chosen.Count})###light" ) ) Add( Chosen.Select( p => At( p ) ) );
        ImGui.EndDisabled();
        ImGui.SameLine();
        var placing = tools.Place == PlaceAt;
        if( Gui.Checkbox( "在预览里点击放灯¦Click in the preview", ref placing ) ) { tools.Place = placing ? PlaceAt : null; Hand(); }

        Gui.SeparatorText( "选中的灯或发射器¦Selected lights or emitters" );
        ImGui.BeginDisabled( Chosen.Count != 1 || preview.Selection.Nodes.Count == 0 );
        if( Gui.Button( "移到这个点¦Move to this point" ) ) { tools.MoveTo( Chosen[0].At ); Hand(); }
        ImGui.SameLine();
        if( Gui.Button( "发射器绑到这个点¦Attach emitters to it" ) ) {
            var emitters = preview.Selection.Nodes.OfType<AvfxEmitter>().ToList();
            if( !new EffectLights( preview.Selection.File ).Attach( emitters, Chosen[0].BindId ?? Nearest( Chosen[0].At, Chosen[0].Bone ) ) ) preview.Selection.Say( "先选择时间轴上的发射器¦Select emitters a timeline starts" );
            preview.Selection.Touch();
        }
        ImGui.EndDisabled();
        Gui.TextDisabled( "灯在预览里显示为小太阳：点选后 G 移动，S 改范围¦Lights show as little suns: click one, G moves it, S changes its range" );
    }

    /// <summary>The character's bind point that is on a bone, or else the closest.</summary>
    private int Nearest( Vector3 at, string? bone ) => preview.Effect!.Scene.Caster is var c ? c.BindPoints.Keys.MinBy( id => Vector3.Distance( c.BindPoint( id ), at ) - ( c.BindPoints[id].Bone == bone ? 100 : 0 ) ) : 0;

    private LightPlace At( StagePoint p ) => !Follow ? new( p.Name, p.At ) : p.BindId is { } own ? new( p.Name, p.At, own, true ) : new( p.Name, p.At, Nearest( p.At, p.Bone ) );

    /// <summary>G, S and the rest work in the preview next.</summary>
    private static void Hand() => ImGui.SetWindowFocus( Gui.Window( PreviewWindow.Title ) );

    private void Add( IEnumerable<LightPlace> places ) {
        var made = new EffectLights( preview.Selection.File! ).Add( places, preview.Effect!, Color, Power, Range, Always );
        preview.Selection.Touch();
        preview.Selection.Set( made );
        Hand();
    }

    private void PlaceAt( Vector3 eye, Vector3 direction, Vector2 mouse ) {
        if( preview.Selection.File == null || preview.Effect == null ) return;
        var near = Model?.Points.Where( p => preview.Tools.Screen( p.At ) is { } at && Vector2.Distance( at, mouse ) < 9 ).MinBy( p => Vector3.Distance( p.At, eye ) );
        if( near != null ) { Add( [At( near )] ); return; }
        Vector3 place;
        if( Model?.Hit( eye, direction ) is { } hit ) place = hit.At + hit.Normal * Away;
        else if( direction.Y < -0.02f ) place = eye + direction * ( eye.Y / -direction.Y ) + Vector3.UnitY * Away; // the ground
        else return;
        Add( [new( Gui.T( "灯光¦Light" ), place, Follow ? Nearest( place, null ) : null )] );
    }

    private void DrawPoints( ImDrawListPtr draw ) {
        if( Model == null ) return;
        foreach( var point in Model.Points ) if( preview.Tools.Screen( point.At ) is { } at ) {
            var chosen = Chosen.Contains( point );
            draw.AddCircleFilled( at, chosen ? 5 : 2.5f, chosen ? 0xFF2C9CFF : point.BindId != null ? 0xC060FFFF : 0xA0FFC080 );
            if( chosen || Vector2.Distance( at, ImGui.GetMousePos() ) < 8 ) draw.AddText( at + new Vector2( 8, -8 ), 0xFFFFFFFF, point.Name );
        }
    }
}
