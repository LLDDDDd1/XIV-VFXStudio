using Hexa.NET.ImGui;
using Hexa.NET.ImPlot;
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Dalamud.Interface.Utility.Raii {
    /// <summary>
    /// Standalone implementation of the scoped ImGui helpers VFXEditor uses (same call shapes as Dalamud's ImRaii).
    /// Every helper returns a disposable that ends/pops what it began/pushed; "end" helpers also convert to bool
    /// for the Begin* result.
    /// </summary>
    public static class ImRaii {
        public sealed class EndUnconditionally : IDisposable {
            private readonly Action End;
            private bool Disposed;
            public bool Success { get; }
            public EndUnconditionally( Action end, bool success ) { End = end; Success = success; }
            public static implicit operator bool( EndUnconditionally d ) => d.Success;
            public static bool operator true( EndUnconditionally d ) => d.Success;
            public static bool operator false( EndUnconditionally d ) => !d.Success;
            public static bool operator !( EndUnconditionally d ) => !d.Success;
            public void Dispose() { if( Disposed ) return; Disposed = true; End(); }
        }

        public sealed class EndConditionally : IDisposable {
            private readonly Action End;
            private bool Disposed;
            public bool Success { get; }
            public EndConditionally( Action end, bool success ) { End = end; Success = success; }
            public static implicit operator bool( EndConditionally d ) => d.Success;
            public static bool operator true( EndConditionally d ) => d.Success;
            public static bool operator false( EndConditionally d ) => !d.Success;
            public static bool operator !( EndConditionally d ) => !d.Success;
            public void Dispose() { if( Disposed ) return; Disposed = true; if( Success ) End(); }
        }

        // ===== Id =====
        public sealed class Id : IDisposable {
            private int Count;
            public Id Push( string id, bool enabled = true ) { if( enabled ) { ImGui.PushID( id ); Count++; } return this; }
            public Id Push( int id, bool enabled = true ) { if( enabled ) { ImGui.PushID( id ); Count++; } return this; }
            public unsafe Id Push( nint id, bool enabled = true ) { if( enabled ) { ImGui.PushID( ( void* )id ); Count++; } return this; }
            public void Pop( int num = 1 ) { num = Math.Min( num, Count ); Count -= num; while( num-- > 0 ) ImGui.PopID(); }
            public void Dispose() => Pop( Count );
        }

        public static Id PushId( string id, bool enabled = true ) => new Id().Push( id, enabled );
        public static Id PushId( int id, bool enabled = true ) => new Id().Push( id, enabled );
        public static Id PushId( nint id, bool enabled = true ) => new Id().Push( id, enabled );

        // ===== Style =====
        public sealed class Style : IDisposable {
            private int Count;
            public Style Push( ImGuiStyleVar idx, float value, bool condition = true ) { if( condition ) { ImGui.PushStyleVar( idx, value ); Count++; } return this; }
            public Style Push( ImGuiStyleVar idx, Vector2 value, bool condition = true ) { if( condition ) { ImGui.PushStyleVar( idx, value ); Count++; } return this; }
            public void Pop( int num = 1 ) { num = Math.Min( num, Count ); Count -= num; if( num > 0 ) ImGui.PopStyleVar( num ); }
            public void Dispose() => Pop( Count );
        }

        public static Style PushStyle( ImGuiStyleVar idx, float value, bool condition = true ) => new Style().Push( idx, value, condition );
        public static Style PushStyle( ImGuiStyleVar idx, Vector2 value, bool condition = true ) => new Style().Push( idx, value, condition );

        // ===== Color =====
        public sealed class Color : IDisposable {
            private int Count;
            public Color Push( ImGuiCol idx, uint color, bool condition = true ) { if( condition ) { ImGui.PushStyleColor( idx, color ); Count++; } return this; }
            public Color Push( ImGuiCol idx, Vector4 color, bool condition = true ) { if( condition ) { ImGui.PushStyleColor( idx, color ); Count++; } return this; }
            public Color Push( ImGuiCol idx, Vector4? color, bool condition = true ) => color.HasValue ? Push( idx, color.Value, condition ) : this;
            public void Pop( int num = 1 ) { num = Math.Min( num, Count ); Count -= num; if( num > 0 ) ImGui.PopStyleColor( num ); }
            public void Dispose() => Pop( Count );
        }

        public static Color PushColor( ImGuiCol idx, uint color, bool condition = true ) => new Color().Push( idx, color, condition );
        public static Color PushColor( ImGuiCol idx, Vector4 color, bool condition = true ) => new Color().Push( idx, color, condition );
        public static Color PushColor( ImGuiCol idx, Vector4? color, bool condition = true ) => new Color().Push( idx, color, condition );

        // ===== Font =====
        public sealed class Font : IDisposable {
            private int Count;
            public Font Push( ImFontPtr font, bool condition = true ) {
                if( condition && !font.IsNull ) { ImGui.PushFont( font, 0f ); Count++; }
                return this;
            }
            public void Pop( int num = 1 ) { num = Math.Min( num, Count ); Count -= num; while( num-- > 0 ) ImGui.PopFont(); }
            public void Dispose() => Pop( Count );
        }

        public static Font PushFont( ImFontPtr font, bool condition = true ) => new Font().Push( font, condition );

        // ===== Indent =====
        public sealed class Indent : IDisposable {
            private float Amount;
            public Indent Push( float f, bool scaled = true, bool condition = true ) {
                if( condition ) { var v = scaled ? f * ImGuiHelpers.GlobalScale : f; ImGui.Indent( v ); Amount += v; }
                return this;
            }
            public Indent Push( int i = 1, bool condition = true ) {
                if( condition ) { var v = ImGui.GetStyle().IndentSpacing * i; ImGui.Indent( v ); Amount += v; }
                return this;
            }
            public void Pop() { if( Amount != 0 ) ImGui.Unindent( Amount ); Amount = 0; }
            public void Dispose() => Pop();
        }

        public static Indent PushIndent( float f, bool scaled = true, bool condition = true ) => new Indent().Push( f, scaled, condition );
        public static Indent PushIndent( int i = 1, bool condition = true ) => new Indent().Push( i, condition );

        // ===== Begin/End pairs =====
        public static EndUnconditionally Child( string strId ) => new( ImGui.EndChild, ImGui.BeginChild( strId ) );
        public static EndUnconditionally Child( string strId, Vector2 size ) => new( ImGui.EndChild, ImGui.BeginChild( strId, size ) );
        public static EndUnconditionally Child( string strId, Vector2 size, bool border ) =>
            new( ImGui.EndChild, ImGui.BeginChild( strId, size, border ? ImGuiChildFlags.Borders : ImGuiChildFlags.None ) );
        public static EndUnconditionally Child( string strId, Vector2 size, bool border, ImGuiWindowFlags flags ) =>
            new( ImGui.EndChild, ImGui.BeginChild( strId, size, border ? ImGuiChildFlags.Borders : ImGuiChildFlags.None, flags ) );

        public static EndConditionally TabBar( string label ) => new( VfxEditor.Standalone.Editor.Pages.EndBar, VfxEditor.Standalone.Editor.Pages.BeginBar( label, ImGuiTabBarFlags.None ) );
        public static EndConditionally TabBar( string label, ImGuiTabBarFlags flags ) => new( VfxEditor.Standalone.Editor.Pages.EndBar, VfxEditor.Standalone.Editor.Pages.BeginBar( label, flags ) );

        public static EndConditionally TabItem( string label ) => new( VfxEditor.Standalone.Editor.Pages.EndItem, VfxEditor.Standalone.Editor.Pages.BeginItem( label ) );
        public static EndConditionally TabItem( string label, ImGuiTabItemFlags flags ) => new( VfxEditor.Standalone.Editor.Pages.EndItem, VfxEditor.Standalone.Editor.Pages.BeginItem( label, flags ) );
        public static EndConditionally TabItem( string label, ref bool open ) => new( ImGui.EndTabItem, ImGui.BeginTabItem( label, ref open ) );
        public static EndConditionally TabItem( string label, ref bool open, ImGuiTabItemFlags flags ) => new( ImGui.EndTabItem, ImGui.BeginTabItem( label, ref open, flags ) );

        public static EndConditionally Popup( string id ) => new( ImGui.EndPopup, ImGui.BeginPopup( id ) );
        public static EndConditionally Popup( string id, ImGuiWindowFlags flags ) => new( ImGui.EndPopup, ImGui.BeginPopup( id, flags ) );
        public static EndConditionally PopupModal( string id ) => new( ImGui.EndPopup, ImGui.BeginPopupModal( id ) );
        public static EndConditionally PopupModal( string id, ref bool open ) => new( ImGui.EndPopup, ImGui.BeginPopupModal( id, ref open ) );
        public static EndConditionally PopupModal( string id, ref bool open, ImGuiWindowFlags flags ) => new( ImGui.EndPopup, ImGui.BeginPopupModal( id, ref open, flags ) );
        public static EndConditionally PopupModal( string id, ImGuiWindowFlags flags ) => new( ImGui.EndPopup, ImGui.BeginPopupModal( id, flags ) );
        public static EndConditionally ContextPopup( string id ) => new( ImGui.EndPopup, ImGui.BeginPopupContextWindow( id ) );
        public static EndConditionally ContextPopupItem( string id ) => new( ImGui.EndPopup, ImGui.BeginPopupContextItem( id ) );

        public static EndConditionally Combo( string label, string previewValue ) => new( ImGui.EndCombo, ImGui.BeginCombo( label, previewValue ) );
        public static EndConditionally Combo( string label, string previewValue, ImGuiComboFlags flags ) => new( ImGui.EndCombo, ImGui.BeginCombo( label, previewValue, flags ) );

        public static EndConditionally Table( string table, int numColumns ) => new( ImGui.EndTable, ImGui.BeginTable( table, numColumns ) );
        public static EndConditionally Table( string table, int numColumns, ImGuiTableFlags flags ) => new( ImGui.EndTable, ImGui.BeginTable( table, numColumns, flags ) );
        public static EndConditionally Table( string table, int numColumns, ImGuiTableFlags flags, Vector2 outerSize ) => new( ImGui.EndTable, ImGui.BeginTable( table, numColumns, flags, outerSize ) );
        public static EndConditionally Table( string table, int numColumns, ImGuiTableFlags flags, Vector2 outerSize, float innerWidth ) => new( ImGui.EndTable, ImGui.BeginTable( table, numColumns, flags, outerSize, innerWidth ) );

        public static EndConditionally TreeNode( string label ) => new( ImGui.TreePop, ImGui.TreeNode( label ) );
        public static EndConditionally TreeNode( string label, ImGuiTreeNodeFlags flags ) =>
            new( ImGui.TreePop, ImGui.TreeNodeEx( label, flags ) && !flags.HasFlag( ImGuiTreeNodeFlags.NoTreePushOnOpen ) );

        public static EndConditionally ListBox( string label ) => new( ImGui.EndListBox, ImGui.BeginListBox( label ) );
        public static EndConditionally ListBox( string label, Vector2 size ) => new( ImGui.EndListBox, ImGui.BeginListBox( label, size ) );
        public static EndConditionally Menu( string label ) => new( ImGui.EndMenu, ImGui.BeginMenu( label ) );
        public static EndConditionally Menu( string label, bool enabled ) => new( ImGui.EndMenu, ImGui.BeginMenu( label, enabled ) );
        public static EndConditionally MenuBar() => new( ImGui.EndMenuBar, ImGui.BeginMenuBar() );
        public static EndConditionally MainMenuBar() => new( ImGui.EndMainMenuBar, ImGui.BeginMainMenuBar() );
        public static EndConditionally DragDropTarget() => new( ImGui.EndDragDropTarget, ImGui.BeginDragDropTarget() );
        public static EndConditionally DragDropSource() => new( ImGui.EndDragDropSource, ImGui.BeginDragDropSource() );
        public static EndConditionally DragDropSource( ImGuiDragDropFlags flags ) => new( ImGui.EndDragDropSource, ImGui.BeginDragDropSource( flags ) );

        public static EndUnconditionally Group() { ImGui.BeginGroup(); return new( ImGui.EndGroup, true ); }
        public static EndUnconditionally Tooltip() { ImGui.BeginTooltip(); return new( ImGui.EndTooltip, true ); }
        public static EndUnconditionally Disabled() { ImGui.BeginDisabled(); return new( ImGui.EndDisabled, true ); }
        public static EndUnconditionally Disabled( bool disabled ) { ImGui.BeginDisabled( disabled ); return new( ImGui.EndDisabled, true ); }
        public static EndUnconditionally Enabled() { ImGui.BeginDisabled( false ); return new( ImGui.EndDisabled, true ); }
        public static EndUnconditionally ItemWidth( float width ) { ImGui.PushItemWidth( width ); return new( ImGui.PopItemWidth, true ); }
        public static EndUnconditionally TextWrapPos( float pos ) { ImGui.PushTextWrapPos( pos ); return new( ImGui.PopTextWrapPos, true ); }

        public static EndConditionally Plot( string titleId, Vector2 size, ImPlotFlags flags ) => new( ImPlot.EndPlot, ImPlot.BeginPlot( titleId, size, flags ) );
    }
}

namespace Dalamud.Interface {
    public static class FontAwesomeExtensions {
        public static char ToIconChar( this FontAwesomeIcon icon ) => ( char )icon;
        public static string ToIconString( this FontAwesomeIcon icon ) => char.ConvertFromUtf32( ( int )icon );
    }
}
