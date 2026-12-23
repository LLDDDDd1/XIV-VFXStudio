using Dalamud.Bindings.ImGui;
using System.Collections.Generic;

namespace VfxEditor.Standalone {
    /// <summary>
    /// Something picked in the preview (a physics chain, a collision shape, a bone), for the editor to go to: for a few frames
    /// the tabs that hold it open themselves and the lists that hold it choose it.
    /// </summary>
    public static class Reveal {
        public static object Target { get; private set; }
        private static int Until;

        public static void Show( object target ) {
            Target = target;
            Until = ImGui.GetFrameCount() + 30;
        }

        public static bool Active => Target != null && ImGui.GetFrameCount() <= Until;

        /// <summary>Opens a tab that holds the target.</summary>
        public static ImGuiTabItemFlags Tab( bool holds ) => Active && holds ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;

        // The other way round: what the editor has open, for the preview to light up

        private static readonly List<object> Seen = [];
        private static int SeenAt = -10, ClickAt = -10;
        private static object Click;

        /// <summary>The editor draws the values of this part now.</summary>
        public static void Look( object part ) {
            var now = ImGui.GetFrameCount();
            if( now != SeenAt ) Seen.Clear();
            SeenAt = now;
            Seen.Add( part );
        }

        /// <summary>The parts whose values the editor shows, the ones that hold others first.</summary>
        public static IReadOnlyList<object> Looked => ImGui.GetFrameCount() - SeenAt <= 1 ? Seen : [];

        /// <summary>A row of a list was clicked, the chosen one again perhaps.</summary>
        public static void Clicked( object item ) => (Click, ClickAt) = (item, ImGui.GetFrameCount());

        /// <summary>What was clicked in this frame or the last one, once.</summary>
        public static object TakeClick() {
            var item = ImGui.GetFrameCount() - ClickAt <= 1 ? Click : null;
            Click = null;
            return item;
        }

        public static bool Wants( object item ) => Active && item != null && ReferenceEquals( item, Target );

        /// <summary>Chooses the target in a list that holds it.</summary>
        public static bool Choose<T>( List<T> items, ref T selected ) where T : class {
            if( !Active || Target is not T target || !items.Contains( target ) || selected == target ) return false;
            selected = target;
            return true;
        }
    }
}
