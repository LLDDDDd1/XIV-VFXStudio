using Dalamud.Bindings.ImGui;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace VfxEditor.AvfxFormat {
    /// <summary>Selecting several rows of the timeline and changing them together. Called by upstream's sequencer.</summary>
    public abstract partial class ImGuiSequencer<T> {
        private readonly HashSet<T> Also = []; // selected besides Selected
        private Dictionary<T, (int Start, int End)> Before = [];

        // ===== Time =====

        /// <summary>The timeline these rows are in, which the preview plays.</summary>
        protected virtual AvfxTimeline Clock => null;
        /// <summary>The colour of what a row shows.</summary>
        protected virtual Vector3? ColorOf( T item ) => null;

        /// <summary>When what a row starts stops by itself, whatever the row's end.</summary>
        protected virtual int? StopsAt( T item ) => null;

        /// <summary>How far the ruler has to go for rows without an end.</summary>
        private int Reach() => Items.Where( i => GetEnd( i ) < 0 ).Select( i => StopsAt( i ) is { } stops ? stops + Math.Max( 10, stops / 4 ) : Math.Max( GetStart( i ) + 120, Clock == null ? 0 : Standalone.Playback.Host?.Length ?? 0 ) ).DefaultIfEmpty( 0 ).Max();

        private static float SideWidth => 330 * global::Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
        private bool Zoomed, Scrubbing; // zoomed by hand: it no longer follows the panel's width
        private float Room;
        private int Span;
        private int LastCount;
        private (float Mouse, int Frame)? Panned;

        private float XOf( Vector2 canvas, float frame ) => canvas.X + LegendWidth + ( frame - FirstFrame ) * FramePixelWidth;

        /// <summary>Everything in view to begin with. Ctrl + wheel zooms about the mouse, Shift + wheel and middle drag move along.</summary>
        private void View( Vector2 canvas, Vector2 size, int first, int last ) {
            var io = ImGui.GetIO();
            var room = size.X - LegendWidth - 12;
            if( room < 20 ) return;
            var over = ImGui.IsWindowHovered( ImGuiHoveredFlags.ChildWindows ) && ImGui.IsMouseHoveringRect( canvas, canvas + size );
            if( SizingLeft || SizingRight ) Zoomed = true;
            if( !Zoomed && ( MathF.Abs( room - Room ) > 2 || Span != last && MovingEntry == null ) || LastCount == 0 && Items.Count > 0 || over && !io.WantTextInput && ImGui.IsKeyPressed( ImGuiKey.Home, false ) ) {
                FramePixelWidth = FramePixelWidthTarget = Math.Clamp( room / Math.Max( 10, last - first + 1 ), 0.1f, 50 );
                FirstFrame = first;
                (Zoomed, Room) = (false, room);
            }
            LastCount = Items.Count;
            Span = last;
            var turn = io.MouseWheel + io.MouseWheelH;
            if( over && turn != 0 && io.KeyCtrl ) {
                var along = Math.Max( 0, io.MousePos.X - canvas.X - LegendWidth );
                var under = FirstFrame + along / FramePixelWidth;
                FramePixelWidth = FramePixelWidthTarget = Math.Clamp( FramePixelWidth * MathF.Pow( 1.2f, turn ), 0.1f, 50 );
                FirstFrame = Math.Max( first, ( int )MathF.Round( under - along / FramePixelWidth ) );
                Zoomed = true;
            }
            else if( over && turn != 0 && io.KeyShift ) FirstFrame = Math.Max( first, FirstFrame - ( int )MathF.Round( turn * 60 / FramePixelWidth ) );
            if( over && ImGui.IsMouseClicked( ImGuiMouseButton.Middle ) ) Panned = (io.MousePos.X, FirstFrame);
            if( Panned is { } from ) {
                if( ImGui.IsMouseDown( ImGuiMouseButton.Middle ) ) FirstFrame = Math.Max( first, from.Frame - ( int )( ( io.MousePos.X - from.Mouse ) / FramePixelWidth ) );
                else Panned = null;
            }
        }

        /// <summary>Right after the ruler's button: pressing it takes the preview there.</summary>
        private void Scrub( Vector2 canvas ) {
            var mouse = ImGui.GetMousePos().X;
            if( ImGui.IsItemActivated() ) Scrubbing = mouse >= canvas.X + LegendWidth;
            if( !ImGui.IsItemActive() ) Scrubbing = false;
            if( Scrubbing && Clock is { } timeline && Standalone.Playback.Host is { } host ) host.Seek( Standalone.Playback.StartOf( timeline ) + Math.Max( 0, ( int )MathF.Round( FirstFrame + ( mouse - canvas.X - LegendWidth ) / FramePixelWidth ) ) );
            else if( ImGui.IsItemHovered() && mouse >= canvas.X + LegendWidth ) Standalone.Gui.SetTooltip( "按住拖动，预览跟着走。Ctrl+滚轮缩放，中键拖动平移，Home 显示全部¦Drag to move the preview. Ctrl + wheel zooms, middle drag pans, Home shows all" );
        }

        private int? Playhead => Clock is { } timeline && Standalone.Playback.Host?.AgeOf( timeline ) is { } age ? ( int )age : null;

        private void DrawPlayhead( ImDrawListPtr draw, Vector2 canvas, Vector2 size ) {
            if( Playhead is not { } frame ) return;
            var x = XOf( canvas, frame );
            if( x < canvas.X + LegendWidth - 1 || x > canvas.X + size.X ) return;
            const uint red = 0xFF5050FF;
            draw.AddLine( new( x, canvas.Y ), new( x, canvas.Y + size.Y - 22 ), red, 2 );
            draw.AddTriangleFilled( new( x - 6, canvas.Y ), new( x + 6, canvas.Y ), new( x, canvas.Y + 9 ), red );
            var text = frame.ToString();
            var wide = ImGui.CalcTextSize( text ).X;
            var at = new Vector2( x + wide + 12 > canvas.X + size.X ? x - wide - 12 : x + 4, canvas.Y );
            draw.AddRectFilled( at, at + new Vector2( wide + 8, ItemHeight - 2 ), red, 3 );
            draw.AddText( at + new Vector2( 4, 0 ), 0xFFFFFFFF, text );
        }

        private uint BarColor( T item ) {
            var color = Plugin.Configuration.TimelineBarColor;
            if( ColorOf( item ) is { } own && Math.Max( own.X, Math.Max( own.Y, own.Z ) ) is > 0.02f and var bright ) {
                own /= bright;
                // White says nothing; colours are toned down to sit behind white text and handles.
                if( Math.Min( own.X, Math.Min( own.Y, own.Z ) ) < 0.92f ) color = new( own * 0.7f + new Vector3( 0.08f ), 1 );
            }
            if( !IsEnabled( item ) ) color = new( new Vector3( color.X, color.Y, color.Z ) * 0.45f, 1 );
            return ImGui.GetColorU32( color );
        }

        private void OverBar( T item, Vector2 from, Vector2 to, Vector2 low, Vector2 high ) {
            var stops = StopsAt( item );
            if( stops is { } last && ( GetEnd( item ) < 0 || last < GetEnd( item ) ) && from.X + ( last - GetStart( item ) + 1 ) * FramePixelWidth is var x && x < to.X )
                ImGui.GetWindowDrawList().AddRectFilled( new Vector2( x, from.Y ), to, 0xB0303030, 2 ); // nothing new comes after this
            else stops = null;
            var mouse = ImGui.GetMousePos();
            var over = MovingEntry == null ? mouse.X >= Math.Max( from.X, low.X + LegendWidth ) && mouse.X <= to.X && mouse.Y >= Math.Max( from.Y, low.Y ) && mouse.Y <= Math.Min( to.Y, high.Y ) && ImGui.IsWindowHovered() : MovingEntry == item;
            if( !over || ImGui.IsPopupOpen( "##rows" ) ) return;
            int start = GetStart( item ), end = GetEnd( item );
            var ends = stops == null ? "" : Standalone.Gui.T( $"，发射器寿命到第 {stops} 帧，之后不再发射¦, but the emitter's life ends at {stops}" );
            Standalone.Gui.SetTooltip( end < 0 ? $"{item.GetText()}\n{start} 帧开始，不结束{ends}¦{item.GetText()}\nfrom frame {start}, without end{ends}" : $"{item.GetText()}\n{start} – {end}，{end - start} 帧{ends}¦{item.GetText()}\n{start} – {end}, {end - start} frames{ends}" );
        }

        /// <summary>Moves the start or the end of what is selected to the playhead.</summary>
        private void Trim( bool start ) {
            if( Playhead is not { } frame ) return;
            Later += () => Together( () => {
                foreach( var item in Chosen ) {
                    int from = GetStart( item ), to = GetEnd( item );
                    if( start ? to >= 0 && frame >= to : frame <= from ) continue; // nothing would be left of it
                    int left = start ? frame : from, right = start ? to : frame;
                    SetPos( item, left, right );
                    OnDragEnd( item, from, left, to, right );
                }
            } );
        }

        private List<T> Chosen => [.. Items.Where( i => i == Selected || Also.Contains( i ) )];

        /// <summary>Copies an item into the list; null where that is not possible.</summary>
        protected virtual ICommand CopyCommand( T item, Action<T> made ) => null;

        /// <summary>What an item is outside its list, and that item put into this one; null where that is not possible.</summary>
        protected virtual object Pack( T item ) => null;
        protected virtual ICommand PasteCommand( object packed, Action<T> made ) => null;
        private static List<object> Clipboard = [];

        private void CopyRows() { if( Chosen.Select( Pack ).Where( p => p != null ).ToList() is { Count: > 0 } rows ) Clipboard = rows; }
        private void PasteRows() => Later += () => Added( made => { foreach( var row in Clipboard ) if( PasteCommand( row, made ) is { } paste ) CommandManager.Add( paste ); } );
        private void DuplicateRows() => Later += () => Added( made => { foreach( var item in Chosen ) if( CopyCommand( item, made ) is { } copy ) CommandManager.Add( copy ); } );

        // The rows are being drawn when keys and menus are read, so changes to them wait.
        private Action Later;

        private void StandaloneDone() {
            var changes = Later;
            Later = null;
            changes?.Invoke();
        }

        private void DeleteRows() => Later += RemoveRows;

        private void RemoveRows() {
            var gone = Chosen;
            Together( () => { foreach( var item in gone ) OnDelete( item ); } );
            Also.Clear();
            Selected = null;
        }

        private void Added( Action<Action<T>> add ) {
            var made = new List<T>();
            Together( () => add( made.Add ) );
            if( made.Count == 0 ) return;
            Also.Clear();
            Also.UnionWith( made );
            Selected = made[^1];
        }

        private void DrawRowMenu( Vector2 contentMin ) {
            if( ImGui.IsWindowHovered( ImGuiHoveredFlags.ChildWindows ) && ImGui.IsMouseClicked( ImGuiMouseButton.Right ) && !ImGui.GetIO().KeyAlt ) {
                var row = ( int )MathF.Floor( ( ImGui.GetMousePos().Y - contentMin.Y ) / ItemHeight );
                if( row >= 0 && row < Items.Count && !Chosen.Contains( Items[row] ) ) { Also.Clear(); Selected = Items[row]; }
                ImGui.OpenPopup( "##rows" );
            }
            if( !ImGui.BeginPopup( "##rows" ) ) return;
            var any = Selected != null;
            if( Standalone.Gui.MenuItem( "复制¦Copy", "Ctrl+C", false, any ) ) CopyRows();
            if( Standalone.Gui.MenuItem( "粘贴¦Paste", "Ctrl+V", false, Clipboard.Count > 0 ) ) PasteRows();
            if( Standalone.Gui.MenuItem( "剪切¦Cut", "Ctrl+X", false, any ) ) { CopyRows(); DeleteRows(); }
            if( Standalone.Gui.MenuItem( "再做一份¦Duplicate", "Shift+D", false, any ) ) DuplicateRows();
            if( Standalone.Gui.MenuItem( "删除¦Delete", "X", false, any ) ) DeleteRows();
            ImGui.Separator();
            if( Standalone.Gui.MenuItem( "从当前帧开始¦Start at the playhead", "[", false, any && Playhead != null ) ) Trim( true );
            if( Standalone.Gui.MenuItem( "到当前帧结束¦End at the playhead", "]", false, any && Playhead != null ) ) Trim( false );
            ImGui.EndPopup();
        }

        private void ClickItem( T item ) {
            var io = ImGui.GetIO();
            if( io.KeyShift && Selected != null ) {
                int a = Items.IndexOf( Selected ), b = Items.IndexOf( item );
                for( var i = Math.Min( a, b ); i <= Math.Max( a, b ); i++ ) Also.Add( Items[i] );
            }
            else if( io.KeyCtrl ) {
                if( Selected != null ) Also.Add( Selected );
                if( !Also.Add( item ) ) Also.Remove( item );
                if( !Also.Contains( item ) ) { Selected = Also.FirstOrDefault(); return; }
            }
            else Also.Clear();
            Selected = item;
        }

        private void StandaloneRows( ImDrawListPtr drawList, Vector2 contentMin, float width ) {
            Also.RemoveWhere( i => !Items.Contains( i ) );
            foreach( var item in Also.Where( i => i != Selected ) ) {
                var top = contentMin + new Vector2( 0, ItemHeight * Items.IndexOf( item ) );
                drawList.AddRectFilled( top, top + new Vector2( width, ItemHeight ), ImGui.GetColorU32( Plugin.Configuration.TimelineSelectedColor * new Vector4( 1, 1, 1, 0.45f ) ), 1 );
            }
            DrawRowMenu( contentMin );
            var io = ImGui.GetIO();
            if( !ImGui.IsWindowHovered( ImGuiHoveredFlags.ChildWindows ) || io.WantTextInput || io.KeyAlt ) return;
            Standalone.Gui.TakesClipboard = true;
            if( io.KeyCtrl ) {
                if( ImGui.IsKeyPressed( ImGuiKey.C, false ) ) CopyRows();
                else if( ImGui.IsKeyPressed( ImGuiKey.V, false ) ) PasteRows();
                else if( ImGui.IsKeyPressed( ImGuiKey.X, false ) && Selected != null ) { CopyRows(); DeleteRows(); }
                return;
            }
            bool Key( ImGuiKey key, bool shift = false ) => io.KeyShift == shift && ImGui.IsKeyPressed( key, false );
            if( Key( ImGuiKey.A ) && Items.Count > 0 ) { Also.UnionWith( Items ); Selected ??= Items[0]; }
            else if( Selected == null ) return;
            else if( Key( ImGuiKey.X ) || Key( ImGuiKey.Delete ) ) DeleteRows();
            else if( Key( ImGuiKey.H ) ) {
                var on = Chosen.Any( i => !IsEnabled( i ) );
                Together( () => { foreach( var item in Chosen.Where( i => IsEnabled( i ) != on ) ) Toggle( item ); } );
            }
            else if( Key( ImGuiKey.D, shift: true ) ) DuplicateRows();
            else if( Key( ImGuiKey.LeftBracket ) ) Trim( true );
            else if( Key( ImGuiKey.RightBracket ) ) Trim( false );
        }

        /// <summary>One undo step.</summary>
        private static void Together( Action action ) => CommandManager.Current?.ExecuteAutomation( action );

        /// <summary>The others follow the bar being dragged.</summary>
        private void DragOthers() {
            if( !Also.Contains( MovingEntry ) ) return;
            if( Before.Count == 0 ) Before = Chosen.Where( i => i != MovingEntry ).ToDictionary( i => i, i => (GetStart( i ), GetEnd( i )) );
            int left = GetStart( MovingEntry ) - MovingStart, right = GetEnd( MovingEntry ) - MovingEnd;
            foreach( var (item, (start, end)) in Before ) {
                var from = Math.Max( 0, start + left );
                SetPos( item, from, end == -1 ? -1 : Math.Max( from, end + right ) );
            }
        }

        private void EndDrag() {
            var moved = Before;
            Before = [];
            Together( () => {
                OnDragEnd( MovingEntry, MovingStart, GetStart( MovingEntry ), MovingEnd, GetEnd( MovingEntry ) );
                foreach( var (item, (start, end)) in moved ) OnDragEnd( item, start, GetStart( item ), end, GetEnd( item ) );
            } );
        }
    }
}
