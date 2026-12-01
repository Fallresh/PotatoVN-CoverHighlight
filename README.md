# PotatoVN「封面高光与特别收藏」插件

本仓库记录 CoverHighlight 插件的 P3 骨架。当前阶段只包含插件身份、设置页、颜色预览和插件持久化数据模型；HomePage／LibraryPage 封面高光、右键收藏和原生筛选属于后续 P4，尚未接入。

## 当前状态

- 插件名：封面高光与特别收藏
- 插件 GUID：`736a6a15-d3e3-4706-be18-4e9a9deaa149`
- 目标宿主：PotatoVN 1.10.2.0
- 目标框架：`net8.0-windows10.0.22621.0`
- 插件程序集：`A736a6a15-d3e3-4706-be18-4e9a9deaa149`
- P3 验收：在 PotatoVN 插件页加载下文的 Debug 输出目录，检查设置页预览、HEX 校验及重载后数据保留。

## 依赖关系和目录边界

`PotatoVN/` 是模板附带的独立 Git 仓库（上游 `https://github.com/GoldenPotato137/PotatoVN.git`，当前 `dev` 分支）。本外层仓库**不把它作为 submodule 或普通目录追踪**，并通过 `.gitignore` 排除，避免 embedded Git repository 警告。P3 构建使用本机 PotatoVN 1.10.2.0 安装目录中的 `GalgameManager.WinApp.Base.dll` 公开契约；不会依赖 `PotatoVN/` 工作区源码。要复现构建，请先安装相同版本的 PotatoVN，或在 MSBuild 命令行显式提供 `PotatoVnInstalledDir` 指向含该 DLL 的目录。

模板原有的 `doc/`、预制控件源码和未参与 P3 编译的示例文件仍保留，方便查阅；构建输出、备份、临时缓存、宿主源码和宿主数据不入库。

## 本地构建

交接说明中使用的命令（Windows Git Bash）：

```bash
export DOTNET_CLI_HOME='D:\_tool\_工作区\_tmp\cli_home'
export NUGET_PACKAGES='D:\_tool\_工作区\_tmp\nuget_packages'
export HTTP_PROXY=http://127.0.0.1:7897
export HTTPS_PROXY=http://127.0.0.1:7897
export PATH="/d/_tool/_工作区/dotnet8:$PATH"
dotnet restore PotatoVN.App.Plugin.sln --ignore-failed-sources -p:NuGetAudit=false
dotnet build PotatoVN.App.Plugin.sln -c Debug --no-restore
```

输出目录为 `PotatoVN.App.PluginBase/bin/CoverHighlight/Debug/net8.0-windows10.0.22621.0/`，该目录已被忽略。

## 安全检查范围

首次提交前检查了待追踪文件，没有发现宿主数据库、私密凭据、私有令牌或用户目录路径。工程文件只包含可迁移的 WindowsApps 安装目录默认规则，不包含本机 Windows 用户名；如果宿主安装目录不同，请通过 `-p:PotatoVnInstalledDir=...` 覆盖，不要把本机安装路径写进源码。
