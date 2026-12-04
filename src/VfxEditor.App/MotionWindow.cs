using System.Numerics;
using System.Text.Json.Nodes;
using Hexa.NET.ImGui;
using VfxEditor.Standalone.Core;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.App;

/// <summary>The animations in a .pap: out to Blender and back.</summary>
internal sealed class MotionWindow( nint owner, EditorSession session ) {
    private const string GltfFiles = "*.glb;*.gltf";
    public bool IsOpen;
    private string PapPath = "", Status = "";
    private List<JsonObject> Clips = [];

    public void Open( string path ) {
        IsOpen = true;
        PapPath = path;
        Status = "";
        Clips = [];
        if( path.Length > 0 && !IsSkeleton && Run( session.Animations( path ) ) is { } data ) Clips = [.. data["clips"]!.AsArray().OfType<JsonObject>()];
    }

    private bool IsSkeleton => PapPath.EndsWith( ".sklb", StringComparison.OrdinalIgnoreCase );

    private JsonObject? Run( JsonObject result ) {
        if( result["ok"]!.GetValue<bool>() ) return result["data"] as JsonObject;
        Status = result["error"]!["message"]!.ToString();
        return null;
    }

    public void Draw() {
        if( !IsOpen ) return;
        ImGui.SetNextWindowSize( new Vector2( 720, 320 ) * ImGuiHelpers.GlobalScale, ImGuiCond.FirstUseEver );
        if( ImGui.Begin( "角色动作 Animations###Motions", ref IsOpen ) ) {
            ImGui.SetNextItemWidth( -1 );
            if( ImGui.InputTextWithHint( "##path", "动作 .pap 或骨架 .sklb 的路径，回车打开 / press Enter", ref PapPath, 256, ImGuiInputTextFlags.EnterReturnsTrue ) ) Open( PapPath.Trim() );
            if( IsSkeleton ) {
                if( ImGui.Button( "导出骨架 glTF… Export" ) && NativeDialogs.SaveFile( owner, "glTF", "glb", Path.GetFileNameWithoutExtension( PapPath ) ) is { } output && Run( session.ExportSkeleton( PapPath, output, true ) ) is { } written )
                    Status = $"已导出 Exported: {written["bones"]} 根骨骼 bones";
                ImGui.SameLine();
                if( ImGui.Button( "导入骨架 glTF… Import" ) && NativeDialogs.OpenFile( owner, "glTF", GltfFiles ) is { } input ) {
                    var target = File.Exists( PapPath ) ? NativeDialogs.SaveFile( owner, "骨架 Skeleton", "sklb", Path.GetFileNameWithoutExtension( PapPath ) ) : "";
                    if( target != null && Run( session.ImportSkeleton( PapPath, input, target, true ) ) is { } data )
                        Status = $"移动 moved {data["moved"]!.AsArray().Count}，新增 added {data["added"]!.AsArray().Count}";
                }
            }
            foreach( var clip in Clips ) {
                var name = clip["name"]!.ToString();
                ImGui.PushID( name );
                if( ImGui.SmallButton( "导出 glTF…" ) && NativeDialogs.SaveFile( owner, "glTF", "glb", name ) is { } output && Run( session.ExportAnimation( PapPath, name, output, true ) ) != null )
                    Status = $"已导出 Exported: {output}";
                ImGui.SameLine();
                if( ImGui.SmallButton( "导入 glTF…" ) && NativeDialogs.OpenFile( owner, "glTF", GltfFiles ) is { } input ) {
                    // A game file is replaced in previews and exports; a local one needs a new file to go to.
                    var target = File.Exists( PapPath ) ? NativeDialogs.SaveFile( owner, "动作 Animation", "pap", Path.GetFileNameWithoutExtension( PapPath ) ) : "";
                    if( target != null && Run( session.ImportAnimation( PapPath, name, input, "", target, true, true ) ) is { } data ) {
                        var message = target.Length > 0 ? $"已写出 Written: {target}" : "已替换，导出模组时会带上 / Replaced; exported with the mod";
                        Open( PapPath );
                        Status = $"{message}  ({data["frames"]} 帧 frames)";
                    }
                }
                ImGui.SameLine();
                ImGui.TextUnformatted( name );
                ImGui.SameLine();
                ImGui.TextDisabled( $"{clip["frames"]} 帧 frames{( clip["face"]!.GetValue<bool>() ? " · 表情 face" : "" )}{( clip["additive"]!.GetValue<bool>() ? " · 叠加 additive" : "" )}" );
                ImGui.PopID();
            }
            if( Status.Length > 0 ) ImGui.TextWrapped( Status );
        }
        ImGui.End();
    }
}
