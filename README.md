# 游玩状态增强显示与特别收藏

PotatoVN 插件 v1.0.0 · 已适配 PotatoVN **1.10.2.0（Windows x64）**。

## 功能与支持范围

- **封面状态光效**：为「在玩／想玩／玩过／搁置／抛弃」显示外发光和外扩描边。默认提供 VNDB 风格渐变配色，也可改为自定义颜色或关闭渐变。普通封面支持悬停呼吸光效。
- **特别收藏**：在游戏封面右键菜单中添加或取消收藏。收藏有独立的默认金色光晕和悬停旋转流光，可选「暗玻圆标」（默认）、「鎏金折角」、「悬浮星芒」三款角标，也可隐藏角标。收藏按游戏 UUID 记录在插件数据中，不改变游戏的原生游玩状态和分类。
- **一键筛选**：在「游戏」页顶部的「…」菜单选择「仅看特别收藏」，可与宿主的其他原生筛选叠加。进入游戏详情再返回时，会保持收藏筛选；手动取消后不会自动恢复。

| 页面 | 状态光效、收藏角标和右键收藏 | 「仅看特别收藏」快捷入口 |
| --- | --- | --- |
| 游戏 | 支持游戏封面 | 支持，位于「…」菜单 |
| 游戏库 | 支持游戏封面，包括子目录中的游戏 | 无 |
| 其他页面 | 未适配 | 无 |

游戏库中的来源或目录卡片不是游戏封面，不添加光效或收藏菜单。此版本不提供按自定义分类着色，也不与第三方分类插件共享收藏数据。光晕仍受宿主列表的卡片边距和裁切限制；同时改动同一封面模板或菜单的插件未做全面兼容测试。升级 PotatoVN 后请先确认新版兼容性。

## 安装与配置

1. 从本仓库的 [Releases](https://github.com/Fallresh/PotatoVN-CoverHighlight/releases) 下载 `plugin.pvnplugin.zip`，保持 ZIP 格式，无需解压。
2. 在 PotatoVN 的「插件」页选择从本地 ZIP 安装，选中下载的文件。安装后检查「游玩状态增强显示与特别收藏」是否已启用。
3. 在该插件的设置页可调整封面高光、渐变、悬停动效、普通和收藏的描边宽度、光晕强度和半径，以及收藏角标样式。展开「状态与收藏配色定制」可为五种状态和收藏分别输入 HEX 颜色。角标和「仅看特别收藏」均可独立配置。

「恢复默认外观参数」和「恢复默认配色」分别复位数值与颜色，不清空收藏名单。插件 GUID：`736a6a15-d3e3-4706-be18-4e9a9deaa149`。

## 从源码构建

需要 Windows x64、.NET 8 SDK、可访问 NuGet 的环境，以及 PotatoVN 1.10.2.0 x64 安装文件的读取权限。工程默认从 `%ProgramW6432%\WindowsApps` 下的对应 Store 包目录读取 `GalgameManager.WinApp.Base.dll`、`0Harmony.dll` 和 `CommunityToolkit.Mvvm.dll`。如安装位置不同，可通过环境变量 `PotatoVnInstalledDir` 或 MSBuild 参数 `-p:PotatoVnInstalledDir="<包含上述 DLL 的目录>"` 覆盖。请使用同一版本的宿主 DLL，不要用新版开发分支的契约代替。构建不依赖宿主源码目录，也不分发宿主共享 DLL。

```powershell
dotnet restore .\PotatoVN.App.Plugin.sln
dotnet build .\PotatoVN.App.Plugin.sln -c Release --no-restore
```

Release 构建自动打包到 `PotatoVN.App.PluginBase/artifacts/plugin.pvnplugin.zip`。核心程序集为 `A736a6a15-d3e3-4706-be18-4e9a9deaa149.dll`，ZIP 同时保留资源索引和依赖清单。此版本没有独立 XAML 资源目录。仓库中的 `doc/` 和未参与构建的示例文件是上游插件模板的参考资料，不代表此插件的功能或宿主版本兼容性。
