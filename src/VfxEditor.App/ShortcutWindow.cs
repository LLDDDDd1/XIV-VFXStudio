using System.Numerics;
using Hexa.NET.ImGui;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.App;

/// <summary>The list of keys (F1).</summary>
internal static class ShortcutWindow {
    public static bool IsOpen;

    private static readonly (string Where, (string Keys, string What)[] Keys)[] Groups = [
        ("预览 Preview", [
            ("左键点击 / Shift+点击", "选择 / 加选 Select, add"), ("B", "框选（Shift 加选，Ctrl 减选） Box select"), ("G  R  S", "移动 / 旋转 / 缩放 Move, rotate, scale"),
            ("　其中 X Y Z / Shift+X", "锁定一个轴 / 排除一个轴，再输入数字 One axis, all but one"), ("左键拖动 或 中键拖动", "转动视角 Orbit"), ("Shift+中键 或 右键拖动", "平移 Pan"), ("滚轮 / Ctrl+中键", "缩放 Zoom"),
            ("1  3  7（Ctrl 为反面）", "正面 / 侧面 / 顶部 Front, side, top"), (".", "对准选中 Look at selection"), ("Home", "重置视角 Reset view"),
            ("空格", "播放 / 暂停 Play, pause"), ("← →", "前后一帧 One frame"), ("Shift+← →", "开头 / 结尾 Start, end")]),
        ("预览、大纲和节点图 Preview, outliner, graph", [
            ("A / Alt+A / Ctrl+I", "全选 / 取消 / 反选 All, none, invert"), ("Shift+D", "复制（预览里接着移动） Duplicate"), ("X 或 Delete", "删除 Delete"),
            ("H / Shift+H / Alt+H", "隐藏 / 只留选中 / 全部显示 Hide, isolate, show all"), ("Ctrl+Z / Ctrl+Shift+Z", "撤销 / 重做 Undo, redo"), ("N", "打开或关闭大纲 Toggle outliner"), ("F2（大纲）", "重命名 Rename")]),
        ("节点图 Node graph（预览里按 Tab 打开）", [
            ("从右侧圆点拖到节点", "连接；拖到空白处可直接新建 Connect, or add where dropped"), ("Ctrl+右键拖动", "剪断连线 Cut links"), ("Shift+A", "添加节点 Add"), ("F", "连接选中的两个 Join two"),
            ("拖动空白处 / G", "框选 / 移动 Box select, move"), ("中键 / 滚轮 / Home", "平移 / 缩放 / 显示全部 Pan, zoom, fit"), ("双击", "在特效编辑器里打开 Open in the editor")]),
        ("曲线 Curves", [
            ("左键拖动空白处", "框选关键帧 Box select"), ("中键拖动", "平移 Pan"), ("G / S", "移动 / 缩放关键帧（X、Y 锁定） Move, scale keys"), ("T", "切换插值类型 Interpolation"),
            ("A / Alt+A", "全选 / 取消 All, none"), ("Shift+D / X", "复制 / 删除 Duplicate, delete"), ("Home", "显示全部 Fit")]),
        ("时间线 Timeline", [("Ctrl 或 Shift+点击", "多选，拖动时一起移动 Select several, drag together"), ("A / Shift+D / X / H", "全选 / 复制 / 删除 / 开关 All, duplicate, delete, toggle")]),
        ("全局 Global", [("Ctrl+S / Ctrl+Shift+S", "保存工程 / 另存为 Save project"), ("Ctrl+O / Ctrl+G", "打开本地 / 游戏文件 Open"), ("Ctrl+E", "导出模组 Export"), ("F1", "这个列表 This list")]),
    ];

    public static void Draw() {
        if( !IsOpen ) return;
        ImGui.SetNextWindowSize( new Vector2( 620, 720 ) * ImGuiHelpers.GlobalScale, ImGuiCond.FirstUseEver );
        if( ImGui.Begin( "快捷键 Shortcuts###Shortcuts", ref IsOpen ) ) {
            foreach( var (where, keys) in Groups ) {
                ImGui.SeparatorText( where );
                if( !ImGui.BeginTable( where, 2 ) ) continue;
                ImGui.TableSetupColumn( "keys", ImGuiTableColumnFlags.WidthFixed, 240 * ImGuiHelpers.GlobalScale );
                foreach( var (key, what) in keys ) {
                    ImGui.TableNextColumn();
                    ImGui.TextColored( new Vector4( 1, 0.75f, 0.35f, 1 ), key );
                    ImGui.TableNextColumn();
                    ImGui.TextWrapped( what );
                }
                ImGui.EndTable();
            }
        }
        ImGui.End();
    }
}
