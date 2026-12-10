using Dalamud.Game.ClientState.Keys;
using Hexa.NET.ImGui;
using Hexa.NET.ImPlot;
using System;
using System.Collections.Generic;
using System.Numerics;

// Fills the gaps between Dalamud's ImGui bindings (which upstream VFXEditor targets) and Hexa.NET.ImGui,
// using C# 14 extension members so the upstream source files compile unchanged.

namespace Dalamud.Bindings.ImGui {
    /// <summary>The two raw native calls upstream makes through Dalamud's ImGuiNative.</summary>
    public static unsafe class ImGuiNative {
        public static ImGuiListClipper* ImGuiListClipper() => global::Hexa.NET.ImGui.ImGui.ImGuiListClipper();
        public static byte BeginTabItem( byte* label, bool* open, ImGuiTabItemFlags flags ) =>
            global::Hexa.NET.ImGui.ImGui.BeginTabItem( label, open, flags ) ? ( byte )1 : ( byte )0;
    }
}

namespace VfxEditor.Standalone.Compat {
    public static unsafe class ImGuiCompat {
        extension( ImGui ) {
            // Removed from Dear ImGui 1.91+; reproduced from their old definitions.
            public static Vector2 GetContentRegionMax() => ImGui.GetContentRegionAvail() + ImGui.GetCursorScreenPos() - ImGui.GetWindowPos();
            public static Vector2 GetWindowContentRegionMin() => ImGui.GetCursorStartPos();
            public static Vector2 GetWindowContentRegionMax() => ImGui.GetWindowSize() - ImGui.GetStyle().WindowPadding;

            public static bool BeginChildFrame( uint id, Vector2 size, ImGuiWindowFlags flags = ImGuiWindowFlags.None ) =>
                ImGui.BeginChild( id, size, ImGuiChildFlags.FrameStyle, flags );
            public static void EndChildFrame() => ImGui.EndChild();

            public static bool BeginChild( string strId, Vector2 size, bool border, ImGuiWindowFlags flags = ImGuiWindowFlags.None ) =>
                ImGui.BeginChild( strId, size, border ? ImGuiChildFlags.Borders : ImGuiChildFlags.None, flags );

            public static void SetWindowFontScale( float scale ) { /* font scaling per window was removed in 1.92 */ }

            public static void PushFont( ImFontPtr font ) => ImGui.PushFont( font, 0f );

            public static bool InputText( string label, ref string value, int maxLength, ImGuiInputTextFlags flags = ImGuiInputTextFlags.None ) =>
                ImGui.InputText( label, ref value, ( nuint )Math.Max( maxLength, 1 ), flags );
            public static bool InputTextMultiline( string label, ref string value, int maxLength, Vector2 size, ImGuiInputTextFlags flags = ImGuiInputTextFlags.None ) =>
                ImGui.InputTextMultiline( label, ref value, ( nuint )Math.Max( maxLength, 1 ), size, flags );

            public static bool InputInt( string label, int[] v, ImGuiInputTextFlags flags = ImGuiInputTextFlags.None ) => v.Length switch {
                1 => ImGui.InputInt( label, ref v[0], 1, 100, flags ),
                2 => ImGui.InputInt2( label, ref v[0], flags ),
                3 => ImGui.InputInt3( label, ref v[0], flags ),
                _ => ImGui.InputInt4( label, ref v[0], flags ),
            };

            public static bool InputShort( string label, short[] v ) {
                fixed( short* ptr = v ) {
                    return ImGui.InputScalarN( label, ImGuiDataType.S16, ptr, v.Length );
                }
            }

            public static bool InputFloat2( string label, ref Vector2 v, float step, float stepFast, string format = "%.3f", ImGuiInputTextFlags flags = ImGuiInputTextFlags.None ) =>
                ImGui.InputFloat2( label, ref v, format, flags );
            public static bool InputFloat3( string label, ref Vector3 v, float step, float stepFast, string format = "%.3f", ImGuiInputTextFlags flags = ImGuiInputTextFlags.None ) =>
                ImGui.InputFloat3( label, ref v, format, flags );
            public static bool InputFloat4( string label, ref Vector4 v, float step, float stepFast, string format = "%.3f", ImGuiInputTextFlags flags = ImGuiInputTextFlags.None ) =>
                ImGui.InputFloat4( label, ref v, format, flags );

            public static void Image( ImTextureID texture, Vector2 size ) => ImGui.Image( new ImTextureRef( null, texture ), size );
            public static void Image( ImTextureID texture, Vector2 size, Vector2 uv0, Vector2 uv1 ) => ImGui.Image( new ImTextureRef( null, texture ), size, uv0, uv1 );
            public static void Image( ImTextureID texture, Vector2 size, Vector2 uv0, Vector2 uv1, Vector4 tint ) =>
                ImGui.ImageWithBg( new ImTextureRef( null, texture ), size, uv0, uv1, Vector4.Zero, tint );
            public static void Image( ImTextureID texture, Vector2 size, Vector2 uv0, Vector2 uv1, Vector4 tint, Vector4 border ) =>
                ImGui.ImageWithBg( new ImTextureRef( null, texture ), size, uv0, uv1, Vector4.Zero, tint );
            public static bool ImageButton( ImTextureID texture, Vector2 size, Vector2 uv0, Vector2 uv1, int framePadding ) =>
                ImGui.ImageButton( $"##img{texture.Handle}", new ImTextureRef( null, texture ), size, uv0, uv1 );
        }

        extension( ImPlot ) {
            public static void PlotImage( string label, ImTextureID texture, ImPlotPoint boundsMin, ImPlotPoint boundsMax ) =>
                ImPlot.PlotImage( label, new ImTextureRef( null, texture ), boundsMin, boundsMax );
        }

        extension( ImFontPtr font ) {
            public float Scale => 1f;
        }

        extension( ImDrawListPtr drawList ) {
            public void AddText( ImFontPtr font, float fontSize, Vector2 pos, uint col, string text ) =>
                drawList.AddText( font.Handle, fontSize, pos, col, text );
        }

        extension( ImGuiCol ) {
            public static ImGuiCol TabActive => ImGuiCol.TabSelected;
        }

        extension( ImGuiSelectableFlags ) {
            public static ImGuiSelectableFlags DontClosePopups => ImGuiSelectableFlags.NoAutoClosePopups;
        }
    }
}

namespace Dalamud.Interface.Utility {
    public static class ImGuiHelpersExtensions {
        extension( ImGuiHelpers ) {
            public static List<Vector4> DefaultColorPalette( int count = 32 ) {
                var ret = new List<Vector4>();
                for( var i = 0; i < count; i++ ) {
                    float r = 0, g = 0, b = 0;
                    ImGui.ColorConvertHSVtoRGB( i / ( float )count, 0.8f, 0.8f, ref r, ref g, ref b );
                    ret.Add( new Vector4( r, g, b, 1 ) );
                }
                return ret;
            }

            public static ImGuiKey VirtualKeyToImGuiKey( VirtualKey key ) => key switch {
                >= VirtualKey.KEY_0 and <= VirtualKey.KEY_9 => ImGuiKey.Key0 + ( key - VirtualKey.KEY_0 ),
                >= VirtualKey.A and <= VirtualKey.Z => ImGuiKey.A + ( key - VirtualKey.A ),
                >= VirtualKey.F1 and <= VirtualKey.F12 => ImGuiKey.F1 + ( key - VirtualKey.F1 ),
                >= VirtualKey.NUMPAD0 and <= VirtualKey.NUMPAD9 => ImGuiKey.Keypad0 + ( key - VirtualKey.NUMPAD0 ),
                VirtualKey.TAB => ImGuiKey.Tab,
                VirtualKey.LEFT => ImGuiKey.LeftArrow,
                VirtualKey.RIGHT => ImGuiKey.RightArrow,
                VirtualKey.UP => ImGuiKey.UpArrow,
                VirtualKey.DOWN => ImGuiKey.DownArrow,
                VirtualKey.PRIOR => ImGuiKey.PageUp,
                VirtualKey.NEXT => ImGuiKey.PageDown,
                VirtualKey.HOME => ImGuiKey.Home,
                VirtualKey.END => ImGuiKey.End,
                VirtualKey.INSERT => ImGuiKey.Insert,
                VirtualKey.DELETE => ImGuiKey.Delete,
                VirtualKey.BACK => ImGuiKey.Backspace,
                VirtualKey.SPACE => ImGuiKey.Space,
                VirtualKey.RETURN => ImGuiKey.Enter,
                VirtualKey.ESCAPE => ImGuiKey.Escape,
                // Real keys: ImGui stops the program when asked whether a modifier flag (ModCtrl…) or None is pressed
                VirtualKey.CONTROL or VirtualKey.LCONTROL => ImGuiKey.LeftCtrl,
                VirtualKey.RCONTROL => ImGuiKey.RightCtrl,
                VirtualKey.SHIFT or VirtualKey.LSHIFT => ImGuiKey.LeftShift,
                VirtualKey.RSHIFT => ImGuiKey.RightShift,
                VirtualKey.MENU or VirtualKey.LMENU => ImGuiKey.LeftAlt,
                VirtualKey.RMENU => ImGuiKey.RightAlt,
                _ => ImGuiKey.None,
            };
        }
    }
}

namespace Dalamud.Game.ClientState.Keys {
    public static class VirtualKeyExtensions {
        public static string GetFancyName( this VirtualKey key ) => key switch {
            VirtualKey.CONTROL => "Ctrl",
            VirtualKey.SHIFT => "Shift",
            VirtualKey.MENU => "Alt",
            >= VirtualKey.KEY_0 and <= VirtualKey.KEY_9 => ( ( int )( key - VirtualKey.KEY_0 ) ).ToString(),
            _ => key.ToString(),
        };
    }
}

namespace Dalamud.Interface.Style {
    /// <summary>Only the built-in accent colours upstream reads.</summary>
    public sealed class StyleModel {
        public sealed class Colors {
            public Vector4? DalamudRed = new( 1f, 0f, 0f, 1f );
            public Vector4? DalamudYellow = new( 1f, 1f, 0.4f, 1f );
            public Vector4? DalamudOrange = new( 1f, 0.709f, 0f, 1f );
            public Vector4? ParsedGreen = new( 0.078f, 0.623f, 0.21f, 1f );
        }

        public Colors BuiltInColors { get; } = new();
        private static readonly StyleModel Current = new();
        public static StyleModel GetFromCurrent() => Current;
    }
}
