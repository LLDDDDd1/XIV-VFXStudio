using Hexa.NET.ImGui;
using System.Numerics;

namespace Dalamud.Configuration {
    public interface IPluginConfiguration {
        int Version { get; set; }
    }
}

namespace Dalamud.Interface {
    /// <summary>Fonts are assigned by the standalone host when it builds its font atlas.</summary>
    public static class UiBuilder {
        public static ImFontPtr IconFont { get; set; }
        public static ImFontPtr MonoFont { get; set; }
        public static ImFontPtr DefaultFont { get; set; }
    }
}

namespace Dalamud.Interface.Utility {
    public static class ImGuiHelpers {
        public static float GlobalScale { get; set; } = 1f;
        public static Vector2 ScaledVector2( float x, float y ) => new Vector2( x, y ) * GlobalScale;
        public static Vector2 ScaledVector2( float x ) => new Vector2( x, x ) * GlobalScale;
        public static void ScaledDummy( float size ) => ImGui.Dummy( new Vector2( size ) * GlobalScale );
        public static void ScaledDummy( float x, float y ) => ImGui.Dummy( new Vector2( x, y ) * GlobalScale );
        public static void ScaledDummy( Vector2 size ) => ImGui.Dummy( size * GlobalScale );
        public static void ScaledIndent( float size ) => ImGui.Indent( size * GlobalScale );
        public static void ScaledRelativeSameLine( float offset, float spacing = -1 ) => ImGui.SameLine( offset * GlobalScale, spacing );
    }
}
