using Dalamud.Interface;
using Hexa.NET.ImGui;
using System;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;

namespace VfxEditor.Standalone {
    public enum Language { Both, Chinese, English }

    /// <summary>
    /// What the two interfaces share: which one is on, which language labels are in, and the ImGui calls that show text.
    /// Text is written "中文¦English"; a widget keeps its identity whatever language it is shown in.
    /// </summary>
    public static class Gui {
        /// <summary>The docked interface; off = the classic floating windows.</summary>
        public static bool Modern { get; set; }
        public static Language Language { get; set; }
        /// <summary>Shows the original English names for as long as it is set.</summary>
        public static bool Original { get; set; }
        private static Language Now => Original ? Language.English : Language;

        private static int ClipboardFrame = -9;
        /// <summary>Ctrl+C and Ctrl+V belong to the list or curve under the mouse, not to the page.</summary>
        public static bool TakesClipboard {
            get => ImGui.GetFrameCount() - ClipboardFrame <= 1;
            set => ClipboardFrame = value ? ImGui.GetFrameCount() : -9;
        }

        public static bool Chinese => Now == Language.Chinese;

        private static readonly Regex Joined = new( "(?<=[　-鿿＀-￯]) (?=[　-鿿＀-￯])" );
        private static readonly Regex Kind = new( @" ?\((\w+)\)$" );
        private static bool IsChinese( string text ) => text.Any( c => c is >= '㐀' and <= '鿿' );

        public static string T( string text ) {
            if( text == null || text.IndexOf( '¦' ) is var at && at < 0 ) return text;
            string id = "", chinese = text[..at], english = text[( at + 1 )..];
            if( english.IndexOf( "##", StringComparison.Ordinal ) is var mark and >= 0 ) (english, id) = (english[..mark], english[mark..]);
            if( Now == Language.Both ) (chinese, english) = Once( chinese, english );
            return ( english.Length == 0 ? chinese : Pick( chinese, english, english.Length > 24 ? " / " : " " ) ) + id;
        }

        /// <summary>Numbers and names that both halves end in are shown once; sentences with numbers inside keep one half.</summary>
        private static (string, string) Once( string chinese, string english ) {
            var same = 0;
            var whole = chinese;
            while( same < Math.Min( chinese.Length, english.Length ) && chinese[^( same + 1 )] == english[^( same + 1 )] ) same++;
            if( chinese.IndexOfAny( [':', '('], chinese.Length - same ) is var tail and >= 0 ) chinese = chinese[..tail].TrimEnd();
            else if( chinese[^same..].Any( char.IsLetterOrDigit ) ) chinese = chinese[..^same].TrimEnd();
            return Regex.Matches( english, @"\d+" ).Any( m => chinese.Contains( m.Value ) ) ? (whole, "") : (chinese, english);
        }

        /// <summary>ImGui fills in a format's number once, so it is in one language.</summary>
        private static string Format( string text ) => text.IndexOf( '¦' ) is var at and >= 0 ? Now == Language.English ? text[( at + 1 )..] : text[..at] : text;

        /// <summary>The Chinese name of a choice in a list, or null to show it as it is.</summary>
        public static string Choice( object value ) => Chinese && value is Enum choice ? UiPhrases.Option( choice ) : null;

        private static string Pick( string chinese, string english, string between ) => Now switch { Language.Chinese => chinese, Language.English => english, _ => chinese + between + english };

        /// <summary>Upstream's labels, translated word by word.</summary>
        public static string Upstream( string translated, string english ) => Now == Language.Both ? $"{translated} / {english}" : Pick( UiPhrases.Find( english ) ?? Same( Kind.Replace( Joined.Replace( translated, "" ), m => UiPhrases.Kind( m.Groups[1].Value ) is { } kind ? kind : m.Value ) ), english, "" );

        /// <summary>One name for one thing.</summary>
        private static string Same( string text ) => text.Replace( "纹理", "贴图" ).Replace( "效应器", "效果器" ).Replace( "绑定器", "绑定点" ).Replace( "时间线", "时间轴" );

        /// <summary>A widget's label.</summary>
        public static string Label( string text ) {
            if( text == null || text.IndexOf( '¦' ) < 0 ) return text;
            var shown = T( text );
            var id = shown.IndexOf( "##", StringComparison.Ordinal );
            return $"{( id < 0 ? shown : shown[..id] )}###{( text.IndexOf( "###", StringComparison.Ordinal ) is var mark and >= 0 ? text[( mark + 3 )..] : text )}";
        }

        /// <summary>Messages from the editor's core, written "中文 / English" for AI clients too.</summary>
        public static string Message( string text ) {
            if( text == null || text.Contains( '¦' ) || Now == Language.Both ) return T( text );
            for( var at = text.IndexOf( " / ", StringComparison.Ordinal ); at >= 0; at = text.IndexOf( " / ", at + 3, StringComparison.Ordinal ) )
                if( IsChinese( text[..at] ) && !IsChinese( text[( at + 3 )..] ) && text.Length - at > 6 ) return Pick( text[..at], text[( at + 3 )..], "" );
            return text;
        }

        /// <summary>Names such as "贴图 1 Texture".</summary>
        public static string Name( string text ) {
            if( text == null || text.Contains( '¦' ) || Now == Language.Both ) return T( text );
            var last = text.Length;
            while( last > 0 && text[last - 1] < 128 && !char.IsDigit( text[last - 1] ) ) last--;
            return last > 0 && last < text.Length && IsChinese( text[..last] ) ? Same( Pick( text[..last].TrimEnd(), text[last..].Trim(), "" ) ) : text;
        }

        /// <summary>A window's title. Each interface has windows of its own, so their layouts do not disturb each other.</summary>
        public static string Window( string title ) {
            var label = Label( title );
            if( !Modern ) return label;
            // Upstream windows are named "纹理 / Textures" once and for all.
            if( !title.Contains( '¦' ) && label.IndexOf( "###", StringComparison.Ordinal ) is var at and > 0 ) label = Same( Message( label[..at] ) ) + label[at..];
            return label.Contains( "###" ) ? label + "@docked" : $"{label}###{title}@docked";
        }

        // ===== ImGui, with text in the chosen language =====

        /// <summary>Free windows are windows of their own on the desktop, with a place on the task bar.</summary>
        public static bool Separate { get; set; }

        private static bool Viewports => Separate && ( ImGui.GetIO().ConfigFlags & ImGuiConfigFlags.ViewportsEnable ) != 0;

        /// <summary>Before a free window begins: the first time, in the middle. Returns the flags it needs.</summary>
        public static ImGuiWindowFlags Apart( ImGuiWindowFlags flags ) {
            if( !Viewports ) return Modern ? flags & ~ImGuiWindowFlags.NoDocking : flags;
            var main = ImGui.GetMainViewport();
            ImGui.SetNextWindowPos( main.WorkPos + main.WorkSize / 2, ImGuiCond.FirstUseEver, new Vector2( 0.5f ) );
            return flags & ~ImGuiWindowFlags.NoDocking;
        }

        // ===== Moving windows between places =====

        /// <summary>The places of the main window, by name.</summary>
        public static Func<(string Name, uint Dock)[]> Docks { get; set; } = () => [];
        private static readonly System.Collections.Generic.Dictionary<string, uint> Moves = [];
        private static readonly System.Collections.Generic.Dictionary<string, int> Front = []; // and the frame from which

        private static string IdOf( string title ) => title[( title.LastIndexOf( "###" ) + 1 )..]; // the words before it change

        /// <summary>Shows a window's tab. Only one window a frame can have the focus that does it, so several take turns.</summary>
        public static void ToFront( string title ) {
            title = IdOf( title );
            Front.Remove( title );
            var from = ImGui.GetFrameCount();
            foreach( var other in Front.Values ) from = Math.Max( from, other + 4 );
            Front[title] = from;
        }

        /// <summary>Before a window begins: puts it where its menu said. Outside the docks it is a window of the desktop.</summary>
        public static void BeforeWindow( string title ) {
            if( Viewports ) {
                var own = new ImGuiWindowClass {
                    ParentViewportId = ImGui.GetMainViewport().ID, DockingAllowUnclassed = 1,
                    ViewportFlagsOverrideSet = ImGuiViewportFlags.NoAutoMerge | ImGuiViewportFlags.NoDecoration, ViewportFlagsOverrideClear = ImGuiViewportFlags.NoTaskBarIcon,
                };
                ImGui.SetNextWindowClass( ref own );
            }
            if( Moves.Remove( title, out var dock ) ) {
                ImGui.SetNextWindowDockID( dock, ImGuiCond.Always );
                ToFront( title ); // a new tab joins its dock a frame late
            }
            if( Front.TryGetValue( IdOf( title ), out var from ) && ImGui.GetFrameCount() is var now && now >= from ) {
                if( now < from + 4 ) ImGui.SetNextWindowFocus();
                else Front.Remove( IdOf( title ) );
            }
        }

        /// <summary>Right after a window begins: a right click on its title or tab offers places for it.</summary>
        public static void AfterWindow( string title ) {
            var docked = ImGui.IsWindowDocked();
            if( !Modern || !ImGui.BeginPopupContextItem( "##place" ) ) return;
            TextDisabled( "把窗口放到¦Put this window" );
            foreach( var (name, dock) in Docks() ) if( MenuItem( name ) ) Moves[title] = dock;
            ImGui.Separator();
            if( MenuItem( "独立窗口¦In a window of its own", "", false, docked ) ) Moves[title] = 0;
            ImGui.EndPopup();
        }

        /// <summary>The dock a window starts in, or 0 for a free one.</summary>
        public static Func<string, uint> DockOf { get; set; } = _ => 0;

        public static bool Begin( string title, ImGuiWindowFlags flags = 0 ) {
            if( Modern && DockOf( title ) is > 0 and var dock ) ImGui.SetNextWindowDockID( dock, ImGuiCond.FirstUseEver );
            BeforeWindow( title );
            var visible = ImGui.Begin( Window( title ), flags );
            AfterWindow( title );
            return visible;
        }

        public static bool Begin( string title, ref bool open, ImGuiWindowFlags flags = 0 ) {
            if( Modern && DockOf( title ) is > 0 and var dock ) ImGui.SetNextWindowDockID( dock, ImGuiCond.FirstUseEver );
            BeforeWindow( title );
            var visible = ImGui.Begin( Window( title ), ref open, flags );
            AfterWindow( title );
            return visible;
        }

        public static bool Button( string text ) => ImGui.Button( Label( text ) );
        public static bool SmallButton( string text ) => ImGui.SmallButton( Label( text ) );
        public static bool Checkbox( string text, ref bool value ) => ImGui.Checkbox( Label( text ), ref value );
        public static bool RadioButton( string text, bool active ) => ImGui.RadioButton( Label( text ), active );
        public static bool MenuItem( string text, string keys = "", bool selected = false, bool enabled = true ) => ImGui.MenuItem( Label( text ), keys, selected, enabled );
        public static bool BeginMenu( string text ) => ImGui.BeginMenu( Label( text ) );
        public static bool BeginTabItem( string text, ImGuiTabItemFlags flags = 0 ) => ImGui.BeginTabItem( Label( text ), flags );
        public static bool BeginCombo( string text, string preview ) => ImGui.BeginCombo( Label( text ), T( preview ) );
        public static bool Selectable( string text, bool selected = false, ImGuiSelectableFlags flags = 0 ) => ImGui.Selectable( Label( text ), selected, flags );
        public static bool CollapsingHeader( string text, ImGuiTreeNodeFlags flags = 0 ) {
            if( !Modern ) return ImGui.CollapsingHeader( Label( text ), flags );
            ImGui.PushStyleColor( ImGuiCol.Header, new Vector4( 0.24f, 0.24f, 0.25f, 1 ) ); // the accent is for what is selected
            var open = ImGui.CollapsingHeader( Label( text ), flags );
            ImGui.PopStyleColor();
            return open;
        }
        public static void OpenPopup( string text ) => ImGui.OpenPopup( Label( text ) );
        public static bool BeginPopupModal( string text, ref bool open ) => ImGui.BeginPopupModal( Label( text ), ref open );
        public static void SeparatorText( string text ) => ImGui.SeparatorText( Label( text ) );
        public static void TableSetupColumn( string text, ImGuiTableColumnFlags flags, float width ) => ImGui.TableSetupColumn( Label( text ), flags, width );
        public static void TextUnformatted( string text ) => ImGui.TextUnformatted( Message( text ) ?? "" );
        public static void TextDisabled( string text ) => ImGui.TextDisabled( ( Message( text ) ?? "" ).Replace( "%", "%%" ) );
        public static void TextWrapped( string text ) => ImGui.TextWrapped( ( Message( text ) ?? "" ).Replace( "%", "%%" ) );
        public static void TextColored( Vector4 color, string text ) => ImGui.TextColored( color, ( Message( text ) ?? "" ).Replace( "%", "%%" ) );
        public static void SetTooltip( string text ) => ImGui.SetTooltip( ( Message( text ) ?? "" ).Replace( "%", "%%" ) );
        public static bool InputTextWithHint( string label, string hint, ref string value, int size, ImGuiInputTextFlags flags = 0 ) => ImGui.InputTextWithHint( Label( label ), T( hint ), ref value, ( nuint )size, flags );
        public static bool SliderFloat( string label, ref float value, float min, float max, string format = "%.3f" ) => ImGui.SliderFloat( Label( label ), ref value, min, max, Format( format ) );
        public static bool SliderInt( string label, ref int value, int min, int max, string format = "%d" ) => ImGui.SliderInt( Label( label ), ref value, min, max, Format( format ) );
        public static bool InputInt( string label, ref int value ) => ImGui.InputInt( Label( label ), ref value );
        public static bool ColorEdit4( string label, ref Vector4 value, ImGuiColorEditFlags flags = 0 ) => ImGui.ColorEdit4( Label( label ), ref value, flags );
        public static bool ColorEdit3( string label, ref Vector3 value, ImGuiColorEditFlags flags = 0 ) => ImGui.ColorEdit3( Label( label ), ref value, flags );
        public static Vector2 CalcTextSize( string text ) => ImGui.CalcTextSize( T( text ) );

        /// <summary>A tool: an icon with its name as a tooltip in the docked interface, a worded button in the classic one.</summary>
        public static bool Tool( FontAwesomeIcon icon, string text, bool on = false, string help = null ) {
            if( !Modern ) {
                var pressed = Button( text );
                if( help != null && ImGui.IsItemHovered() ) SetTooltip( help );
                return pressed;
            }
            if( on ) ImGui.PushStyleColor( ImGuiCol.Button, Accent );
            var hit = ImGui.Button( $"{icon.ToIconString()}###{text}", new Vector2( ImGui.GetFrameHeight() * 1.15f, 0 ) );
            if( on ) ImGui.PopStyleColor();
            if( ImGui.IsItemHovered() ) ImGui.SetTooltip( T( text ) + ( help == null ? "" : "\n" + T( help ) ) );
            return hit;
        }

        /// <summary>The same for something that is on or off.</summary>
        public static void Toggle( FontAwesomeIcon icon, string text, ref bool value ) {
            if( !Modern ) Checkbox( text, ref value );
            else if( Tool( icon, text, value ) ) value = !value;
        }

        public static readonly Vector4 Accent = new( 0.28f, 0.45f, 0.70f, 1 );
    }
}
