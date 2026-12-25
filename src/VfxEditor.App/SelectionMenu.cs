using Hexa.NET.ImGui;
using VfxEditor.AvfxFormat;
using VfxEditor.Standalone.Core;
using VfxEditor.Standalone.Preview;

namespace VfxEditor.App;

/// <summary>The right-click menu of the preview, the outliner and the node graph.</summary>
internal sealed class SelectionMenu( EffectSelection selection ) {
    private const string Id = "##selection";
    private List<AvfxNode> Here = [];
    private bool Opening;

    /// <summary>What the mouse is over in the list of things under it.</summary>
    public AvfxNode? Hot { get; private set; }

    /// <summary>Opens the menu for what is under the mouse, topmost first.</summary>
    public void Open( List<AvfxNode> here ) {
        Here = here;
        Opening = true;
        if( here.Count > 0 && !here.Any( selection.Has ) ) selection.Set( [here[0]] );
    }

    /// <param name="all">What "all" means here.</param>
    /// <param name="more">Commands only this place has.</param>
    public void Draw( Func<IEnumerable<AvfxNode>> all, Action? more = null ) {
        Hot = null;
        if( Opening ) ImGui.OpenPopup( Id );
        Opening = false;
        if( !ImGui.BeginPopup( Id ) ) return;
        if( selection.File is { } file ) Items( file, all, more );
        ImGui.EndPopup();
    }

    private void Items( AvfxFile file, Func<IEnumerable<AvfxNode>> all, Action? more ) {
        var io = ImGui.GetIO();
        var there = EffectBatch.All( file ).ToList();
        Here.RemoveAll( n => !there.Contains( n ) );
        if( Here.Count > 1 ) {
            Gui.TextDisabled( "鼠标下的内容（Shift 多选）¦Under the mouse (Shift adds)" );
            for( var i = 0; i < Here.Count; i++ ) {
                var node = Here[i];
                var add = io.KeyShift || io.KeyCtrl;
                if( ImGui.Selectable( $"{EffectSelection.NameOf( node )}{( node is AvfxParticle p ? "   " + EffectSelection.BlendOf( p ) : "" )}##{i}", selection.Has( node ), add ? ImGuiSelectableFlags.NoAutoClosePopups : 0 ) ) selection.Click( node, add );
                if( ImGui.IsItemHovered() ) Hot = node;
            }
            ImGui.Separator();
        }
        var any = selection.Nodes.Count > 0;
        if( Gui.BeginMenu( "选择¦Select" ) ) {
            if( Gui.MenuItem( "全选¦All", "A" ) ) selection.Set( all() );
            if( Gui.MenuItem( "取消选择¦None", "Alt+A", false, any ) ) selection.Nodes.Clear();
            if( Gui.MenuItem( "反选¦Invert", "Ctrl+I" ) ) selection.Set( all().Except( selection.Nodes ) );
            ImGui.Separator();
            if( Gui.MenuItem( "同类型的¦Same type", "", false, any ) ) Like( there, TypeOf );
            var particles = selection.Nodes.OfType<AvfxParticle>().Any();
            if( Gui.MenuItem( "同混合方式的粒子¦Particles blended alike", "", false, particles ) ) Like( there, n => n is AvfxParticle p ? p.DrawModeType.Value : null );
            if( Gui.MenuItem( "用同一贴图的粒子¦Particles sharing a texture", "", false, particles ) ) {
                var textures = selection.Nodes.OfType<AvfxParticle>().SelectMany( Textures ).ToHashSet();
                selection.Set( there.Where( n => selection.Has( n ) || n is AvfxParticle && Textures( n ).Any( textures.Contains ) ).ToList() );
            }
            ImGui.Separator();
            if( Gui.MenuItem( "发射它的¦What emits it", "", false, any ) ) Related( there, n => n.Parents.Select( p => p.Node ) );
            if( Gui.MenuItem( "它发射的¦What it emits", "", false, any ) ) Related( there, n => n.ChildNodes );
            ImGui.EndMenu();
        }
        more?.Invoke();
        ImGui.Separator();
        if( Gui.MenuItem( "打开编辑¦Edit", "", false, any ) ) file.SelectItem( selection.Active );
        if( Gui.MenuItem( "复制¦Copy", "Ctrl+C", false, any ) ) NodeClipboard.Copy( selection );
        if( Gui.MenuItem( "剪切¦Cut", "Ctrl+X", false, any ) ) NodeClipboard.Cut( selection );
        if( Gui.MenuItem( NodeClipboard.Current is { } clip ? $"粘贴（{clip.Summary().Split( '¦' )[0]}）¦Paste ({clip.Summary().Split( '¦' )[1]})" : "粘贴¦Paste", "Ctrl+V", false, NodeClipboard.Current != null ) ) NodeClipboard.Paste( selection );
        if( selection.Other?.Invoke() is { File: { } beside } other && Gui.MenuItem( $"复制到 {NodeClipboard.NameOf( beside )}¦Copy into {NodeClipboard.NameOf( beside )}", "", false, any ) ) NodeClipboard.Send( selection, other );
        if( Gui.MenuItem( "原地复制一份¦Duplicate", "Shift+D", false, any ) ) selection.Duplicate();
        if( selection.Nodes.Any( n => n is AvfxEmitter ) && Gui.MenuItem( "连粒子一起复制一份¦Duplicate with its particles", "Ctrl+Shift+D" ) ) selection.Duplicate( deep: true );
        if( Gui.MenuItem( "改成常驻¦Make it lasting", "", false, selection.Nodes.Any( n => n is AvfxParticle or AvfxEmitter or AvfxTimeline or AvfxBinder ) ) ) selection.MakeLasting();
        if( Gui.Modern && ImGui.IsItemHovered() ) Gui.SetTooltip( "一直显示，跟着角色移动和转身。放出它的发射器、时间轴里的条目和绑定点一起改¦Always shown, moving and turning with the character. The emitter, timeline entries and bind point it depends on change too" );
        if( Gui.MenuItem( "删除¦Delete", "X", false, any ) ) selection.Delete();
        ImGui.Separator();
        if( Gui.MenuItem( "隐藏 / 显示¦Hide or show", "H", false, any ) ) selection.ToggleShown();
        if( Gui.MenuItem( "只留选中的¦Hide the others", "Shift+H", false, any ) ) selection.Isolate();
        if( Gui.MenuItem( "全部显示¦Show all", "Alt+H" ) ) { new EffectBatch( file, all() ).Show( true ); selection.Touch(); }
    }

    private static object TypeOf( AvfxNode node ) => node is AvfxParticle p ? AvfxRuntime.KindOf( p ) : node.GetType();
    private static IEnumerable<AvfxNode> Textures( AvfxNode node ) => node.ChildNodes.Where( c => c is AvfxTexture );

    private void Like( List<AvfxNode> there, Func<AvfxNode, object?> what ) {
        var wanted = selection.Nodes.Select( what ).Where( w => w != null ).ToHashSet();
        selection.Set( there.Where( n => wanted.Contains( what( n ) ) ).ToList() );
    }

    /// <summary>Particles and emitters (lights too) one step up or down.</summary>
    private void Related( List<AvfxNode> there, Func<AvfxNode, IEnumerable<AvfxNode>> next ) {
        var found = selection.Nodes.SelectMany( next ).Where( n => n is AvfxParticle or AvfxEmitter or AvfxEffector && there.Contains( n ) ).Distinct().ToList();
        if( found.Count > 0 ) selection.Set( found );
        else selection.Say( "没有¦There is none" );
    }
}
