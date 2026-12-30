# Minecraft 原生扩展（LyraMinecraft）

璃鸢镜的 Minecraft Java 版原生扩展，独立仓库、独立构建、独立发布。

- 显示方式：主程序加载 DLL，扩展自己创建 WinUI 3 界面，在新窗口中显示
- 不使用 HTML / WebView 做启动器界面
- 主程序只保留 `Lyra.NativeExtensions` 契约与原生扩展加载器
- 本仓库通过本地 NuGet 包 `nuget/Lyra.NativeExtensions.1.0.0.nupkg` 引用契约

## 安装到璃鸢镜

构建后的 `dist/lyra-ext-minecraft.zip` 解压到主程序的：

```text
extensions-native/minecraft/
```

目录根部必须有 `extension.json` 和 `LyraMinecraft.dll`。主程序启动时会扫描这个目录并在左侧生成「MC」快捷按钮。

## 构建

```powershell
dotnet build -c Release
```

或生成发布 zip：

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

输出：

```text
dist/minecraft/
dist/lyra-ext-minecraft.zip
```

契约更新流程：主仓库重新打 `Lyra.NativeExtensions` 包，放到本仓库 `nuget/`，更新 `LyraMinecraft.csproj` 的 PackageReference 版本和 `nuget.config`。

## 目录与职责

- `MinecraftNativeExtension.cs`：`INativeExtension` 入口，返回 `MinecraftLauncherView`
- `MinecraftLauncherService.cs`：启动核心，不依赖 WinUI；使用 CmlLib.Core
- `MinecraftContentService.cs`：本地 mods / resourcepacks / shaderpacks 列表、启用禁用、删除、哈希校验
- `MinecraftContentMetadataService.cs`：读取 Fabric / Quilt / Forge / NeoForge 模组与资源包/光影包内部元数据
- `ModrinthService.cs`：Modrinth 搜索、版本筛选、主文件下载、SHA-512 校验、必需依赖递归安装
- `CurseForgeService.cs`：CurseForge 搜索、版本文件、必需依赖递归安装（默认公共 Curse.Tools 镜像，支持官方 API Key）
- `ModDiscoveryService.cs`：把 Modrinth 与 CurseForge 统一为资源发现/版本查询/安装接口
- `MinecraftModUpdateService.cs`：按本地文件 SHA-512 / CurseForge 指纹查询最新兼容版本，检查并更新已安装模组
- `MinecraftModpackService.cs`：`.mrpack` 解析、加载器解析、文件下载、overrides / client-overrides 解压
- `MinecraftLauncherView.cs`：原生窗口界面、导航、进度、取消和日志
- `LauncherHome.cs`：启动、版本、加载器与实例；`LauncherContent.cs`：资源发现与本地内容
- `LauncherSettings.cs`、`LauncherStorage.cs`：账号、启动选项、整合包导入与配置兼容
- `LauncherMotion.cs`：浮岛视差、云层、花瓣、水流、按钮和页面过渡。`tools/morning.py` 生成分层插画，插件运行不依赖 Python。
- `extension.json`：原生扩展清单，放到主程序 `extensions-native/minecraft/` 下

启动核心采用 CmlLib.Core 4.1.0，已覆盖：

- 读取 Mojang 版本清单（当前列表已包含 26.4.x）
- 下载并安装原版（含自动获取 Mojang Java 运行时）
- 生成启动参数
- 离线账号启动
- 微软账号登录（`CmlLib.Core.Auth.Microsoft`，首次登录会打开 WebView2 授权窗口）
- Fabric / Quilt / Forge / NeoForge 加载器安装
- 仅安装（不启动游戏）
- 记住游戏目录、离线玩家名、内存和加载器选择
- 捕获游戏 stdout/stderr 和退出码
- Modrinth 搜索和下载核心（模组、资源包、光影包）
- 本地内容管理核心（mods / resourcepacks / shaderpacks）
- 实例隔离：`instances/<name>` 使用独立 mods / saves / config，通过目录联接共享 assets、libraries、versions、runtime
- Modrinth `.mrpack` 整合包导入核心
- `.mrpack` 整合包 URL 导入（`ImportFromUrlAsync`）
- 启动参数：窗口尺寸、全屏、服务器快速加入、额外 JVM 参数、手动 Java 路径
- 实例管理：`GetInstances` / `LaunchInstanceAsync` / `DeleteInstance`
- 加载器版本列表：Fabric / Quilt / Forge / NeoForge 可按游戏版本查询并选择具体版本
- Modrinth 整合包：支持按项目 ID / slug / 网页地址选择最新兼容版本并导入
- 本地内容元数据：模组名称、版本、作者、加载器；资源包/光影包描述与 pack_format
- 启动已有实例时保留原加载器和创建时间，不再把实例元数据覆盖成 Vanilla
- CurseForge 资源源：模组、资源包、光影包、整合包搜索与安装
- CurseForge 整合包导入：读取 manifest.json、按 projectID/fileID 下载文件、解压 overrides
- 内容更新检查：本地内容页「检查更新」支持模组、资源包、光影包，按 SHA-512 / CurseForge 指纹识别并逐个更新（模组含必需依赖）

## 0.8.0 使用说明

资源发现右上方的来源下拉可以在 **Modrinth** 与 **CurseForge** 间切换。CurseForge 列表与版本查询通过公共镜像 `api.curse.tools`（无需 API Key）；设置环境变量 `CURSEFORGE_API_KEY` 或构造 `CurseForgeService(apiKey)` 时会改走官方 `api.curseforge.com`。整合包导入页新增「CurseForge 项目」模式，资源发现里的 CurseForge 整合包卡片也会自动跳到该模式。

## 0.15.0 使用说明

「下载资源」不再默认绑定当前实例的游戏版本和加载器：页面上有独立的「按游戏版本筛选」「按加载器筛选」两个可留空筛选项，默认全部版本。每个搜索结果卡片提供「查看详情」；详情页会一次性读取该项目的全部版本（Modrinth 全部版本 / CurseForge 全部分页），显示游戏版本、加载器、发布时间、大小、依赖和发布通道。详情页自带版本/加载器筛选；带版本筛选进入详情时会自动滚动到第一个匹配版本。每个非整合包版本都有「安装此版本」按钮，安装到当前选中的实例/共享目录；整合包详情仅展示版本，导入仍走「导入整合包」页或卡片「去导入」。

「新建独立实例」页现在自包含创建参数：直接在同一页选择 Minecraft 版本、模组加载器、加载器版本（可查询具体版本）和实例名称，不再需要去首页借用「共享目录当前配置」或点「配置版本」。创建后自动启用版本隔离，并沿用全局启动设置（离线账号、内存、分辨率、Java、高级参数）。

本地内容页（模组 / 资源包 / 光影包）的「检查更新」按钮：先选择当前游戏版本（模组还需选择加载器），插件会计算已启用文件的 SHA-512 并调用 Modrinth 更新接口；Modrinth 未命中的文件再计算 CurseForge Murmur2 指纹并调用指纹接口。列出可更新项后点击「更新」下载新版本并清理旧文件。模组会递归安装必需依赖；资源包/光影包会按各自类型目录替换。CurseForge 更新项使用项目数字 ID 重新选择当前游戏版本的最新文件。

更新防护：

- 更新前校验旧文件确实位于当前内容目录，拒绝目录外的路径
- 更新前校验新文件名只包含文件名，不允许子目录或路径穿越
- 新文件名与另一个已有文件冲突时直接中止，不覆盖未知文件
- 覆盖前把旧文件复制到 `<游戏目录>/backups/content-updates/<时间>/<类别>/`
- 更新失败或取消时恢复旧文件，并清理此次产生的新文件；保留备份路径
- 更新列表提供「全部更新」，必须先确认；逐个更新，成功/失败计数，失败不影响其余项目
- 游戏运行或已有任务进行中时不允许更新

界面按使用阶段重新分组并给出每页说明：

- 侧栏分组：启动与实例 / 下载与管理 / 设置与诊断
- 页面名称：启动游戏、实例与版本隔离、下载资源、已安装内容、导入整合包、启动设置、运行日志
- 页面标题下增加一行说明，写明该页负责什么
- 首页新增「版本隔离：已开启 / 未开启」状态标签和说明文字
- 快捷操作「开启版本隔离」引导新建独立实例；「下载资源」说明支持 Modrinth / CurseForge
- 实例页明确区分「共享目录（不启用版本隔离）」与「我的实例（已开启版本隔离）」
- 新建实例页直接选择新实例自己的 Minecraft 版本、加载器、加载器版本和实例名，不再依赖共享目录当前选中的版本

## 0.7.0 使用说明

首页标签显示实际选中的实例、游戏版本和加载器。侧栏、账号、快捷操作等使用 `Assets/Prisms` 的本地立体图标。资源发现提供按类型切换的推荐搜索，只有点击推荐词或搜索时才向资源平台发出请求。启动设置增加内存与分辨率预设，Java 和服务器参数收在「高级启动参数」内。保存后下次启动生效。

右上角的动效按钮会记住选择。系统关闭动画时优先使用静态模式。首页场景在切换页面、横幅滚出视野、最小化或本窗口启动的游戏运行时停播，返回后恢复。升级时完整替换插件包，保留 `data/native/minecraft`。

打开「MC」后，从「启动游戏」选择共享目录、游戏版本和加载器，按需查询具体加载器版本。可以只安装，不会自动启动游戏。要分开管理不同整合包的存档和模组，在「实例管理」里创建实例，或在「导入整合包」里选择本地文件、下载链接或 Modrinth 项目。返回首页选用实例后，资源发现、本地内容和启动都指向同一目录。

「启动设置」可保存离线账号名、最大内存、分辨率、全屏、Java 路径和自动加入服务器信息。额外虚拟机参数每行一个。账号通过原有微软登录组件处理。右下角可随时查看本次运行日志。新版沿用旧设置及游戏目录；安装扩展时请完全退出璃鸢镜，先将旧插件目录备份到 extensions-native 之外，不要移动 data/native/minecraft。

### 之前的核心验证记录

- 支持离线账号、微软账号入口、原版安装、Java 自动获取、启动、日志
- 支持 Fabric / Forge / NeoForge 安装；Quilt 已有代码但测试时 Quilt API 的 TLS 握手失败，需要在网络正常时再验一次
- 整合包导入核心已接入：Modrinth 与 CurseForge 均支持

已做的无界面验证：

- 原版 `1.7.10` 安装 + Java 自动下载 + `BuildProcessAsync`
- `1.20.4` Fabric、Forge、NeoForge 的仅安装流程
- 实际启动 Fabric `1.20.4`（共享目录）：游戏窗口出现、日志持续输出
- 实际启动 Fabric `1.20.4`（`instances/testinst` 独立实例）：补齐 versions 联接后游戏窗口正常出现，独立实例日志写入实例目录
- Modrinth 搜索 `sodium`、下载 `sodium-fabric-0.5.8+mc1.20.4.jar`、SHA-512 校验、禁用/启用切换
- Modrinth 搜索 `iris`，自动递归安装 Sodium 依赖
- 合成 `.mrpack` 导入：`mods/example.jar` 下载并校验，`overrides` + `client-overrides` 解压，实例目录与 metadata 生成
- `.mrpack` URL 导入：通过本地 HTTP 服务下载测试整合包并解压，实例列表读取到元数据
- 加载器版本接口：Fabric / Quilt / Forge / NeoForge（含 1.20.1 旧版 NeoForge）均能查询到版本列表
- 内容元数据：Fabric / Quilt / Forge 合成模组、资源包、光影包均解析出名称/版本/作者/描述
- Modrinth 整合包项目查询与版本筛选：Fabulously Optimized 1.20.4 Fabric 找到 26 个版本；直接 InstallAsync 会被明确拒绝而不是把 .mrpack 丢进 mods
- 启动已有 Fabric 实例时 `LaunchInstanceAsync` 的元数据保留逻辑通过测试
- CurseForge 搜索 `sodium`、`Complementary` 光影、`Fresh Animations` 资源包；下载并校验 `sodium-fabric-0.5.8+mc1.20.4.jar` 成功
- CurseForge 项目短名称解析：`fabulously-optimized` → 项目 ID `396246`，类型 modpack
- Modrinth 更新检查：Sodium 1.20.4 Fabric 的本地 SHA-512 命中项目并判定已是最新；伪造旧文件时可下载最新 Sodium、删除旧 jar
- CurseForge 指纹接口：Sodium `1.20.4 Fabric` jar 的 Murmur2 指纹 `772733899` 精确匹配到项目 `394468` / 文件 `5092261`
- 尚未用真实微软账号完成授权；Quilt 安装尚未在正常网络下确认

## 主程序集成

主程序只通过 `extensions-native/*/extension.json` 扫描本仓库的构建产物，不引用本仓库源码。

## 给正式 UI 的核心 API

### `MinecraftLauncherService`

- `GetVersionsAsync(gameDirectory, ct)`：正式版 + 本地自定义版本
- `LoginMicrosoftAsync(ct)` / `TryRestoreMicrosoftAsync(ct)` / `SignOutMicrosoftAsync(ct)`
- `InstallAndLaunchAsync(gameDirectory, versionName, username, memoryMb, ct, loader, launch, instanceName, loaderVersion)`
  - `loader` 支持 Vanilla / Fabric / Quilt / Forge / NeoForge
  - `launch=false` 只安装
  - `instanceName` 非空时创建/使用 `instances/<name>` 独立实例
  - 末尾还可传 `MinecraftLaunchOptions`：窗口尺寸、全屏、服务器、额外 JVM 参数、Java 路径
- `StopGame()` / `CancelInstall()`
- `ListInstances(gameDirectory)` / `GetInstanceDirectory(gameDirectory, name)`
- `GetInstances(gameDirectory)` / `LaunchInstanceAsync(...)` / `DeleteInstance(...)`
- `GetLoaderVersionsAsync(loader, gameVersion, ct)`：返回 `LoaderVersionInfo(Version, Channel)`，最新在前

### `MinecraftContentService`

- `List(gameDir, kind)`、`SetEnabled(...)`、`Delete(...)`
- `kind`：`Mods` / `ResourcePacks` / `ShaderPacks`
- `MinecraftContentMetadataService.Describe(gameDir, kind, name)`：读取模组/资源包/光影包的标题、版本、ID、作者、描述

### `ModrinthService`

- `SearchAsync(query, projectType, gameVersion, loader, limit, offset, ct)`
- `GetVersionsAsync(projectId, gameVersion, loader, ct)`
- `InstallAsync(gameDirectory, projectId, projectType, gameVersion, loader, ct)`
  - 自动根据项目类型放进 mods / resourcepacks / shaderpacks，校验 SHA-512，递归安装必需依赖
  - 传入 modpack 会明确报错，避免把 `.mrpack` 当模组下载；请改用下面的 `ImportFromModrinthAsync`
- `GetProjectAsync(projectId, ct)`：查询项目信息（类型、标题、slug）

### `CurseForgeService`

- 构造函数 `CurseForgeService(string? apiKey = null)`：不传 key 时默认走公共 Curse.Tools 镜像；传 key 时走官方接口
- `SearchAsync(query, projectType, gameVersion, loader, limit, offset, ct)`：projectType 支持 mod / resourcepack / shader / modpack
- `GetProjectAsync(projectOrSlug, ct)`：支持数字 ID、slug、CurseForge 网页地址
- `GetFilesAsync(projectId, gameVersion, loader, ct)` / `GetFileAsync(projectId, fileId, ct)`
- `InstallAsync(gameDirectory, projectId, projectType, gameVersion, loader, ct)`：懒下载文件，校验 SHA-1/MD5，递归安装必需依赖

### `ModDiscoveryService`

- `SearchAsync(source, query, projectType, gameVersion, loader, limit, offset, ct)`
- `GetVersionsAsync(source, projectId, kind, gameVersion, loader, ct)`
- `InstallAsync(source, gameDirectory, projectId, projectType, gameVersion, loader, ct)`
- `source`：`ModSource.Modrinth` 或 `ModSource.CurseForge`
- `GetAllVersionsAsync(source, projectId, kind, ct)`：不按游戏版本/加载器筛选，读取项目全部版本
- `InstallVersionAsync(source, gameDirectory, projectId, projectType, versionId, ct)`：按版本 ID / CurseForge 文件 ID 安装指定版本，Modrinth 递归必需依赖

### `MinecraftModUpdateService`

- `CheckUpdatesAsync(gameDirectory, gameVersion, loader, ct)` → `ModUpdateCheckResult`（模组）
- `CheckUpdatesAsync(gameDirectory, kind, gameVersion, loader, ct)` → `ModUpdateCheckResult`（`Mods` / `ResourcePacks` / `ShaderPacks`）
  - `CheckedFiles` / `MatchedFiles` / `UpToDateFiles`
  - `Updates`：`ModUpdateInfo(ProjectId, Title, CurrentVersion, LatestVersion, VersionId, LocalPath, NewFileName, DownloadUrl, Size, Sha512)`
  - `UnmatchedFiles`：Modrinth 与 CurseForge 都未命中或没有可用文件的本地模组
- `ApplyUpdateAsync(gameDirectory, update, gameVersion, loader, ct)` / `ApplyUpdateAsync(..., kind, ct)`：安装最新兼容版本及其必需依赖，并在文件名变化时删除旧文件；返回 `BackupPath`，失败会恢复旧文件
- Modrinth 走 SHA-512 哈希更新；CurseForge 走 Murmur2 指纹匹配（去 TAB/LF/CR/空格，seed=1）

### `MinecraftModpackService`

- `ImportAsync(launcher, gameDirectory, mrpackPath, instanceName, progress, ct)`
  - 读取 `modrinth.index.json`
  - 安装声明的基础版本和加载器
  - 下载并校验 files
  - 解压 `overrides` 和 `client-overrides`
  - 返回实例目录、目标版本、加载器版本、已下载文件数和解压数
- `ImportFromUrlAsync(launcher, gameDirectory, url, instanceName, progress, ct)`：下载远程 `.mrpack` 后按同样流程导入
- `ImportFromModrinthAsync(launcher, gameDirectory, projectOrUrl, gameVersion, loader, instanceName, progress, ct)`：按项目 ID / slug / Modrinth 网页地址选择最新兼容 `.mrpack` 并导入
- `ImportFromCurseForgeAsync(launcher, gameDirectory, projectOrUrl, gameVersion, loader, instanceName, progress, ct)`：按项目 ID / slug / CurseForge 网页地址选择整合包，读取 `manifest.json` 下载文件并解压 overrides


## 许可证

本仓库代码采用 **GNU General Public License v3.0 only（GPL-3.0-only）**，完整文本见根目录 `LICENSE`。

第三方组件说明见 `THIRD_PARTY_NOTICES.md`。CmlLib.Core 系列为 MIT 许可；Microsoft Windows App SDK 遵循其自身许可条款。
