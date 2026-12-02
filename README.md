
# 游玩状态增强显示与特别收藏

为 **PotatoVN** 的游戏封面添加游玩状态外发光、悬停动态光效与「特别收藏」标记及筛选功能。

> 当前版本：`v1.0.0` ｜ 适配宿主：`PotatoVN 1.10.2.0 (Windows x64)` ｜ 插件 GUID：`736a6a15-d3e3-4706-be18-4e9a9deaa149`

<img width="1207" height="775" alt="Snipaste_2026-12-02_14-53-48" src="https://github.com/user-attachments/assets/b659fe76-99c9-4654-84a8-3cc01d0cddb8" />
<img width="1205" height="774" alt="Snipaste_2026-12-02_14-55-10" src="https://github.com/user-attachments/assets/0b74be54-2c61-466c-8f56-555214f7b663" />
<img width="1750" height="943" alt="Snipaste_2026-12-02_14-56-13" src="https://github.com/user-attachments/assets/a8cbc510-c55a-4334-a0fa-d6104a7a0dcb" />

## 核心功能

- **游玩状态光效**：为「在玩 / 想玩 / 玩过 / 搁置 / 抛弃」五种状态显示外发光与可选外扩描边；默认提供高辨识度渐变配色，支持自定义 HEX 颜色或切换单色；普通卡片支持悬停呼吸光效。
- **特别收藏标记**：在游戏封面右键菜单一键「加入 / 取消特别收藏」。收藏卡片自带金色外光晕与悬停旋转流光，提供「暗玻圆标」「鎏金折角」「悬浮星芒」三款角标（也可隐藏）。收藏名单按游戏 UUID 独立存于插件数据，不改动游戏原生状态与分类。
- **一键收藏筛选**：在「游戏」页右上角 `…` 菜单勾选「仅看特别收藏」，支持与宿主原生筛选叠加；点进游戏详情后返回会自动保持收藏筛选，手动取消后不强制恢复。

## 支持页面

| 页面 | 状态光效、收藏角标与右键收藏 | 「仅看特别收藏」快捷入口 |
| --- | --- | --- |
| 游戏 | 支持游戏封面 | 支持（位于右上角 `…` 菜单） |
| 游戏库 | 支持游戏封面（含子目录内游戏） | 无 |
| 其他页面 | 暂未适配 | 无 |

## 安装与配置

**方式一：插件商店安装（推荐）**
- 在 PotatoVN 内置插件商店或 [官方插件网站](https://plugin.potatovn.net/) 搜索「游玩状态增强显示与特别收藏」直接安装。

**方式二：手动安装本地压缩包**
1. 前往本仓库 [Releases](../../releases) 下载 `plugin.pvnplugin.zip`（保持 ZIP 格式，无需解压）。
2. 在 PotatoVN 左侧进入「插件」页，点击「添加插件（本地压缩包）」并选中该文件，确认插件已启用即可。

**自定义外观**
- 在插件设置页可实时调整总开关、渐变、悬停动效、描边粗细、外光晕强度/半径与收藏角标样式；展开「状态与收藏配色定制」可分别修改各状态 HEX 颜色。
- 点击「恢复默认外观参数」或「恢复默认配色」仅重置对应样式，**不会清空已保存的特别收藏名单**。

## 注意事项

- 游戏库中的来源/目录卡片不是游戏封面，不会添加光效或收藏菜单。
- 本版本暂不提供自定义分类着色，也不与第三方分类插件共享数据。
- 外光晕扩散范围受宿主列表卡片边距与原生裁切限制；若与其他同时修改封面模板或右键菜单的插件共存，请以实机表现为准。
- 后续 PotatoVN 主程序升级后，请留意插件兼容性更新；如遇问题欢迎在本仓库提交 Issue 或在官方插件页留言反馈。

<details>
<summary>从源码构建（面向开发者）</summary>

需要 Windows x64、.NET 8 SDK、可访问 NuGet 的环境，以及 PotatoVN 1.10.2.0 x64 安装文件的读取权限。工程默认从 `%ProgramW6432%\WindowsApps` 下的对应 Store 包目录读取 `GalgameManager.WinApp.Base.dll`、`0Harmony.dll` 和 `CommunityToolkit.Mvvm.dll`。如安装位置不同，可通过环境变量 `PotatoVnInstalledDir` 或 MSBuild 参数 `-p:PotatoVnInstalledDir="<包含上述 DLL 的目录>"` 覆盖。请使用同一版本的宿主 DLL，不要用新版开发分支的契约代替。构建不依赖宿主源码目录，也不分发宿主共享 DLL。

```powershell
dotnet restore .\PotatoVN.App.Plugin.sln
dotnet build .\PotatoVN.App.Plugin.sln -c Release --no-restore
```

Release 构建自动打包到 `PotatoVN.App.PluginBase/artifacts/plugin.pvnplugin.zip`。核心程序集为 `A736a6a15-d3e3-4706-be18-4e9a9deaa149.dll`，ZIP 同时保留资源索引和依赖清单。此版本没有独立 XAML 资源目录。仓库中的 `doc/` 和未参与构建的示例文件是上游插件模板的参考资料，不代表此插件的功能或宿主版本兼容性。
</details>
