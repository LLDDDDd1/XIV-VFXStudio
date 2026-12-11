# 插件安装包 / Plugin packages

| 文件 / File | 装在哪 / Where | 怎么装 / How |
| --- | --- | --- |
| `ffxiv_vfx.zip` | Blender 4.2+ | 编辑 > 偏好设置 > 插件 > 从磁盘安装，选这个 zip 并启用。Edit > Preferences > Add-ons > Install from Disk, then enable it. |
| `VfxStudio.zip` | 游戏 (Dalamud) / the game | 解压到一个文件夹；游戏里 `/xlsettings` > 实验性 > 开发版插件位置，添加其中的 `VfxStudio.dll`；`/xlplugins` 里启用 VFX Studio。需要 Penumbra。Unzip, add `VfxStudio.dll` under `/xlsettings` > Experimental > Dev Plugin Locations, enable VFX Studio in `/xlplugins`. Needs Penumbra. |

装好后编辑器预览工具栏的“发送到 Blender”“发送到游戏”就能用；游戏里 `/vfxstudio` 查看状态。
重新打包 / Rebuild: `dotnet build bridge/VfxStudio -c Release` (`bin/Release/VfxStudio/latest.zip`), and zip `blender/ffxiv_vfx`.
