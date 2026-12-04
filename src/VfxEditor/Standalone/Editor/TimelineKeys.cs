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

        private List<T> Chosen => [.. Items.Where( i => i == Selected || Also.Contains( i ) )];

        /// <summary>Copies an item into the list; null where that is not possible.</summary>
        protected virtual ICommand CopyCommand( T item, Action<T> made ) => null;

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
            var io = ImGui.GetIO();
            if( !ImGui.IsWindowHovered( ImGuiHoveredFlags.ChildWindows ) || io.WantTextInput || io.KeyCtrl || io.KeyAlt ) return;
            bool Key( ImGuiKey key, bool shift = false ) => io.KeyShift == shift && ImGui.IsKeyPressed( key, false );
            if( Key( ImGuiKey.A ) && Items.Count > 0 ) { Also.UnionWith( Items ); Selected ??= Items[0]; }
            else if( Selected == null ) return;
            else if( Key( ImGuiKey.X ) || Key( ImGuiKey.Delete ) ) {
                var gone = Chosen;
                Together( () => { foreach( var item in gone ) OnDelete( item ); } );
                Also.Clear();
                Selected = null;
            }
            else if( Key( ImGuiKey.H ) ) {
                var on = Chosen.Any( i => !IsEnabled( i ) );
                Together( () => { foreach( var item in Chosen.Where( i => IsEnabled( i ) != on ) ) Toggle( item ); } );
            }
            else if( Key( ImGuiKey.D, shift: true ) ) {
                var made = new List<T>();
                Together( () => { foreach( var item in Chosen ) if( CopyCommand( item, made.Add ) is { } copy ) CommandManager.Add( copy ); } );
                if( made.Count == 0 ) return;
                Also.Clear();
                Also.UnionWith( made );
                Selected = made[^1];
            }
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
