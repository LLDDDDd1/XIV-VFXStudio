using Dalamud.Interface;
using Hexa.NET.ImGui;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.Standalone.Editor {
    /// <summary>One line of a <see cref="FlatList"/>: a part of the file, or a heading over several.</summary>
    public sealed class FlatRow {
        /// <summary>The part itself. For a heading, a text or object that stays the same from frame to frame.</summary>
        public object Item;
        /// <summary>0 for the outermost; the rows after one that are deeper belong to it.</summary>
        public int Depth;
        public string Name = "", About = "";
        /// <summary>What the row can be filtered by, "中文¦English"; empty for one that is only shown for what is in it.</summary>
        public string Kind = "";
        /// <summary>More words the search finds it by.</summary>
        public string Words = "";
        /// <summary>The same, made only when something is first searched for: for lists of thousands.</summary>
        public Func<string> WordsLater;
        internal string Found;
        /// <summary>A dot before the name.</summary>
        public Vector4? Color;
        /// <summary>Closed until it is opened: for long lists of small parts.</summary>
        public bool StartsClosed;
        /// <summary>All of its settings, without tabs.</summary>
        public Action Draw;
        public Action Delete, Duplicate;
        /// <summary>More items for the menu of the right button.</summary>
        public Action Menu;
        /// <summary>The list it is in and its place there, when it can be dragged to another place of the same list.</summary>
        public object List;
        public int Index;
        public Action<int, int> Move;
        /// <summary>What dropping a part of another list here does, or null when it does not go here: after this one when it is as deep, else into it.</summary>
        public Func<object, Action> Take;
    }

    /// <summary>
    /// A page without tabs: every part of a file in one list, those inside others a step to the right, and all the settings of
    /// the chosen one beside it. Searched, filtered by kind, folded, dragged, and walked through with the arrow keys.
    /// </summary>
    public sealed class FlatList( string id ) {
        private static float S => ImGuiHelpers.GlobalScale;
        private static readonly Vector4 Bright = new( 0.93f, 0.94f, 0.95f, 1 ), Dim = new( 0.6f, 0.61f, 0.64f, 1 );
        private const int Many = 1500;

        private readonly HashSet<object> Closed = [], Met = [];
        private List<FlatRow> All = [];
        private readonly List<int> Shown = [];
        private string Words = "", Kind = "";
        private int BuiltAt = -1000, ChosenAt = -1, ChosenDepth, ScrollTo;
        private object Builder;
        private FlatRow Dragged;
        private bool Dragging;
        private int Changes;
        private Action Waiting;
        private object Held;
        private uint HeldBy;
        private (List<FlatRow> All, string Words, string Kind) Settled;
        private bool Folded, Deletes;
        private string Showed;
        private List<(string Name, int Count)> Kinds = [];

        /// <summary>The page keeps its rows and gives the same list while nothing changed, so it may be asked every frame however many there are.</summary>
        public bool Kept { get; init; }

        /// <summary>The part whose settings are shown.</summary>
        public object Chosen { get; private set; }

        /// <summary>Chooses a part and brings its row into sight.</summary>
        public void Choose( object item ) {
            Chosen = item;
            ScrollTo = 3;
            BuiltAt = -1000;
        }

        /// <summary>For a <see cref="FlatRow.Menu"/>: does something that changes the file, once the list is drawn.</summary>
        public void Later( Action act ) => Waiting = act;

        /// <param name="of">The file: another one starts the list anew.</param>
        /// <param name="build">All rows, in order. Must not draw anything. Asked every frame, or twice a second when there are very many.</param>
        /// <param name="add">What can be added, each a button or, when there are several, a line of one menu.</param>
        public void Draw( object of, Func<List<FlatRow>> build, params (string Text, Action Do)[] add ) {
            ImGui.PushID( id );
            if( !ReferenceEquals( of, Builder ) ) {
                (Builder, Chosen, ChosenAt, Words, Kind, Dragged) = (of, Builder == null ? Chosen : null, -1, "", "", null); // one chosen before the first drawing stays
                Closed.Clear();
                Met.Clear();
                BuiltAt = -1000;
                All = [];
            }
            var now = ImGui.GetFrameCount();
            if( Kept || All.Count < Many || now - BuiltAt > 30 || Changes != CommandManager.AllChanges ) {
                Changes = CommandManager.AllChanges;
                var rows = build();
                BuiltAt = now;
                if( !ReferenceEquals( rows, All ) ) {
                    All = rows;
                    foreach( var row in All ) if( row.StartsClosed && Met.Add( row.Item ) ) Closed.Add( row.Item );
                    Kinds = [.. All.Select( r => r.Kind ).Where( k => k.Length > 0 ).GroupBy( k => k ).Select( k => (k.Key, k.Count()) )];
                    Deletes = All.Exists( r => r.Delete != null );
                }
            }
            Settle();

            Waiting = null;
            Action then = null; // what changes the file waits until the list is drawn
            var room = ImGui.GetContentRegionAvail();
            var wide = room.X >= 600 * S;
            var size = wide ? new Vector2( Math.Clamp( room.X * 0.4f, 230 * S, 380 * S ), 0 ) : new Vector2( 0, MathF.Max( 150 * S, room.Y * 0.42f ) );
            ImGui.PushStyleColor( ImGuiCol.ChildBg, Gui.AeCardBg );
            ImGui.PushStyleVar( ImGuiStyleVar.WindowPadding, new Vector2( 6, 6 ) * S );
            ImGui.PushStyleVar( ImGuiStyleVar.ChildRounding, 5 * S );
            var open = ImGui.BeginChild( "##parts", size, ImGuiChildFlags.AlwaysUseWindowPadding );
            ImGui.PopStyleVar( 2 );
            ImGui.PopStyleColor();
            if( open ) {
                Top( add, ref then );
                Rows( ref then );
            }
            ImGui.EndChild();
            if( wide ) ImGui.SameLine( 0, 10 * S );
            // All of a drag, or of what is typed into one field, is one step to undo
            var active = ImGui.GetCurrentContext().ActiveId;
            if( active == 0 || active != HeldBy ) (Held, HeldBy) = (new(), active);
            var manager = CommandManager.Current;
            var gesture = manager?.Gesture;
            if( manager != null ) manager.Gesture ??= Held;
            if( ImGui.BeginChild( "##settings" ) ) Settings();
            ImGui.EndChild();
            if( manager != null ) manager.Gesture = gesture;
            ImGui.PopID();
            then ??= Waiting;
            if( then != null ) {
                then();
                BuiltAt = -1000;
            }
        }

        private void Settle() {
            if( Reveal.Active && !Equals( Chosen, Reveal.Target ) && All.Exists( r => Equals( r.Item, Reveal.Target ) ) ) Choose( Reveal.Target );
            var at = Chosen == null ? -1 : ChosenAt >= 0 && ChosenAt < All.Count && Equals( All[ChosenAt].Item, Chosen ) ? ChosenAt : All.FindIndex( r => Equals( r.Item, Chosen ) );
            // Deleted, or taken back by an undo: the one that took its place; for the last in a part, the one before it or that part
            if( at < 0 && All.Count > 0 ) {
                at = Math.Clamp( ChosenAt, 0, All.Count - 1 );
                while( ChosenAt < 0 && at < All.Count - 1 && All[at].Draw == null ) at++;
                if( ChosenAt > 0 && ( ChosenAt >= All.Count || All[at].Depth < ChosenDepth ) ) {
                    at = Math.Min( ChosenAt, All.Count ) - 1;
                    while( at > 0 && All[at].Depth > ChosenDepth ) at--;
                }
                Chosen = All[at].Item;
            }
            ChosenAt = at;
            ChosenDepth = at < 0 ? 0 : All[at].Depth;
            if( ScrollTo == 3 ) for( var (i, depth) = (at, at < 0 ? 0 : All[at].Depth); i >= 0; i-- ) // what it is in opens
                if( All[i].Depth < depth ) { depth = All[i].Depth; Folded |= Closed.Remove( All[i].Item ); }

            var words = Words.Trim();
            // Gone to from elsewhere: what was searched for must not hide it
            if( ScrollTo == 3 && at >= 0 && ( Kind.Length > 0 && All[at].Kind != Kind || words.Length > 0 && !Has( All[at], words ) ) ) Words = Kind = words = "";
            if( !Folded && ReferenceEquals( Settled.All, All ) && Settled.Words == words && Settled.Kind == Kind ) return;
            (Settled, Folded) = ((All, words, Kind), false);
            Shown.Clear();
            var narrowed = words.Length > 0 || Kind.Length > 0;
            if( narrowed ) {
                var keep = new bool[All.Count];
                var above = new List<int>();
                for( var i = 0; i < All.Count; i++ ) {
                    var row = All[i];
                    while( above.Count > 0 && All[above[^1]].Depth >= row.Depth ) above.RemoveAt( above.Count - 1 );
                    if( ( Kind.Length == 0 || row.Kind == Kind ) && ( words.Length == 0 || Has( row, words ) ) ) {
                        keep[i] = true;
                        foreach( var up in above ) keep[up] = true;
                    }
                    above.Add( i );
                }
                for( var i = 0; i < All.Count; i++ ) if( keep[i] ) Shown.Add( i );
                return;
            }
            var hidden = int.MaxValue;
            for( var i = 0; i < All.Count; i++ ) {
                if( All[i].Depth > hidden ) continue;
                hidden = Closed.Contains( All[i].Item ) ? All[i].Depth : int.MaxValue;
                Shown.Add( i );
            }
        }

        private static bool Has( FlatRow row, string words ) => ( row.Found ??= $"{Gui.T( row.Name )} {row.About} {row.Words} {row.WordsLater?.Invoke()}" ).Contains( words, StringComparison.OrdinalIgnoreCase );

        // ===== Over the list =====

        private void Top( (string Text, Action Do)[] add, ref Action then ) {
            var chosen = ChosenAt >= 0 ? All[ChosenAt] : null;
            var plus = FontAwesomeIcon.Plus.ToIconString();
            if( add.Length > 0 ) {
                if( ImGui.Button( $"{plus} {Gui.T( add.Length == 1 ? add[0].Text : "添加¦Add" )}###add" ) ) {
                    if( add.Length == 1 ) then = add[0].Do;
                    else ImGui.OpenPopup( "##adding" );
                }
                if( ImGui.BeginPopup( "##adding" ) ) {
                    foreach( var (text, act) in add ) if( Gui.MenuItem( text ) ) then = act;
                    ImGui.EndPopup();
                }
                ImGui.SameLine( 0, 4 * S );
            }
            if( Deletes ) {
                ImGui.BeginDisabled( chosen?.Delete == null );
                if( ImGui.Button( FontAwesomeIcon.Trash.ToIconString() + "##delete" ) ) then = chosen?.Delete;
                ImGui.EndDisabled();
                if( ImGui.IsItemHovered() ) Gui.SetTooltip( "删除选中的（Delete）¦Delete the chosen one (Delete)" );
                ImGui.SameLine( 0, 4 * S );
            }
            ImGui.SetNextItemWidth( MathF.Max( 60 * S, ImGui.GetContentRegionAvail().X ) );
            Gui.InputTextWithHint( "##find", "搜索¦Search", ref Words, 64 );

            if( Kind.Length > 0 && !Kinds.Exists( k => k.Name == Kind ) ) Kind = "";
            if( Kinds.Count < 2 ) return;
            ImGui.PushStyleVar( ImGuiStyleVar.FrameRounding, 9 * S );
            ImGui.PushStyleVar( ImGuiStyleVar.FramePadding, new Vector2( 7, 1 ) * S );
            Chip( "全部¦All", "", true );
            foreach( var (kind, count) in Kinds ) Chip( kind, $" {count}", false );
            ImGui.PopStyleVar( 2 );
        }

        private void Chip( string kind, string count, bool all ) {
            var text = Gui.T( kind ) + count;
            var width = ImGui.CalcTextSize( text ).X + ImGui.GetStyle().FramePadding.X * 2;
            if( !all && ImGui.GetItemRectMax().X + 4 * S + width <= ImGui.GetWindowPos().X + ImGui.GetWindowSize().X - 6 * S ) ImGui.SameLine( 0, 4 * S );
            var on = all ? Kind.Length == 0 : Kind == kind;
            ImGui.PushStyleColor( ImGuiCol.Button, on ? Gui.Accent : new Vector4( 1, 1, 1, 0.08f ) );
            ImGui.PushStyleColor( ImGuiCol.ButtonHovered, on ? Gui.Accent : new Vector4( 1, 1, 1, 0.16f ) ); // the one just clicked looks chosen at once
            if( ImGui.Button( $"{text}###kind{kind}" ) ) (Kind, ScrollTo) = (all || on ? "" : kind, 2);
            ImGui.PopStyleColor( 2 );
        }

        // ===== The list =====

        private void Rows( ref Action then ) {
            if( !ImGui.BeginChild( "##rows" ) ) { ImGui.EndChild(); return; }
            if( Shown.Count == 0 ) Gui.TextDisabled( All.Count == 0 ? "还没有内容¦Nothing here yet" : "没有找到¦Nothing found" );
            var height = ImGui.GetFrameHeight();
            var width = ImGui.GetContentRegionAvail().X;
            var start = ImGui.GetCursorPos();
            var place = Shown.IndexOf( ChosenAt );

            // Arrow keys, and Delete, while the list has the keyboard and nothing is typed
            if( ImGui.IsWindowFocused() && !ImGui.GetIO().WantTextInput && Shown.Count > 0 ) {
                var to = ImGui.IsKeyPressed( ImGuiKey.DownArrow ) ? place + 1 : ImGui.IsKeyPressed( ImGuiKey.UpArrow ) ? Math.Max( 0, place - 1 ) : -1;
                if( to >= 0 && to < Shown.Count && to != place ) { Pick( Shown[to] ); place = to; ScrollTo = 2; }
                if( place >= 0 && ImGui.IsKeyPressed( ImGuiKey.LeftArrow ) ) Folded |= Closed.Add( Chosen );
                if( place >= 0 && ImGui.IsKeyPressed( ImGuiKey.RightArrow ) ) Folded |= Closed.Remove( Chosen );
                if( place >= 0 && ImGui.IsKeyPressed( ImGuiKey.Delete, false ) ) then = All[ChosenAt].Delete;
            }
            if( ScrollTo > 0 ) {
                ScrollTo--;
                var (y, view) = (start.Y + place * height, ImGui.GetWindowSize().Y);
                if( place >= 0 && ( y < ImGui.GetScrollY() || y + height > ImGui.GetScrollY() + view ) ) ImGui.SetScrollY( MathF.Max( 0, y - view / 2 ) );
            }

            var first = Math.Max( 0, ( int )( ( ImGui.GetScrollY() - start.Y ) / height ) );
            var last = Math.Min( Shown.Count - 1, first + ( int )( ImGui.GetWindowSize().Y / height ) + 2 );
            for( var line = first; line <= last; line++ ) {
                ImGui.SetCursorPos( start + new Vector2( 0, line * height ) );
                Line( Shown[line], width, height, ref then );
            }
            ImGui.SetCursorPos( start );
            ImGui.Dummy( new Vector2( 1, Shown.Count * height ) );
            if( !ImGui.IsMouseDown( ImGuiMouseButton.Left ) ) Dragged = null;
            ImGui.EndChild();
        }

        private void Fold( FlatRow row ) {
            if( !Closed.Remove( row.Item ) ) Closed.Add( row.Item );
            Folded = true;
        }

        private void Pick( int index ) {
            (Chosen, ChosenAt) = (All[index].Item, index);
            Reveal.Clicked( Chosen );
        }

        private void Line( int index, float width, float height, ref Action then ) {
            var row = All[index];
            var at = ImGui.GetCursorScreenPos();
            var folds = index + 1 < All.Count && All[index + 1].Depth > row.Depth;
            ImGui.PushID( index );
            ImGui.InvisibleButton( "line", new Vector2( MathF.Max( 1, width ), height ) );
            var over = ImGui.IsItemHovered();
            var arrowEnd = at.X + ( row.Depth * 14 + 18 ) * S;
            var overArrow = over && folds && ImGui.GetIO().MousePos.X < arrowEnd;
            if( ImGui.IsItemClicked( ImGuiMouseButton.Left ) ) {
                if( !overArrow ) Pick( index );
                if( overArrow ) Fold( row );
                (Dragged, Dragging) = (!overArrow && row.Move != null ? row : null, false);
            }
            else if( over && folds && !overArrow && ImGui.IsMouseDoubleClicked( ImGuiMouseButton.Left ) ) Fold( row );
            if( ImGui.IsItemClicked( ImGuiMouseButton.Right ) ) Pick( index );
            if( ( row.Delete ?? row.Duplicate ?? row.Menu ) != null && ImGui.BeginPopupContextItem( "##menu" ) ) {
                if( row.Duplicate != null && Gui.MenuItem( "复制一份¦Duplicate" ) ) then = row.Duplicate;
                row.Menu?.Invoke();
                if( row.Delete != null && Gui.MenuItem( "删除¦Delete", "Delete" ) ) then = row.Delete;
                ImGui.EndPopup();
            }
            ImGui.PopID();

            var draw = ImGui.GetWindowDrawList();
            var chosen = index == ChosenAt;
            if( chosen || over ) draw.AddRectFilled( at, at + new Vector2( width, height ), ImGui.GetColorU32( chosen ? Gui.AeSelectedBg : new Vector4( 1, 1, 1, 0.07f ) ), 4 * S );
            var y = at.Y + ( height - ImGui.GetTextLineHeight() ) / 2;
            var x = at.X + ( row.Depth * 14 + 4 ) * S;
            var narrowed = Words.Trim().Length > 0 || Kind.Length > 0;
            if( folds ) draw.AddText( new Vector2( x, y ), ImGui.GetColorU32( overArrow ? Vector4.One : Dim ), ( Closed.Contains( row.Item ) && !narrowed ? FontAwesomeIcon.CaretRight : FontAwesomeIcon.CaretDown ).ToIconString() );
            x = arrowEnd;
            if( row.Color is { } color ) {
                draw.AddCircleFilled( new Vector2( x + 4 * S, at.Y + height / 2 ), 3.5f * S, ImGui.GetColorU32( color ) );
                x += 13 * S;
            }
            var right = at.X + width - 6 * S;
            var name = Gui.T( row.Name );
            var shown = Pages.Fit( name, right - x );
            draw.AddText( new Vector2( x, y ), ImGui.GetColorU32( row.Draw == null ? Dim : Bright ), shown );
            var used = ImGui.CalcTextSize( shown ).X + 10 * S;
            var about = Gui.T( row.About );
            if( about.Length > 0 && right - x - used > 30 * S ) draw.AddText( new Vector2( x + used, y ), ImGui.GetColorU32( Dim ), Pages.Fit( about, right - x - used ) );
            if( over && shown != name && Dragged == null ) ImGui.SetTooltip( name );

            // Dragged to another place among its like, or to where it may go
            if( Dragged == null || !( Dragging |= ImGui.IsMouseDragging( ImGuiMouseButton.Left ) ) || Equals( Dragged.Item, row.Item ) || !ImGui.IsMouseHoveringRect( at, at + new Vector2( width, height ) ) ) return;
            var among = ReferenceEquals( Dragged.List, row.List );
            var take = among ? null : row.Take?.Invoke( Dragged.Item );
            if( !among && take == null ) return;
            if( !among && row.Depth != Dragged.Depth ) {
                draw.AddRect( at + Vector2.One, at + new Vector2( width - 1, height - 1 ), ImGui.GetColorU32( Gui.AeBlueActive ), 4 * S, ImDrawFlags.None, 2 * S );
                if( ImGui.IsMouseReleased( ImGuiMouseButton.Left ) ) then = take;
                return;
            }
            var down = !among || row.Index > Dragged.Index;
            var edge = down ? at.Y + height : at.Y;
            draw.AddLine( new Vector2( x, edge ), new Vector2( right, edge ), ImGui.GetColorU32( Gui.AeBlueActive ), 2 * S );
            if( !ImGui.IsMouseReleased( ImGuiMouseButton.Left ) ) return;
            if( !among ) { then = take; return; }
            var (moved, from, to) = (Dragged.Move, Dragged.Index, row.Index);
            then = () => moved( from, to );
        }

        // ===== The settings of the chosen one =====

        private void Settings() {
            if( ChosenAt < 0 ) return;
            var row = All[ChosenAt];
            // Another kind of part starts at its top; one of the same kind stays where one was, to compare them
            if( Showed != row.Kind ) ImGui.SetScrollY( 0 );
            Showed = row.Kind;
            // What it is in, each a click away
            var above = new List<int>();
            for( var (i, depth) = (ChosenAt - 1, row.Depth); i >= 0 && depth > 0; i-- ) if( All[i].Depth < depth ) { above.Insert( 0, i ); depth = All[i].Depth; }
            foreach( var up in above ) {
                ImGui.PushStyleColor( ImGuiCol.Text, Dim );
                ImGui.PushStyleColor( ImGuiCol.Button, Vector4.Zero );
                ImGui.PushStyleVar( ImGuiStyleVar.FramePadding, new Vector2( 2, 1 ) * S );
                if( ImGui.Button( $"{Gui.T( All[up].Name )}###up{up}" ) ) { Pick( up ); ScrollTo = 2; }
                ImGui.PopStyleVar();
                ImGui.PopStyleColor( 2 );
                ImGui.SameLine( 0, 2 * S );
                ImGui.TextDisabled( "›" );
                ImGui.SameLine( 0, 2 * S );
            }
            ImGui.TextUnformatted( Gui.T( row.Name ) );
            ImGui.Separator();
            ImGui.PushID( ChosenAt );
            if( row.Draw != null ) row.Draw();
            else Gui.TextDisabled( "在列表里选一项¦Choose something in the list" );
            ImGui.PopID();
        }
    }
}
