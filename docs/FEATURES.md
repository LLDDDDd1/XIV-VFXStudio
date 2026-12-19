# XIV-VFXStudio — 功能与界面详情 / Feature & UI Guide

<p>
  <a href="#简体中文">简体中文</a> ·
  <a href="#english">English</a> ·
  <a href="../README.md">返回 README / Back</a>
</p>

---

## 简体中文

### 1. 四大任务工作区与启动页

| 界面 | 核心体验 |
| --- | --- |
| **启动页** | 首次语言引导（中/英/双语）、全格式最近打开记录（按分类筛选）、8 种常用文件一键新建与工作区直达（可关闭，点左上角 `Vfx` 图标随时呼出）。 |
| **✦ 特效 VFX** | 3D 实时预览 + 全宽多轨图层时间轴 + `Tab` 节点图 + 大纲多选批处理 + 统一曲线图 + 68 种程序化贴图生成器。 |
| **✎ 动作与骨骼** | 自动展开动作时间轴（帧上限 `10–30000` 可调）、关节点 IK + 支点钉住、刚体物理 + 3D 风力烘焙、偏移/幅度/姿势层、`.sklb`/`.phyb` 3D 交互。 |
| **◈ 材质与着色器** | `.mtrl` 7.0 PBR 汉化与实时预览球、改参数联动 `.mdl` 热刷新、`.shpk`/`.shcd` 着色器汇编查看与替换（仅游戏内生效）、`.tex`/`.atex` 双击直览与 GIF 转序列帧。 |
| **⊞ 技能与模组** | `.tmb` 整套技能联播、一键技能替换、Penumbra `.pmp` 非破坏浏览/写回/备份还原，以及 `Ctrl+E` 导出校验。 |

### 2. 全 17 种格式支持速查

| 分类 | 格式 | 支持 | 相对原版增强 |
| --- | --- | :---: | --- |
| 特效与贴图 | `.avfx` `.tex` `.atex` | ✅ | 15 个常用特效模板（改颜色、大小、时长）、图层时间轴、节点图、大纲批处理、切类型保留数据、GIF 转序列帧 |
| 动作与骨骼 | `.pap` `.phyb` `.skp` `.eid` `.atch` `.kdb` `.pbd` | ✅ | 离线编辑、IK/物理风力/动作层、修复 `.phyb` 丢失 EPHB、`.kdb` 离线骨骼名 |
| 骨骼 | `.sklb` | 🟡 | 离线 3D 增删移动与 Blender 往返；不含原版 Mappings 页 |
| 材质与着色 | `.mtrl` `.mdl` `.shpk` `.shcd` | ✅ | 7.0 汉化、PBR 预览球、`.mdl` 自动关联模组材质与 Blender 往返、着色器汇编查看与替换 |
| 技能与界面 | `.tmb` `.scd` `.uld` | ✅ | 整套技能联播、WAV/OGG/MP3/FLAC 导入、完整读写撤销 |

### 3. 尚未重建界面清单（仍沿用原版 VFXEditor 表单布局）

- **`.avfx` 右侧深层属性页**：Emitter / Particle / Binder / Effector 等参数表单（已补汉化、时间轴跳转与独立导出）。
- **`.mtrl` / `.shpk` / `.mdl` 详细属性面板**：预览球、热刷新与着色器汇编查看已新建，表单排版尚未卡片化重建。
- **`.sklb` 骨骼参数详屏 / `.phyb` 右侧物理数值表**：3D 拖拽编辑已新建，数值表仍为原版布局。
- **`.scd` 音频详屏 / `.uld` 界面详屏**：支持基础播放导入与树状编辑，尚未重建可视化波形与 UI 画布。
- **低频格式（`.skp` `.eid` `.atch` `.kdb` `.pbd`）及旧版设置/节点库弹窗**：维持原版表单布局。

### 4. 外部联动与快捷键
- **外部联动**：Blender 4.2+ 扩展、Dalamud `VfxStudio` 游戏热推送、`vfx` CLI 与 49 项 AI MCP 工具（见 [`dist/README.md`](../dist/README.md)）。
- **快捷键**：`Ctrl+O` 打开本地 · `Ctrl+G` 搜索游戏 · `Ctrl+S` 保存工程 · `Ctrl+E` 导出模组 · `Ctrl+Z/Y` 撤销重做 · `Space` 播放 · `Tab` 节点图 · `N` 大纲 · `G/R/S` 变换 · `F4` 英文对照 · `F1` 帮助

---

## English

### 1. Four Task Workspaces & Start Page

| Area | Highlights |
| --- | --- |
| **Start Page** | First-run language setup, filtered multi-format recent history, 8 new-file shortcuts & workspace launcher (toggleable; reopen via top-left `Vfx` icon). |
| **✦ VFX Studio** | Live 3D viewport, full-width layer timeline, `Tab` node graph, batch outliner, unified curve graph & 68 procedural texture generators. |
| **✎ Pose & Rig** | Auto-opening Pose Timeline (`10–30000` frame cap), joint IK & pinning, rigid-body physics + 3D wind baking, offset/scale/pose layers & `.sklb`/`.phyb` 3D editing. |
| **◈ Material & Shader** | 7.0 PBR `.mtrl` localization & live preview sphere, `.mdl` hot-reload, `.shpk`/`.shcd` shader assembly view & replace (in-game only), direct `.tex`/`.atex` viewer & GIF-to-flipbook. |
| **⊞ Skill & Mod** | Full `.tmb` skill playback, skill replacement, non-destructive `.pmp` inspection/writing/backup & `Ctrl+E` validated export. |

### 2. All 17 Game Formats at a Glance

| Group | Formats | Status | Enhancements over Upstream |
| --- | --- | :---: | --- |
| VFX & Textures | `.avfx` `.tex` `.atex` | ✅ | Fifteen effect templates (colours, size, length), layer timeline, node graph, batch outliner, type-switch preservation, GIF-to-flipbook |
| Animation & Physics | `.pap` `.phyb` `.skp` `.eid` `.atch` `.kdb` `.pbd` | ✅ | Offline editing, IK/physics wind/layers, `.phyb` EPHB write fix, offline `.kdb` bone names |
| Skeleton | `.sklb` | 🟡 | Offline 3D editing & Blender round-trip; no upstream Mappings tab |
| Materials & Shaders | `.mtrl` `.mdl` `.shpk` `.shcd` | ✅ | 7.0 PBR sphere, mod-aware `.mdl` preview & Blender round-trip, shader assembly view |
| Skills & UI | `.tmb` `.scd` `.uld` | ✅ | Full skill playback, WAV/OGG/MP3/FLAC import, full read/write/undo |

### 3. Screens Not Yet Rebuilt (Still Using Upstream VFXEditor Forms)

- **`.avfx` deep parameter tabs** (Emitter / Particle / Binder / Effector — localized with timeline jump & raw export).
- **`.mtrl` / `.shpk` / `.mdl` detail forms** (live preview sphere, hot-reload & shader assembly view added; form layout remains upstream).
- **`.sklb` bone parameter panel & `.phyb` right-side value tables** (3D interaction rebuilt; parameter tables remain upstream).
- **`.scd` audio view & `.uld` UI view** (playback/import & data tree work; no visual waveform or UI canvas yet).
- **Low-frequency formats (`.skp` `.eid` `.atch` `.kdb` `.pbd`) & legacy settings/library popups**.

### 4. Integrations & Shortcuts
- **Ecosystem**: Blender 4.2+ extension, Dalamud `VfxStudio` live push, `vfx` CLI & 49-tool AI MCP server (see [`dist/README.md`](../dist/README.md)).
- **Shortcuts**: `Ctrl+O` Local · `Ctrl+G` Game browser · `Ctrl+S` Save · `Ctrl+E` Export · `Ctrl+Z/Y` Undo/Redo · `Space` Play · `Tab` Nodes · `N` Outliner · `G/R/S` Transform · `F4` English peek · `F1` Help
