using System.Numerics;
using Dalamud.Interface;
using Hexa.NET.ImGui;
using VfxEditor.Standalone;
using VfxEditor.Standalone.Editor;
using VfxEditor.Standalone.Preview;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.App;

/// <summary>
/// Each bone's controller made one's own: its shape, size and colour, or none at all. Right click a controller in the
/// preview (or use the controllers button's menu for the chosen bone) to change it; kept in controllers.json.
/// </summary>
internal sealed partial class PoseWindow {
    /// <summary>One bone's own look: a shape (or the bone's usual one), a size against the usual, a colour.</summary>
    public sealed class ControllerLook {
        public Shape? Shape { get; set; }
        public float Scale { get; set; } = 1;
        public uint Colour { get; set; } // 0: the usual one
        public bool Hidden { get; set; }
        [System.Text.Json.Serialization.JsonIgnore] public bool IsPlain => Shape == null && MathF.Abs( Scale - 1 ) < 1e-4f && Colour == 0 && !Hidden;
        public ControllerLook Copy() => ( ControllerLook )MemberwiseClone();
    }

    private static string LooksFile => Path.Combine( global::VfxEditor.Dalamud.PluginInterface?.ConfigDirectory?.ToString() ?? ".", "controllers.json" );
    private Dictionary<string, ControllerLook>? Looks;
    private string? LookEditing;      // the bone whose controller's settings are open
    private bool LookEditOpen;        // open them next frame
    private bool LooksChanged;
    private Vector2? RightPress;       // a right click starting over a controller (a drag pans the camera instead)

    private Dictionary<string, ControllerLook> AllLooks() {
        if( Looks != null ) return Looks;
        Looks = [];
        try {
            if( File.Exists( LooksFile ) ) Looks = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, ControllerLook>>( File.ReadAllText( LooksFile ) ) ?? [];
        }
        catch( Exception ) { }
        return Looks;
    }

    private void SaveLooks() {
        LooksChanged = false;
        try {
            foreach( var plain in AllLooks().Where( l => l.Value.IsPlain ).Select( l => l.Key ).ToList() ) Looks!.Remove( plain );
            File.WriteAllText( LooksFile, System.Text.Json.JsonSerializer.Serialize( Looks ) );
        }
        catch( Exception ) { }
    }

    private static readonly (Shape? Shape, string Name)[] ShapeNames = [
        (null, "默认¦Usual"), (Shape.Ring, "圆环¦Ring"), (Shape.Wide, "水平圆环¦Flat ring"), (Shape.Square, "方框¦Square"),
        (Shape.Diamond, "菱形¦Diamond"), (Shape.Sphere, "球形¦Sphere"),
    ];

    private static string ShapeName( Shape? shape ) => Gui.T( ShapeNames.First( n => n.Shape == shape ).Name );

    /// <summary>The bone's controller as drawn: its usual one changed by the look set for it, or null for none.</summary>
    private (Shape Shape, float Size, bool Moves, uint Colour)? LookOf( string bone, float length ) {
        var usual = ShapeOf( bone, length );
        if( !AllLooks().TryGetValue( bone, out var look ) ) return usual is { } u ? (u.Shape, u.Size, u.Moves, 0u) : null;
        if( look.Hidden ) return null;
        // A bone with no controller of its own gets one when a shape is set for it
        var shape = look.Shape ?? usual?.Shape;
        if( shape is not { } chosen ) return null;
        var size = ( usual?.Size ?? Math.Clamp( length * 0.3f, 0.03f, 0.12f ) ) * look.Scale;
        return (chosen, size, usual?.Moves ?? false, look.Colour);
    }

    /// <summary>Opens the settings of a bone's controller, by the mouse.</summary>
    private void EditLook( string bone ) {
        LookEditing = bone;
        LookEditOpen = true;
    }

    /// <summary>The settings popup: drawn every frame, outside the window, so it works from the preview too.</summary>
    private void LookPopup() {
        if( LookEditOpen ) { ImGui.OpenPopup( "##controllerlook" ); LookEditOpen = false; }
        if( !ImGui.BeginPopup( "##controllerlook" ) ) {
            if( LooksChanged ) SaveLooks();
            return;
        }
        var s = ImGuiHelpers.GlobalScale;
        var bone = LookEditing ?? "";
        var looks = AllLooks();
        var look = looks.TryGetValue( bone, out var had ) ? had : new ControllerLook();
        ImGui.TextUnformatted( $"{Gui.T( "控制器¦Controller" )}：{bone}{( BoneNames.Of( bone ) is { } cn ? "  " + cn : "" )}" );
        ImGui.Separator();
        var changed = false;
        var usual = ShapeOf( bone, 0 );
        ImGui.SetNextItemWidth( 180 * s );
        var current = look.Hidden ? Gui.T( "不显示¦None" ) : look.Shape == null ? $"{ShapeName( null )}（{( usual is { } u ? ShapeName( u.Shape ) : Gui.T( "无¦none" ) )}）" : ShapeName( look.Shape );
        if( ImGui.BeginCombo( Gui.Label( "形状¦Shape" ), current ) ) {
            foreach( var (shape, name) in ShapeNames )
                if( ImGui.Selectable( shape == null ? $"{Gui.T( name )}（{( usual is { } u2 ? ShapeName( u2.Shape ) : Gui.T( "无¦none" ) )}）" : Gui.T( name ), !look.Hidden && look.Shape == shape ) ) {
                    (look.Shape, look.Hidden, changed) = (shape, false, true);
                }
            if( ImGui.Selectable( Gui.T( "不显示¦None" ), look.Hidden ) ) (look.Hidden, changed) = (true, true);
            ImGui.EndCombo();
        }
        if( usual == null && look.Shape == null && !look.Hidden ) Modern.Hint( "这根骨骼平时没有控制器，选一个形状就会显示。¦This bone has no controller usually: pick a shape to give it one." );
        var scale = look.Scale;
        ImGui.SetNextItemWidth( 180 * s );
        if( Gui.SliderFloat( "大小¦Size", ref scale, 0.2f, 4f, "×%.2f" ) ) (look.Scale, changed) = (scale, true);
        var own = look.Colour != 0;
        if( Gui.Checkbox( "自定颜色¦Own colour", ref own ) ) {
            look.Colour = own ? 0xE0F0D060u : 0;
            changed = true;
        }
        if( own ) {
            ImGui.SameLine();
            var colour = ImGui.ColorConvertU32ToFloat4( look.Colour );
            if( ImGui.ColorEdit4( "##lookcolour", ref colour, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.AlphaBar ) ) {
                look.Colour = Math.Max( 1u, ImGui.ColorConvertFloat4ToU32( colour ) );
                changed = true;
            }
        }
        ImGui.Separator();
        var other = PoseTools.MirrorBone( bone );
        if( other != bone && Modern.Primary( FontAwesomeIcon.ExchangeAlt, "另一侧也这样¦Same on the other side", Modern.Purple ) ) {
            looks[other] = look.Copy();
            LooksChanged = true;
        }
        if( Chosen.Count > 1 ) {
            if( other != bone ) ImGui.SameLine();
            if( Modern.Primary( FontAwesomeIcon.ObjectGroup, $"所有选中的骨骼（{Chosen.Count}）¦All chosen bones ({Chosen.Count})", Modern.Blue ) ) {
                foreach( var b in Chosen ) looks[b] = look.Copy();
                LooksChanged = true;
            }
        }
        if( Modern.Primary( FontAwesomeIcon.Undo, "恢复默认¦Back to usual", Modern.Grey ) ) {
            looks.Remove( bone );
            LooksChanged = true;
            ImGui.CloseCurrentPopup();
        }
        if( changed ) {
            looks[bone] = look;
            LooksChanged = true;
        }
        ImGui.EndPopup();
    }

    /// <summary>The controllers button's menu: the chosen bone's controller, and putting all back.</summary>
    private void LookMenu() {
        var looks = AllLooks();
        if( Bone is { } bone && Modern.Primary( FontAwesomeIcon.PaintBrush, $"改选中骨骼的控制器（{bone}）…¦This bone's controller ({bone})…", Modern.Purple ) ) {
            ImGui.CloseCurrentPopup();
            EditLook( bone );
        }
        if( Bone == null ) Modern.Hint( "在预览里右键一个控制器可以改它的形状、大小和颜色；没有控制器的骨骼，选中后在这里设置。¦Right click a controller in the preview to change its shape, size and colour; for a bone without one, choose it and set it here." );
        var hidden = looks.Count( l => l.Value.Hidden );
        if( hidden > 0 && Modern.Primary( FontAwesomeIcon.Eye, $"重新显示隐藏的控制器（{hidden}）¦Show the hidden ones again ({hidden})", Modern.Grey ) ) {
            foreach( var look in looks.Values ) look.Hidden = false;
            SaveLooks();
        }
        if( looks.Count > 0 && Modern.Primary( FontAwesomeIcon.Undo, $"全部恢复默认（{looks.Count} 根骨骼）¦All back to usual ({looks.Count} bones)", Modern.Grey ) ) {
            looks.Clear();
            SaveLooks();
        }
    }
}
