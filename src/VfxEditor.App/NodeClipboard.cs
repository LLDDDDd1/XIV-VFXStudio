using System.Runtime.InteropServices;
using Hexa.NET.ImGui;
using VfxEditor.AvfxFormat;
using VfxEditor.Standalone.Core;

namespace VfxEditor.App;

/// <summary>
/// Copied nodes, with everything they need. They are on the system's clipboard too, so that another window of the program
/// can paste them.
/// </summary>
internal static class NodeClipboard {
    [DllImport( "user32.dll" )]
    private static extern uint GetClipboardSequenceNumber();

    /// <summary>A self-test must not touch what the user has copied.</summary>
    public static bool Private;

    private static NodeClip? Clip;
    private static uint Seen;

    /// <summary>What can be pasted: the last copied here, or in another window since.</summary>
    public static NodeClip? Current {
        get {
            if( Private ) return Clip;
            var now = GetClipboardSequenceNumber();
            if( now == Seen ) return Clip;
            Seen = now;
            // Something else copied in between does not take away what was copied here
            if( ImGui.GetClipboardTextS() is { } text && NodeClip.IsClip( text ) && NodeClip.FromText( text ) is { } clip ) Clip = clip;
            return Clip;
        }
    }

    public static bool Copy( EffectSelection from ) {
        if( from.File is not { } file || from.Nodes.Count == 0 ) return false;
        try { Clip = NodeClip.Take( file, from.Nodes, NameOf( file ) ); }
        catch( Exception e ) { Tell( from, $"没能复制：{e.Message}¦Could not copy: {e.Message}", true ); return false; }
        if( Clip == null ) { Tell( from, "这里没有能复制的内容¦There is nothing to copy here", true ); return false; }
        if( !Private ) { ImGui.SetClipboardText( Clip.ToText() ); Seen = GetClipboardSequenceNumber(); }
        Tell( from, $"已复制 {Zh( Clip )}（连同用到的贴图等），Ctrl+V 粘贴到任意特效¦Copied {En( Clip )} with all they use; Ctrl+V pastes into any effect" );
        return true;
    }

    public static void Cut( EffectSelection from ) { if( Copy( from ) ) from.Delete(); }

    /// <summary>Pastes on the chosen node: under it, or beside it. With none chosen it plays as where it was copied.</summary>
    public static bool Paste( EffectSelection into ) => Current is { } clip && Put( clip, into, into.Active );

    /// <summary>Copies from one open effect straight into another.</summary>
    public static bool Send( EffectSelection from, EffectSelection to, AvfxNode? onto = null ) {
        if( from.File is not { } file || from.Nodes.Count == 0 || to.File == null ) return false;
        try { return NodeClip.Take( file, from.Nodes, NameOf( file ) ) is { } clip && Put( clip, to, onto ); }
        catch( Exception e ) { Tell( to, $"没能复制：{e.Message}¦Could not copy: {e.Message}", true ); return false; }
    }

    private static bool Put( NodeClip clip, EffectSelection into, AvfxNode? onto ) {
        if( into.File is not { } file ) return false;
        NodeClip.Pasted made;
        try { made = clip.Paste( file, onto ); }
        catch( Exception e ) { Tell( into, $"没能粘贴：{e.Message}¦Could not paste: {e.Message}", true ); return false; }
        into.Set( made.Nodes );
        into.Clicks++;
        into.Touch();
        List<string> zh = [$"已粘贴 {Zh( clip )} 到 {NameOf( file )}"], en = [$"Pasted {En( clip )} into {NameOf( file )}"];
        void Also( bool when, string chinese, string english ) { if( when ) { zh.Add( chinese ); en.Add( english ); } }
        Also( made.Brought > 0, $"带来 {made.Brought} 个贴图 / 模型 / 绑定点", $"{made.Brought} textures, models or binders came along" );
        Also( made.Shared > 0, $"{made.Shared} 个这里已有，直接共用", $"{made.Shared} were here already and are shared" );
        Also( made.Renamed > 0, $"{made.Renamed} 张自制贴图与这里的重名，已换路径", $"{made.Renamed} pictures got another path, as theirs was taken" );
        Also( made.Loose > 0, $"{made.Loose} 个还没有东西播放它，拖到发射器或时间轴下面即可", $"{made.Loose} are not played by anything yet: drag them under an emitter or timeline" );
        var text = $"{string.Join( "；", zh )}¦{string.Join( "; ", en )}";
        if( Gui.Modern ) Toasts.Edited( text, file.Command ); else into.Say( text );
        return true;
    }

    private static string Zh( NodeClip clip ) => clip.Summary().Split( '¦' )[0];
    private static string En( NodeClip clip ) => clip.Summary().Split( '¦' )[1];

    private static void Tell( EffectSelection where, string text, bool problem = false ) { if( Gui.Modern ) Toasts.Show( text, problem ); else where.Say( text ); }

    /// <summary>What an open effect is called: its file's name.</summary>
    public static string NameOf( AvfxFile file ) {
        var doc = Plugin.AvfxManager?.Managers.SelectMany( m => m.Documents ).FirstOrDefault( d => d.File == file );
        var source = doc?.AutomationSummary()["source"]?.ToString() ?? "";
        var name = Path.GetFileName( source.Replace( '\\', '/' ) );
        return name.Length > 0 && name != "default_vfx.avfx" ? name : doc?.DisplayName is { Length: > 0 } given && !given.StartsWith( '[' ) ? given : Gui.T( "新特效¦new effect" );
    }
}
