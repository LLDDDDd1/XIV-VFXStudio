using System.Diagnostics;
using System.Numerics;
using Hexa.NET.ImGui;
using VfxEditor.Standalone.Core;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.App;

/// <summary>
/// The mods in Penumbra's folder on this computer (found through the Dalamud config), in Penumbra's own folders:
/// browse one's files, make a new one, put the edited files into one, or install a .pmp there.
/// </summary>
internal sealed class PenumbraWindow( nint owner, Action<string> openMod, Func<List<(string Target, byte[] Data)>> changed ) {
    public const string Title = "Penumbra 模组库¦Penumbra mods###PenumbraMods";
    public bool IsOpen;
    private List<PenumbraLibrary.Mod> Mods = [];
    private PenumbraLibrary.Mod? Chosen;
    private string Query = "", Status = "";
    private string NewName = "", NewAuthor = "", NewDescription = "";
    private bool Creating;
    private bool Loaded;

    public void Open() {
        IsOpen = true;
        Reload();
        Gui.ToFront( Title );
    }

    private void Reload() {
        try { Mods = PenumbraLibrary.List(); }
        catch( Exception e ) { Status = e.Message; }
        Loaded = true;
        if( Chosen != null ) Chosen = Mods.FirstOrDefault( m => m.Folder == Chosen.Folder );
    }

    public void Draw() {
        if( !IsOpen ) return;
        if( !Loaded ) Reload();
        ImGui.SetNextWindowSize( new Vector2( 820, 620 ) * ImGuiHelpers.GlobalScale, ImGuiCond.FirstUseEver );
        if( Gui.Begin( Title, ref IsOpen ) ) Body();
        ImGui.End();
    }

    private void Body() {
        var root = PenumbraLibrary.Root;
        if( root.Length == 0 || !Directory.Exists( root ) ) {
            Gui.TextWrapped( "没有在 Dalamud 配置（%AppData%/XIVLauncher(CN)/pluginConfigs/Penumbra.json）里找到 Penumbra 的模组目录。可以在下面直接填写。¦Penumbra's mod folder was not found in the Dalamud config. Type it below." );
        }
        Gui.TextDisabled( "模组目录¦Mod folder" );
        ImGui.SameLine();
        ImGui.SetNextItemWidth( -260 * ImGuiHelpers.GlobalScale );
        var typed = root;
        if( ImGui.InputText( "##root", ref typed, 400 ) ) { PenumbraLibrary.Override = typed; Loaded = false; }
        ImGui.SameLine();
        if( Gui.SmallButton( "刷新¦Reload" ) ) Reload();
        ImGui.SameLine();
        if( Gui.SmallButton( "新建模组¦New mod" ) ) Creating = !Creating;
        ImGui.SameLine();
        if( Gui.SmallButton( "安装 .pmp…¦Install .pmp…" ) && NativeDialogs.OpenFile( owner, "Penumbra 模组¦Penumbra mod", "*.pmp" ) is { Length: > 0 } pmp ) {
            try {
                var folder = PenumbraLibrary.Install( pmp );
                Reload();
                Chosen = Mods.FirstOrDefault( m => m.Folder == folder );
                Status = Gui.T( PenumbraLibrary.TellPenumbra( folder ) ? "已安装，Penumbra 已经载入它¦Installed, and Penumbra has loaded it" : "已安装。Penumbra 没有响应（没开游戏或关了 HTTP API），到 Penumbra 里点“重新加载模组”后就能用¦Installed. Penumbra did not answer (game closed or its HTTP API off): press Reload mods in Penumbra to use it" );
            }
            catch( Exception e ) { Status = e.Message; }
        }
        if( Creating ) DrawCreate();
        if( Status.Length > 0 ) Gui.TextColored( new Vector4( 1, 0.8f, 0.45f, 1 ), Status );

        var side = 360 * ImGuiHelpers.GlobalScale;
        ImGui.BeginChild( "##list", new Vector2( side, 0 ), ImGuiChildFlags.Borders | ImGuiChildFlags.ResizeX );
        ImGui.SetNextItemWidth( -1 );
        Gui.InputTextWithHint( "##q", "搜索模组名、作者或分类¦Search name, author or folder", ref Query, 128 );
        Gui.TextDisabled( $"{Mods.Count} 个模组¦{Mods.Count} mods" );
        DrawTree();
        ImGui.EndChild();
        ImGui.SameLine();
        ImGui.BeginChild( "##detail", Vector2.Zero, ImGuiChildFlags.Borders );
        DrawDetail();
        ImGui.EndChild();
    }

    /// <summary>Mods under Penumbra's folders (sort_order.json), or a flat list while searching.</summary>
    private void DrawTree() {
        var shown = Mods.Where( m => Query.Length == 0 || m.Sort.Contains( Query, StringComparison.OrdinalIgnoreCase ) || m.Author.Contains( Query, StringComparison.OrdinalIgnoreCase ) ).ToList();
        if( Query.Length > 0 ) {
            foreach( var mod in shown ) Row( mod, mod.Sort );
            return;
        }
        Branch( shown, "" );
    }

    private void Branch( List<PenumbraLibrary.Mod> mods, string prefix ) {
        var here = mods.Where( m => m.Sort.Length > prefix.Length && m.Sort.IndexOf( '/', prefix.Length ) < 0 ).ToList();
        foreach( var folder in mods.Where( m => m.Sort.IndexOf( '/', prefix.Length ) > 0 ).Select( m => m.Sort[prefix.Length..m.Sort.IndexOf( '/', prefix.Length )] ).Distinct() ) {
            if( !ImGui.TreeNodeEx( $"{folder}##{prefix}{folder}" ) ) continue;
            Branch( mods.Where( m => m.Sort.StartsWith( prefix + folder + "/" ) ).ToList(), prefix + folder + "/" );
            ImGui.TreePop();
        }
        foreach( var mod in here ) Row( mod, mod.Sort[prefix.Length..] );
    }

    private void Row( PenumbraLibrary.Mod mod, string label ) {
        if( ImGui.Selectable( $"{label}##{mod.Folder}", mod == Chosen ) ) Chosen = mod;
        if( ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked( ImGuiMouseButton.Left ) ) openMod( mod.Folder );
        if( mod.Author.Length > 0 && ImGui.IsItemHovered() ) Gui.SetTooltip( $"{mod.Name}\n{mod.Author}  {mod.Version}" );
    }

    private void DrawCreate() {
        ImGui.Separator();
        ImGui.SetNextItemWidth( 260 * ImGuiHelpers.GlobalScale );
        Gui.InputTextWithHint( "##name", "模组名¦Mod name", ref NewName, 128 );
        ImGui.SameLine();
        ImGui.SetNextItemWidth( 160 * ImGuiHelpers.GlobalScale );
        Gui.InputTextWithHint( "##author", "作者¦Author", ref NewAuthor, 64 );
        ImGui.SetNextItemWidth( -1 );
        Gui.InputTextWithHint( "##desc", "说明（可不填）¦Description (optional)", ref NewDescription, 512 );
        if( Gui.Button( "创建¦Create" ) ) {
            try {
                var folder = PenumbraLibrary.Create( NewName, NewAuthor, NewDescription );
                Reload();
                Chosen = Mods.FirstOrDefault( m => m.Folder == folder );
                (Creating, NewName, NewDescription) = (false, "", "");
                Status = Gui.T( PenumbraLibrary.TellPenumbra( folder ) ? "已创建，Penumbra 已经载入它。可以把改过的文件放进去¦Made, and Penumbra has loaded it. Put the edited files in" : "已创建。可以把改过的文件放进去，然后在 Penumbra 里“重新加载模组”¦Made. Put the edited files in, then press Reload mods in Penumbra" );
            }
            catch( Exception e ) { Status = e.Message; }
        }
        ImGui.Separator();
    }

    private void DrawDetail() {
        if( Chosen is not { } mod ) {
            Gui.TextWrapped( "选一个模组。双击打开它来浏览和编辑里面的文件¦Choose a mod. Double click opens it to browse and edit its files" );
            return;
        }
        Gui.SeparatorText( mod.Name );
        if( mod.Author.Length > 0 ) Gui.TextUnformatted( $"{Gui.T( "作者¦Author" )}: {mod.Author}" );
        if( mod.Version.Length > 0 ) Gui.TextUnformatted( $"{Gui.T( "版本¦Version" )}: {mod.Version}" );
        Gui.TextDisabled( mod.Sort );
        Gui.TextDisabled( mod.Folder );
        if( mod.Description.Length > 0 ) {
            ImGui.Spacing();
            Gui.TextWrapped( mod.Description.Length > 600 ? mod.Description[..600] + "…" : mod.Description );
        }
        ImGui.Spacing();
        if( Gui.Button( "打开（浏览文件）¦Open (browse files)" ) ) openMod( mod.Folder );
        ImGui.SameLine();
        if( Gui.Button( "在资源管理器中显示¦Show in Explorer" ) ) Process.Start( new ProcessStartInfo( "explorer.exe", $"\"{mod.Folder}\"" ) { UseShellExecute = true } );
        if( Gui.Button( "把改过的文件放进这个模组¦Put the edited files in this mod" ) ) {
            try {
                var files = changed();
                if( files.Count == 0 ) Status = Gui.T( "没有改过的文件¦No file was changed" );
                else {
                    var count = PenumbraLibrary.AddFiles( mod.Folder, files );
                    Status = $"{count} {Gui.T( PenumbraLibrary.TellPenumbra( mod.Folder ) ? "个文件已写入，Penumbra 已重新载入这个模组¦files written, and Penumbra has reloaded the mod" : "个文件已写入。Penumbra 没有响应，到 Penumbra 里“重新加载模组”后生效¦files written. Penumbra did not answer: reload the mod in Penumbra to see them" )}";
                }
            }
            catch( Exception e ) { Status = e.Message; }
        }
        if( ImGui.IsItemHovered() ) Gui.SetTooltip( "写到这个模组的默认选项里，同一游戏路径的旧文件会被替换¦Into the mod's default option; a file it had for the same game path is replaced" );
    }
}
