using System.Numerics;
using System.Text.Json.Nodes;
using Dalamud.Interface;
using Hexa.NET.ImGui;
using VfxEditor.Standalone.Core;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.App;

/// <summary>
/// What the character in the game is made of right now, read through the VFX Studio plugin and Penumbra: every model,
/// material, texture, skeleton and effect, whether a mod replaces it, and the animations playing. A click opens one in
/// its editor (the mod's file when a mod replaces it).
/// </summary>
internal sealed class GameCharacterWindow( Action<string> openGame, Action<string, string> openModFile ) {
    public const string Title = "游戏里的角色¦Character in the game###GameCharacter";
    public bool IsOpen;

    private sealed record File( string Type, string Name, string GamePath, string Actual, int Depth ) {
        public bool Modded => Path.IsPathRooted( Actual ) && System.IO.File.Exists( Actual );
        public string Shown => GamePath.Length > 0 ? GamePath : Actual;
    }
    private sealed record Thing( string Name, List<File> Files );

    private List<Thing> Things = [];
    private List<(uint Id, string Key)> Playing = [];
    private List<(string Path, double Ago)> Recent = [];
    private string Error = "", Query = "", Kind = "";
    private bool OnlyModded, Auto;
    private Task? Busy;
    private double ReadAt = -10;

    private static float S => ImGuiHelpers.GlobalScale;

    private static readonly (string Ext, string Label)[] Kinds = [("", "全部¦All"), ("mdl", "模型¦Models"), ("mtrl", "材质¦Materials"), ("tex", "贴图¦Textures"),
        ("sklb", "骨架¦Skeletons"), ("pap", "动作¦Animations"), ("avfx", "特效¦Effects"), ("phyb", "物理¦Physics")];

    public void Open() {
        IsOpen = true;
        Read();
        Gui.ToFront( Title );
    }

    private void Read() {
        if( Busy is { IsCompleted: false } ) return;
        ReadAt = ImGui.GetTime();
        Busy = Task.Run( () => {
            try {
                var reply = GameBridge.Character();
                if( reply["ok"]?.GetValue<bool>() != true ) { Error = reply["error"]?.ToString() ?? "?"; return; }
                var things = new List<Thing>();
                foreach( var o in reply["objects"]?.AsArray() ?? [] ) {
                    var files = ( o?["files"]?.AsArray() ?? [] ).Select( f => new File( S2( f, "type" ), S2( f, "name" ), S2( f, "gamePath" ), S2( f, "actualPath" ), f?["depth"]?.GetValue<int>() ?? 0 ) ).ToList();
                    things.Add( new Thing( S2( o, "name" ), files ) );
                }
                Things = things;
                Playing = [.. ( reply["playing"]?.AsArray() ?? [] ).Select( p => (p?["id"]?.GetValue<uint>() ?? 0, S2( p, "key" )) )];
                Recent = [.. ( reply["recentAnimations"]?.AsArray() ?? [] ).Select( r => (S2( r, "path" ), r?["secondsAgo"]?.GetValue<double>() ?? 0) )];
                Error = things.Count == 0 ? Gui.T( "游戏里没有角色：请先登录进入游戏¦No character in the game: log in first" ) : "";
            }
            catch( Exception e ) { Error = e.Message; }
        } );
    }

    private static string S2( JsonNode? node, string key ) => node?[key]?.ToString() ?? "";

    public void Draw() {
        if( !IsOpen ) return;
        if( Auto && ImGui.GetTime() - ReadAt > 3 ) Read();
        ImGui.SetNextWindowSize( new Vector2( 820, 640 ) * S, ImGuiCond.FirstUseEver );
        if( Gui.Begin( Title, ref IsOpen ) ) Body();
        ImGui.End();
    }

    private void Body() {
        Modern.Card( "##head", () => {
            Modern.Title( "游戏里的角色¦Character in the game", 1.3f );
            Gui.TextDisabled( "通过 VFX Studio 游戏插件和 Penumbra 读取：角色现在用到的每个文件，和正在播放的动作¦Read through the VFX Studio plugin and Penumbra: every file the character uses now, and what it plays" );
            ImGui.Spacing();
            var busy = Busy is { IsCompleted: false };
            if( Modern.Primary( busy ? FontAwesomeIcon.Spinner : FontAwesomeIcon.Sync, busy ? "读取中…¦Reading…" : "读取角色¦Read the character", Modern.Blue, !busy ) ) Read();
            ImGui.SameLine();
            Gui.Checkbox( "每 3 秒自动刷新¦Refresh every 3 s", ref Auto );
            if( Things.Count > 0 ) {
                ImGui.SameLine();
                var all = Things.Sum( t => t.Files.Count );
                var modded = Things.Sum( t => t.Files.Count( f => f.Modded ) );
                Modern.Chip( $"{all} 个文件¦{all} files", Modern.Grey, FontAwesomeIcon.File );
                ImGui.SameLine();
                Modern.Chip( $"{modded} 个被模组替换¦{modded} from mods", Modern.Purple, FontAwesomeIcon.PuzzlePiece );
            }
        } );
        ImGui.Spacing();
        if( Error.Length > 0 ) {
            Modern.Card( "##error", () => {
                Modern.Hint( FontAwesomeIcon.ExclamationTriangle, Error, Modern.Amber );
                Modern.Hint( FontAwesomeIcon.InfoCircle, "需要游戏在运行、已登录角色，并装好 VFX Studio 游戏插件和 Penumbra¦Needs the game running and logged in, with the VFX Studio plugin and Penumbra" );
            }, 0, Modern.Amber );
            ImGui.Spacing();
        }
        if( Playing.Count > 0 || Recent.Count > 0 ) {
            Modern.Card( "##playing", () => {
                Gui.TextUnformatted( $"{FontAwesomeIcon.Running.ToIconString()}  " + Gui.T( "正在播放¦Playing now" ) );
                foreach( var (id, key) in Playing ) {
                    Modern.Chip( $"#{id}", Modern.Blue );
                    ImGui.SameLine();
                    ImGui.TextUnformatted( key.Length > 0 ? key : Gui.T( "（没有名字）¦(no name)" ) );
                    if( key.Length > 0 && !key.Contains( '[' ) && Dalamud.DataManager.FileExists( $"chara/action/{key}.tmb" ) ) {
                        ImGui.SameLine();
                        if( Modern.Icon( FontAwesomeIcon.Edit, "打开它的技能时间轴（.tmb）¦Open its skill timeline (.tmb)", $"tmb{id}" ) ) openGame( $"chara/action/{key}.tmb" );
                    }
                }
                if( Recent.Count > 0 ) {
                    Gui.TextDisabled( "最近读取的动作文件（点一下打开）¦Animation files read lately (click to open)" );
                    foreach( var (path, ago) in Recent.Take( 8 ) ) {
                        var (icon, colour) = Modern.Kind( path );
                        ImGui.TextColored( colour, icon.ToIconString() );
                        ImGui.SameLine();
                        if( ImGui.Selectable( $"{path}##r{path}" ) ) openGame( path );
                        ImGui.SameLine( ImGui.GetContentRegionAvail().X + ImGui.GetCursorPosX() - 80 * S );
                        Gui.TextDisabled( $"{ago:0} 秒前¦{ago:0} s ago" );
                    }
                }
            } );
            ImGui.Spacing();
        }
        if( Things.Count == 0 ) return;

        foreach( var (ext, label) in Kinds ) {
            var count = Things.Sum( t => t.Files.Count( f => ext.Length == 0 || f.Shown.EndsWith( "." + ext, StringComparison.OrdinalIgnoreCase ) ) );
            if( ext.Length > 0 && count == 0 ) continue;
            var on = Kind == ext;
            if( on ) ImGui.PushStyleColor( ImGuiCol.Button, Modern.Blue );
            ImGui.PushStyleVar( ImGuiStyleVar.FrameRounding, 12 * S );
            if( ImGui.Button( $"{Gui.T( label )} {count}##k{ext}" ) ) Kind = ext;
            ImGui.PopStyleVar();
            if( on ) ImGui.PopStyleColor();
            ImGui.SameLine();
        }
        Gui.Checkbox( "只看模组替换的¦Only from mods", ref OnlyModded );
        ImGui.SetNextItemWidth( -1 );
        Gui.InputTextWithHint( "##q", $"{FontAwesomeIcon.Search.ToIconString()}  {Gui.T( "搜索文件¦Search files" )}", ref Query, 128 );

        ImGui.BeginChild( "##files" );
        foreach( var thing in Things ) {
            var files = thing.Files.Where( f => ( Kind.Length == 0 || f.Shown.EndsWith( "." + Kind, StringComparison.OrdinalIgnoreCase ) ) && ( !OnlyModded || f.Modded )
                && ( Query.Length == 0 || f.Shown.Contains( Query, StringComparison.OrdinalIgnoreCase ) || f.Name.Contains( Query, StringComparison.OrdinalIgnoreCase ) ) ).ToList();
            if( files.Count == 0 ) continue;
            if( !ImGui.CollapsingHeader( $"{FontAwesomeIcon.User.ToIconString()}  {thing.Name}   ({files.Count})###{thing.Name}", ImGuiTreeNodeFlags.DefaultOpen ) ) continue;
            foreach( var file in files ) Row( file );
        }
        ImGui.EndChild();
    }

    private void Row( File file ) {
        var (icon, colour) = Modern.Kind( file.Shown );
        ImGui.PushID( file.GamePath + file.Actual );
        var at = ImGui.GetCursorScreenPos();
        var height = ImGui.GetFrameHeight();
        var width = ImGui.GetContentRegionAvail().X;
        if( ImGui.InvisibleButton( "##row", new Vector2( width, height ) ) ) Open( file );
        var hovered = ImGui.IsItemHovered();
        var tip = $"{file.GamePath}\n{file.Actual}\n\n{Gui.T( file.Modded ? "由模组提供：打开模组文件的副本，改好后在模组库里写回¦From a mod: opens a copy; write it back from the mod browser" : "游戏原文件¦The game's own file" )}";
        if( hovered && TexThumbs.IsTexture( file.Shown ) ) TexThumbs.Tooltip( file.Modded ? file.Actual : file.GamePath, tip );
        else if( hovered ) Gui.SetTooltip( tip );
        if( ImGui.BeginPopupContextItem( "##rowmenu" ) ) {
            if( file.Shown.EndsWith( ".mdl", StringComparison.OrdinalIgnoreCase ) && Gui.Selectable( "放进预览画面¦Put it in the preview" ) ) {
                try { VfxEditor.Standalone.Preview.SceneProps.Add( file.Modded ? file.Actual : file.GamePath ).Name = Path.GetFileName( file.Shown ); Error = ""; }
                catch( Exception e ) { Error = e.Message; }
            }
            if( Gui.Selectable( "打开¦Open" ) ) Open( file );
            ImGui.EndPopup();
        }
        var draw = ImGui.GetWindowDrawList();
        if( hovered ) draw.AddRectFilled( at, at + new Vector2( width, height ), ImGui.GetColorU32( new Vector4( 1, 1, 1, 0.06f ) ), 4 * S );
        var y = at.Y + ( height - ImGui.GetTextLineHeight() ) / 2;
        var x = at.X + 6 * S + Math.Min( file.Depth, 4 ) * 14 * S;
        draw.AddText( new Vector2( x, y ), ImGui.GetColorU32( colour ), icon.ToIconString() );
        var name = Path.GetFileName( file.Shown );
        draw.AddText( new Vector2( x + 24 * S, y ), ImGui.GetColorU32( new Vector4( 0.92f, 0.93f, 0.95f, 1 ) ), name );
        var after = x + 34 * S + ImGui.CalcTextSize( name ).X;
        if( file.Modded ) {
            var tag = Gui.T( "模组¦Mod" );
            var size = ImGui.CalcTextSize( tag ) + new Vector2( 12, 2 ) * S;
            draw.AddRectFilled( new Vector2( after, y - 1 * S ), new Vector2( after, y - 1 * S ) + size, ImGui.GetColorU32( Modern.Purple with { W = 0.35f } ), size.Y / 2 );
            draw.AddText( new Vector2( after + 6 * S, y ), ImGui.GetColorU32( new Vector4( 1, 1, 1, 1 ) ), tag );
            after += size.X + 8 * S;
        }
        var folder = Path.GetDirectoryName( file.Shown )?.Replace( '\\', '/' ) ?? "";
        draw.AddText( new Vector2( after, y ), ImGui.GetColorU32( ImGuiCol.TextDisabled ), file.Name.Length > 0 ? $"{file.Name}  ·  {folder}" : folder );
        ImGui.PopID();
    }

    private void Open( File file ) {
        if( file.Modded ) {
            // A copy: the mod's own file changes only when written back through the mod browser.
            try {
                var copy = Path.Combine( VfxEditor.Standalone.Core.StudioPaths.GameTempDir, file.GamePath.Replace( '/', Path.DirectorySeparatorChar ) );
                Directory.CreateDirectory( Path.GetDirectoryName( copy )! );
                System.IO.File.Copy( file.Actual, copy, true );
                openModFile( copy, file.GamePath );
            }
            catch( Exception e ) { Error = e.Message; }
        }
        else if( file.GamePath.Length > 0 ) openGame( file.GamePath );
    }
}
