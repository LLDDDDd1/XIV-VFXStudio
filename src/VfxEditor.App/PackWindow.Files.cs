using System.Numerics;
using Dalamud.Interface;
using Hexa.NET.ImGui;
using VfxEditor.Standalone.Core;

namespace VfxEditor.App;

// The files of an option: each line says which of the game's files is replaced, and with which file
internal sealed partial class PackWindow {
    private string FileKind = "", FileWords = "";
    private (ModPack.PackFile? Row, string Text) Typing;

    private static readonly (string Id, string Name, string[] Ends)[] FileKinds = [
        ("mdl", "模型¦Models", [".mdl"]), ("mtrl", "材质¦Materials", [".mtrl"]), ("tex", "贴图¦Textures", [".tex", ".atex"]), ("avfx", "特效¦Effects", [".avfx"]), ("other", "其他¦Others", []),
    ];

    private static string KindOf( ModPack.PackFile file ) {
        var end = Path.GetExtension( file.GamePath.Length > 0 ? file.GamePath : file.Stored ).ToLowerInvariant();
        return FileKinds.FirstOrDefault( k => k.Ends.Contains( end ), FileKinds[^1] ).Id;
    }

    private static string Bare( string text ) => text.Trim().Trim( '"' );

    /// <summary>Another file in a line's place. A line without a game path takes the one its name tells.</summary>
    private void Swap( ModPack.PackFile row, string file, ModPack.Group? kept = null, int only = -1 ) {
        try {
            var path = row.GamePath.Length > 0 ? row.GamePath : Named( file, null );
            var (has, wants) = (Path.GetExtension( file ).ToLowerInvariant(), Path.GetExtension( path ).ToLowerInvariant());
            if( path.Length > 0 && has != wants && !( TexImport.IsGame( path ) && ( TexImport.Is( file ) || TexImport.IsGame( file ) ) ) ) throw new InvalidDataException( $"类型对不上：要替换的是 {wants}，选的是 {has}¦The kinds differ: a {wants} is replaced, the file is a {has}" );
            var stored = Stored( file, path );
            Change( () => {
                if( kept != null ) ModPack.Replace( kept, row.GamePath, row.Stored, stored, only );
                else (row.GamePath, row.Stored, row.FromMod, row.From) = (path, stored, false, file);
            } );
            Say( $"已换成 {Path.GetFileName( file )}¦Now {Path.GetFileName( file )}" );
        }
        catch( Exception e ) { Say( e.Message, true ); }
    }

    private void Files( ModPack.Option option ) {
        if( option.Files.Count == 0 ) {
            Modern.Card( "##none", () => Modern.Hint( FontAwesomeIcon.Download, Pack.GroupOf( option ) == null ? "还没有文件。用上面的按钮加入，或把文件、文件夹直接拖进来。¦No files yet. Use the buttons above, or drop files and folders here." : "还没有文件。改好特效后这里会出现“放进”按钮，也可以把文件、文件夹直接拖进来；留空就是“原版”。¦No files yet. Use the buttons above, or drop files and folders here; empty means the original." ) );
            return;
        }
        var shown = Filtered( option.Files );
        var bad = All.Where( p => p.Where == option.Id && p.Path.Length > 0 ).GroupBy( p => p.Path ).ToDictionary( g => g.Key, g => g.Any( p => p.Error ) );
        ModPack.PackFile? gone = null;
        FileList( shown.Count, shown.Count == option.Files.Count, i => {
            var file = shown[i];
            ImGui.PushID( file.GetHashCode() );
            if( Line( option, null, file, "", ( file.GamePath.Length == 0 ) != ( file.Stored.Length == 0 ) || bad.GetValueOrDefault( file.GamePath ) ) ) gone = file;
            ImGui.PopID();
        } );
        if( gone == null ) return;
        if( gone.GamePath.Length == 0 && gone.Stored.Length == 0 ) Change( () => option.Files.Remove( gone ) );
        else Remove( Path.GetFileName( gone.GamePath.Length > 0 ? gone.GamePath : gone.From ), () => option.Files.Remove( gone ) );
    }

    /// <summary>A kept group's files: the same lines, but what they replace and when stays as it is.</summary>
    private void KeptPage( ModPack.Group group ) {
        var all = ModPack.FilesOf( group ).Select( ( f, i ) => (f.When, Index: i, File: new ModPack.PackFile { GamePath = f.Path, Stored = f.Stored, FromMod = true }) ).ToList();
        if( all.Count == 0 ) {
            Modern.Hint( FontAwesomeIcon.InfoCircle, group.Type == "Imc" ? "它只切换模型上各个部件的显示，没有自己的文件。打开包里的模型时，部件名就来自这里。¦It only shows and hides parts of a model and has no files. The names of the parts, when a model of the pack is open, are from here." : "它没有自己的文件。¦It has no files." );
            foreach( var name in ( group.Kept!["Options"] as Newtonsoft.Json.Linq.JArray ?? [] ).Select( o => o["Name"]?.ToString() ).Where( n => !string.IsNullOrEmpty( n ) ) ) ImGui.BulletText( name!.Replace( "%", "%%" ) );
            return;
        }
        var files = Filtered( [.. all.Select( a => a.File )] );
        var shown = all.Where( a => files.Contains( a.File ) ).ToList();
        FileList( shown.Count, shown.Count == all.Count, i => {
            ImGui.PushID( i );
            Line( null, group, shown[i].File, shown[i].When, false, shown[i].Index );
            ImGui.PopID();
        } );
    }

    /// <summary>Buttons for the kinds there are, and a search, once there are too many files to look through.</summary>
    private List<ModPack.PackFile> Filtered( List<ModPack.PackFile> files ) {
        var counts = files.CountBy( KindOf ).ToDictionary();
        ImGui.AlignTextToFramePadding();
        Gui.TextUnformatted( $"替换的文件（{files.Count}）¦Files replaced ({files.Count})" );
        if( files.Count <= 6 ) return files;
        if( FileKind.Length > 0 && !counts.ContainsKey( FileKind ) ) FileKind = "";
        void Kind( string id, string name, Vector4 colour ) {
            Modern.Flow( name, true );
            ImGui.PushStyleColor( ImGuiCol.Button, FileKind == id ? Modern.Blue : new Vector4( 1, 1, 1, 0.08f ) );
            if( ImGui.Button( $"{Gui.T( name )}##kind{id}" ) ) FileKind = id;
            ImGui.PopStyleColor();
        }
        if( counts.Count > 1 ) {
            Kind( "", "全部¦All", Modern.Blue );
            foreach( var (id, name, _) in FileKinds.Where( k => counts.ContainsKey( k.Id ) ) ) Kind( id, $"{name.Split( '¦' )[0]} {counts[id]}¦{name.Split( '¦' )[1]} {counts[id]}", Modern.Blue );
        }
        Modern.Flow( 180 * S );
        ImGui.SetNextItemWidth( MathF.Min( 260 * S, ImGui.GetContentRegionAvail().X ) );
        Gui.InputTextWithHint( "##filewords", "按路径筛选¦Filter by path", ref FileWords, 64 );
        var words = FileWords.Trim().ToLowerInvariant().Split( ' ', StringSplitOptions.RemoveEmptyEntries );
        return [.. files.Where( f => ( FileKind.Length == 0 || KindOf( f ) == FileKind ) && words.All( w => f.GamePath.Contains( w ) || f.From.Contains( w, StringComparison.OrdinalIgnoreCase ) ) )];
    }

    private static float LineTall => ImGui.GetFrameHeight() * 2 + 3 * S;

    private void FileList( int count, bool all, Action<int> line ) {
        if( count == 0 ) { Modern.Hint( FontAwesomeIcon.InfoCircle, "没有符合的文件¦No file matches" ); return; }
        var each = LineTall + 16 * S + ImGui.GetStyle().ItemSpacing.Y;
        var tall = MathF.Min( each * count + 2 * S, MathF.Max( each * 2.5f, ImGui.GetContentRegionAvail().Y - 70 * S ) );
        if( ImGui.BeginChild( "##files", new Vector2( 0, tall ) ) ) for( var i = 0; i < count; i++ ) {
            // Long lists: what is out of sight only keeps its place, unless it is being typed in
            var at = ImGui.GetCursorScreenPos();
            if( count > 30 && !ImGui.IsRectVisible( at, at + new Vector2( 10, each ) ) && !ImGui.IsAnyItemActive() ) { ImGui.Dummy( new Vector2( 1, each - ImGui.GetStyle().ItemSpacing.Y ) ); continue; }
            line( i );
        }
        ImGui.EndChild();
    }

    /// <summary>One file: above which of the game's it replaces, below with what. True when it is to go.</summary>
    private bool Line( ModPack.Option? option, ModPack.Group? kept, ModPack.PackFile file, string when, bool failed, int only = -1 ) {
        var gone = false;
        var gap = 4 * S;
        var pad = 8 * S;
        var top = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled( top, top + new Vector2( width, LineTall + pad * 2 ), ImGui.GetColorU32( Gui.AeCardBg ), 6 * S );
        var fresh = file.GamePath.Length == 0 && file.Stored.Length == 0; // just added: to be filled in, not wrong
        if( failed || fresh ) draw.AddRect( top, top + new Vector2( width, LineTall + pad * 2 ), ImGui.GetColorU32( ( fresh ? Modern.Blue : Modern.Red ) with { W = 0.7f } ), 6 * S );
        ImGui.SetCursorScreenPos( top + new Vector2( pad, pad ) );

        var (icon, colour) = Modern.Kind( file.GamePath.Length > 0 ? file.GamePath : file.Stored );
        var slot = SlotFx.Is( file.GamePath );
        if( slot ) (icon, colour) = (FontAwesomeIcon.Star, Modern.Orchid);
        if( fresh ) (icon, colour) = (FontAwesomeIcon.ArrowRight, Modern.Blue);
        else if( failed ) (icon, colour) = (FontAwesomeIcon.ExclamationTriangle, Modern.Red);
        ImGui.PushStyleColor( ImGuiCol.Text, colour );
        ImGui.PushStyleColor( ImGuiCol.Button, Vector4.Zero );
        ImGui.Button( $"{icon.ToIconString()}##drag", new Vector2( 30 * S, LineTall ) );
        ImGui.PopStyleColor( 2 );
        if( option != null ) {
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( "拖到左边别的选项上，就移过去¦Drag it onto another option on the left to move it there" );
            if( ImGui.BeginDragDropSource() ) { Drag( file ); ImGui.TextUnformatted( Path.GetFileName( file.GamePath ) ); ImGui.EndDragDropSource(); }
        }

        var names = MathF.Max( Gui.CalcTextSize( "游戏文件¦Game file" ).X, Gui.CalcTextSize( "替换为¦Replaced by" ).X ) + 10 * S;
        var left = top.X + pad + 30 * S + gap;
        var field = left + names;
        // Beside both lines, as far right as they go: edit and remove above, size and save below
        var side = EditWidth + gap + IconWidth;
        var end = top.X + width - pad;
        var sideAt = end - side;
        var choose = Gui.CalcTextSize( "选择…¦Choose…" ).X + ImGui.GetStyle().FramePadding.X * 2;
        var room = sideAt - 10 * S - field - gap - choose;
        var y1 = top.Y + pad;
        var y2 = y1 + ImGui.GetFrameHeight() + 3 * S;

        void Name( float y, string text ) {
            ImGui.SetCursorScreenPos( new Vector2( left, y ) );
            ImGui.AlignTextToFramePadding();
            Gui.TextDisabled( text );
        }

        // ----- Which of the game's -----
        Name( y1, "游戏文件¦Game file" );
        ImGui.SetCursorScreenPos( new Vector2( field, y1 ) );
        var wide = kept == null ? room : when.Length == 0 ? room + gap + choose : ( room + gap + choose ) * 0.62f;
        ImGui.SetNextItemWidth( wide );
        ImGui.PushStyleColor( ImGuiCol.FrameBg, file.GamePath.Length == 0 && !fresh ? new Vector4( 0.5f, 0.15f, 0.15f, 0.5f ) : new Vector4( 0, 0, 0, 0.25f ) );
        if( Gui.InputTextWithHint( "##path", "要替换游戏里的哪个文件，例如 chara/equipment/…/xxx.mdl¦Which of the game's files, e.g. chara/equipment/…/xxx.mdl", ref file.GamePath, 256, slot || kept != null ? ImGuiInputTextFlags.ReadOnly : 0 ) ) Dirty = true;
        ImGui.PopStyleColor();
        if( ImGui.IsItemDeactivatedAfterEdit() ) SetPath( file, file.GamePath );
        if( ImGui.IsItemHovered() && !ImGui.IsItemActive() && ( when.Length > 0 || ImGui.CalcTextSize( file.GamePath ).X > ImGui.GetItemRectSize().X - 8 * S ) ) ImGui.SetTooltip( when.Length > 0 ? $"{file.GamePath}\n{Gui.T( "选中时生效：¦Counts with: " )}{when}" : file.GamePath );
        if( kept != null && when.Length > 0 ) {
            ImGui.SetCursorScreenPos( new Vector2( field + wide + 10 * S, y1 ) );
            ImGui.AlignTextToFramePadding();
            ImGui.PushStyleColor( ImGuiCol.Text, Modern.Amber );
            ImGui.TextUnformatted( Standalone.Editor.Pages.Fit( $"{Gui.T( "选中时：¦With: " )}{when}", sideAt - 20 * S - field - wide ) );
            ImGui.PopStyleColor();
        }
        if( kept == null ) {
            ImGui.SetCursorScreenPos( new Vector2( sideAt - 10 * S - choose, y1 ) );
            ImGui.BeginDisabled( slot );
            if( ImGui.Button( $"{Gui.T( "查找…¦Find…" )}##find", new Vector2( choose, 0 ) ) ) { StartFind( file ); ImGui.OpenPopup( "##game" ); }
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( "按装备、武器、宠物的名字，或按路径找游戏里的文件¦Look for the game's file by the name of gear, a weapon or a minion, or by path" );
            ImGui.EndDisabled();
            FindPopup( file );
        }

        // ----- With what -----
        var origin = Pack.OriginOf( file.Stored );
        var mine = file.From.Length > 0;
        var there = mine && File.Exists( file.From );
        Name( y2, "替换为¦Replaced by" );
        ImGui.SetCursorScreenPos( new Vector2( field, y2 ) );
        var again = there && kept == null ? IconWidth + gap : 0;
        ImGui.SetNextItemWidth( room - again );
        var text = mine ? file.From : file.Stored.Length == 0 ? "" : origin.Length > 0 ? $"{Gui.T( "包内：¦In the mod: " )}{origin}" : Gui.T( "在编辑器里改过的版本¦The version changed in the editor" );
        ImGui.PushStyleColor( ImGuiCol.FrameBg, file.Stored.Length == 0 && !fresh ? new Vector4( 0.5f, 0.15f, 0.15f, 0.5f ) : new Vector4( 0, 0, 0, 0.25f ) );
        ImGui.PushStyleColor( ImGuiCol.Text, mine ? ImGui.GetStyle().Colors[( int )ImGuiCol.Text] : new Vector4( 0.62f, 0.72f, 0.84f, 1 ) );
        if( Gui.InputTextWithHint( "##from", "用你的哪个文件：点“选择…”，或把文件拖到这一行¦Which of your files: press Choose, or drop it on this line", ref text, 520, mine && kept == null || file.Stored.Length == 0 ? 0 : ImGuiInputTextFlags.ReadOnly ) ) Typing = (file, text);
        ImGui.PopStyleColor( 2 );
        if( ImGui.IsItemHovered() && !ImGui.IsItemActive() && ( mine || origin.Length > 0 ) ) ImGui.SetTooltip( mine && !there ? $"{file.From}\n{Gui.T( "这个文件现在不在了；包里存着加入时的那一份，不受影响¦It is no longer there; the pack has its own copy from when it was added" )}" : text );
        if( ImGui.IsItemDeactivatedAfterEdit() && ReferenceEquals( Typing.Row, file ) ) {
            var path = Bare( Typing.Text );
            Typing = default;
            if( path.Length > 0 && path != file.From ) { if( File.Exists( path ) ) Swap( file, path ); else Say( $"找不到这个文件：{path}¦No such file: {path}", true ); }
        }
        if( again > 0 ) {
            ImGui.SetCursorScreenPos( new Vector2( field + room - IconWidth, y2 ) );
            if( Modern.Icon( FontAwesomeIcon.Sync, "重新读取：在别的软件里改过、重新导出过之后点一下¦Read it again, after it was changed in another program", "again" ) ) Swap( file, file.From );
        }
        ImGui.SetCursorScreenPos( new Vector2( sideAt - 10 * S - choose, y2 ) );
        ImGui.BeginDisabled( slot );
        if( ImGui.Button( $"{Gui.T( "选择…¦Choose…" )}##choose", new Vector2( choose, 0 ) ) && NativeDialogs.OpenFile( owner, "用这个文件替换¦Replace it with", file.GamePath.Length == 0 ? "*.*" : TexImport.IsGame( file.GamePath ) ? TexImport.Patterns : $"*{Path.GetExtension( file.GamePath )}" ) is { } other ) Swap( file, other, kept, only );
        if( ImGui.IsItemHovered() ) Gui.SetTooltip( TexImport.IsGame( file.GamePath ) ? "选电脑上的文件。PNG、DDS 等图片会转成 .tex¦A file on this computer. Pictures such as PNG and DDS become a .tex" : "选电脑上的文件¦A file on this computer" );
        ImGui.EndDisabled();

        // ----- What to do with it -----
        ImGui.SetCursorScreenPos( new Vector2( sideAt, y1 ) );
        ImGui.BeginDisabled( slot || file.Stored.Length == 0 || file.GamePath.Length == 0 || FormatRegistry.Get( file.GamePath ) == null && !HostUi.IsTexture( file.GamePath ) );
        if( ImGui.Button( $"{FontAwesomeIcon.PencilAlt.ToIconString()} {Gui.T( "编辑¦Edit" )}##open", new Vector2( EditWidth, 0 ) ) ) Open( option?.Id ?? kept!.Id, file );
        if( ImGui.IsItemHovered( ImGuiHoveredFlags.AllowWhenDisabled ) ) Gui.SetTooltip( slot ? "SlotFX 成品不能直接改¦Finished SlotFX files are not edited" : "在编辑器里打开并预览。改完回来，点“更新”就放回这里¦Opens it in its editor with a preview. Back here, \"Update\" puts the changes in" );
        ImGui.EndDisabled();
        if( kept == null ) {
            ImGui.SetCursorScreenPos( new Vector2( end - IconWidth, y1 ) );
            if( Modern.Icon( FontAwesomeIcon.TrashAlt, "从选项里移除¦Take out of the option", "remove" ) ) gone = true;
        }
        if( file.Stored.Length > 0 ) {
            ImGui.SetCursorScreenPos( new Vector2( sideAt, y2 ) );
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled( Bytes( ModPack.Size( file.Stored ) ) );
            ImGui.SetCursorScreenPos( new Vector2( end - IconWidth, y2 ) );
            if( Modern.Icon( FontAwesomeIcon.FileExport, "把这个文件另存到电脑上…¦Save this file to the computer…", "save" ) ) SaveOut( file );
        }

        ImGui.SetCursorScreenPos( top );
        ImGui.Dummy( new Vector2( width, LineTall + pad * 2 ) );
        if( kept == null && ImGui.IsMouseHoveringRect( top, top + new Vector2( width, LineTall + pad * 2 ) ) && ImGui.IsWindowHovered( ImGuiHoveredFlags.AllowWhenBlockedByActiveItem ) ) Hovered = file;
        return gone;
    }

    private void SetPath( ModPack.PackFile file, string path ) {
        file.GamePath = ModPack.Game( path );
        // A picture given a texture's path becomes that texture
        if( TexImport.IsGame( file.GamePath ) && TexImport.Is( file.Stored ) && !TexImport.IsGame( file.Stored ) )
            try { file.Stored = Stored( ModPack.PathOf( file.Stored ), file.GamePath ); } catch( Exception e ) { Say( e.Message, true ); }
        Dirty = true;
    }

    private void SaveOut( ModPack.PackFile file ) {
        var name = Path.GetFileName( file.GamePath.Length > 0 ? file.GamePath : file.Stored );
        if( NativeDialogs.SaveFile( owner, "另存为¦Save as", Path.GetExtension( name ).TrimStart( '.' ), name ) is not { } to ) return;
        try { File.Copy( ModPack.PathOf( file.Stored ), to, true ); Say( $"已另存为 {to}¦Saved as {to}" ); }
        catch( Exception e ) { Say( e.Message, true ); }
    }

    // ===== Finding one of the game's files =====

    private bool FindByPath;
    private string FindWords = "", FindFor = "\0", FindEnd = "";
    private List<string> FindHits = [];
    private ModelSwap.Thing? FindThing;
    private Task<List<ModelSwap.Part>>? FindParts;
    private readonly LocalFiles.Search FindSearch = new();

    private void StartFind( ModPack.PackFile file ) {
        var named = file.GamePath.Length > 0 ? file.GamePath : file.Stored;
        FindEnd = TexImport.IsGame( named ) || TexImport.Is( named ) ? named.EndsWith( ".atex" ) ? ".atex" : ".tex" : Path.GetExtension( named );
        (FindThing, FindParts, FindWords, FindFor) = (null, null, "", "\0");
        FindByPath = FindEnd.Length > 0 && FindEnd is not (".mdl" or ".mtrl" or ".tex");
    }

    private void FindPopup( ModPack.PackFile file ) {
        ImGui.SetNextWindowSize( new Vector2( 560, 440 ) * S );
        ImGui.PushStyleVar( ImGuiStyleVar.WindowPadding, new Vector2( 12, 12 ) * S );
        var open = ImGui.BeginPopup( "##game" );
        ImGui.PopStyleVar();
        if( !open ) return;
        void Mode( bool path, string name ) {
            ImGui.PushStyleColor( ImGuiCol.Button, FindByPath == path ? Modern.Blue : new Vector4( 1, 1, 1, 0.08f ) );
            if( Gui.Button( name ) ) FindByPath = path;
            ImGui.PopStyleColor();
        }
        Mode( false, "按装备、武器、宠物的名字¦By name of gear, weapon or minion" );
        ImGui.SameLine();
        Mode( true, "按路径¦By path" );
        if( FindEnd.Length > 0 ) { ImGui.SameLine(); Gui.TextDisabled( $"只列出 {FindEnd}¦Only {FindEnd}" ); }
        ImGui.Spacing();
        string? picked = null;
        if( FindByPath ) {
            if( ImGui.IsWindowAppearing() ) ImGui.SetKeyboardFocusHere();
            ImGui.SetNextItemWidth( -1 );
            Gui.InputTextWithHint( "##findpath", "路径里的几个词，空格隔开，例如 common eff¦Words of the path, e.g. common eff", ref FindWords, 128 );
            if( FindFor != FindWords ) (FindFor, FindHits) = (FindWords, [.. PathIndex.Search( FindWords, FindEnd ).Take( 300 )]);
            if( ImGui.BeginChild( "##hits" ) ) {
                foreach( var path in FindHits ) if( ImGui.Selectable( path ) ) picked = path;
                if( FindHits.Count == 0 ) Modern.Hint( FontAwesomeIcon.InfoCircle, "清单里没有。装备和宠物的文件请按名字找，或者把完整路径粘贴到那一行¦Not in the list. Look for gear and minions by name, or paste the whole path into the line" );
            }
            ImGui.EndChild();
        }
        else if( FindThing == null ) {
            if( FindSearch.Draw( "搜装备、武器、宠物、坐骑的名字¦Name of gear, a weapon, a minion or a mount", ImGui.IsWindowAppearing() ) is { } thing ) (FindThing, FindParts) = (thing, Task.Run( () => ModelSwap.Parts( thing ) ));
        }
        else {
            LocalFiles.Picture( FindThing, 26 * S );
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted( FindThing.Name );
            ImGui.SameLine( 0, 14 * S );
            if( Modern.Secondary( FontAwesomeIcon.ArrowLeft, "换一件¦Another" ) ) FindThing = null;
            else if( FindParts is not { IsCompleted: true } done ) Modern.Hint( FontAwesomeIcon.HourglassHalf, "正在读取它的模型、材质和贴图…¦Reading its models, materials and textures…" );
            else if( !done.IsCompletedSuccessfully ) Modern.Hint( FontAwesomeIcon.ExclamationTriangle, $"读取失败：{done.Exception?.InnerException?.Message}¦Could not be read: {done.Exception?.InnerException?.Message}", Modern.Red );
            else if( ImGui.BeginChild( "##parts" ) ) {
                var parts = done.Result.Where( p => FindEnd.Length == 0 || p.Path.EndsWith( FindEnd ) ).DistinctBy( p => p.Path ).ToList();
                foreach( var part in parts ) {
                    var (icon, colour) = Modern.Kind( part.Path );
                    ImGui.PushStyleColor( ImGuiCol.Text, colour );
                    ImGui.TextUnformatted( icon.ToIconString() );
                    ImGui.PopStyleColor();
                    ImGui.SameLine( 26 * S );
                    if( ImGui.Selectable( $"{part.Name}##{part.Path}" ) ) picked = part.Path;
                    if( ImGui.IsItemHovered() ) ImGui.SetTooltip( part.Path );
                }
                if( parts.Count == 0 ) Modern.Hint( FontAwesomeIcon.InfoCircle, $"它没有 {FindEnd} 文件¦It has no {FindEnd} files" );
                ImGui.EndChild();
            }
            else ImGui.EndChild();
        }
        if( picked != null ) {
            Change( () => SetPath( file, picked ) );
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndPopup();
    }
}
