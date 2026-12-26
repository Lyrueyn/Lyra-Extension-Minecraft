extern alias NeoForgePkg;
using System.Diagnostics;
using System.Text.Json;
using System.Xml.Linq;
using CmlLib.Core;
using CmlLib.Core.Auth;
using CmlLib.Core.Auth.Microsoft;
using CmlLib.Core.Installers;
using CmlLib.Core.ModLoaders.FabricMC;
using CmlLib.Core.ModLoaders.QuiltMC;
using CmlLib.Core.ProcessBuilder;
using CmlLib.Core.Version;
using CmlLib.Core.VersionMetadata;
using ForgeInstallOptions = CmlLib.Core.Installer.Forge.ForgeInstallOptions;
using ForgeInstaller = CmlLib.Core.Installer.Forge.ForgeInstaller;
using NeoForgeInstallOptions = NeoForgePkg::CmlLib.Core.Installer.NeoForge.Installers.NeoForgeInstallOptions;
using NeoForgeInstaller = NeoForgePkg::CmlLib.Core.Installer.NeoForge.NeoForgeInstaller;

namespace LyraMinecraft;

public sealed record MinecraftVersionInfo(string Name, string Type, DateTimeOffset ReleaseTime, bool Installed);
public enum MinecraftLoaderKind { Vanilla, Fabric, Quilt, Forge, NeoForge }
public sealed class MinecraftLaunchOptions
{
    public int Width { get; set; } = 1280;
    public int Height { get; set; } = 720;
    public bool FullScreen { get; set; }
    public string? ServerIp { get; set; }
    public int ServerPort { get; set; } = 25565;
    public string? JavaPath { get; set; }
    public List<string> ExtraJvmArgs { get; set; } = new();
}

public sealed record MinecraftInstanceInfo(string Name, string Directory, string Version, string Loader, string LoaderVersion, string CreatedAt);
public sealed record LoaderVersionInfo(string Version, string Channel);

/// <summary>
/// 启动核心：不依赖任何 WinUI 类型，后续 UI 可以完全替换而不动这一层。
/// </summary>
public sealed class MinecraftLauncherService
{
    private Process? _gameProcess;
    private CancellationTokenSource? _operationCts;
    private MSession? _microsoftSession;
    private JELoginHandler? _loginHandler;
    private long _lastFileTick;
    private long _lastByteTick;

    public event Action<string>? StatusChanged;
    public event Action<string>? LogReceived;
    public event Action<double, string>? ProgressChanged;
    public event Action<int?>? GameExited;

    public bool IsGameRunning => _gameProcess is { HasExited: false };
    public bool HasMicrosoftAccount => _microsoftSession != null;
    public string? MicrosoftAccountName => _microsoftSession?.Username;

    public static MinecraftPath CreatePath(string gameDirectory)
    {
        string full = Path.GetFullPath(gameDirectory);
        Directory.CreateDirectory(full);
        return new MinecraftPath(full);
    }

    public async Task<IReadOnlyList<MinecraftVersionInfo>> GetVersionsAsync(string gameDirectory, CancellationToken ct)
    {
        var path = CreatePath(gameDirectory);
        var launcher = new MinecraftLauncher(path);
        var versions = await launcher.GetAllVersionsAsync(ct);
        var list = new List<MinecraftVersionInfo>();
        foreach (var v in versions)
        {
            MVersionType type;
            try { type = v.GetVersionType(); } catch { continue; }
            // 第一版先显示正式版和本地自定义/已安装版本；快照可以后续加开关。
            if (type != MVersionType.Release && type != MVersionType.Custom) continue;
            string localDir = Path.Combine(path.Versions, v.Name);
            list.Add(new MinecraftVersionInfo(v.Name, v.Type ?? "", v.ReleaseTime,
                Directory.Exists(localDir) && File.Exists(Path.Combine(localDir, v.Name + ".json"))));
        }
        return list.OrderByDescending(x => x.Installed)
            .ThenByDescending(x => x.ReleaseTime)
            .ThenByDescending(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .Take(150)
            .ToList();
    }

    public async Task<string> LoginMicrosoftAsync(CancellationToken ct)
    {
        StatusChanged?.Invoke("正在打开微软登录窗口…");
        _loginHandler = JELoginHandlerBuilder.BuildDefault();
        var session = await _loginHandler.AuthenticateInteractively(ct);
        if (session == null || string.IsNullOrWhiteSpace(session.Username))
            throw new InvalidOperationException("微软账号登录没有返回有效会话。");
        _microsoftSession = session;
        StatusChanged?.Invoke("微软账号已登录：" + session.Username);
        return session.Username;
    }

    public async Task<string?> TryRestoreMicrosoftAsync(CancellationToken ct)
    {
        try
        {
            _loginHandler ??= JELoginHandlerBuilder.BuildDefault();
            var session = await _loginHandler.AuthenticateSilently(ct);
            if (session != null && !string.IsNullOrWhiteSpace(session.Username))
            {
                _microsoftSession = session;
                StatusChanged?.Invoke("已恢复微软账号：" + session.Username);
                return session.Username;
            }
        }
        catch
        {
            // 没有保存的账号或令牌已过期；保持离线模式，不弹出登录窗口。
        }
        return null;
    }

    public async Task SignOutMicrosoftAsync(CancellationToken ct = default)
    {
        try { if (_loginHandler != null) await _loginHandler.Signout(ct); } catch { }
        _microsoftSession = null;
        StatusChanged?.Invoke("已退出微软账号，将使用离线账号。");
    }

    public async Task<string> InstallAndLaunchAsync(string gameDirectory, string versionName, string username,
        int memoryMb, CancellationToken ct, MinecraftLoaderKind loader = MinecraftLoaderKind.Vanilla, bool launch = true,
        string? instanceName = null, string? loaderVersion = null, MinecraftLaunchOptions? launchOptions = null)
    {
        if (string.IsNullOrWhiteSpace(versionName)) throw new InvalidOperationException("请先选择游戏版本");
        if (string.IsNullOrWhiteSpace(username)) throw new InvalidOperationException("请填写玩家名");
        if (memoryMb < 512) throw new InvalidOperationException("内存至少 512 MB");

        _operationCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = _operationCts.Token;
        var path = CreatePath(gameDirectory);
        var launcher = new MinecraftLauncher(path);
        StatusChanged?.Invoke("读取版本信息…");

        string targetVersion = versionName;
        if (loader != MinecraftLoaderKind.Vanilla)
        {
            token.ThrowIfCancellationRequested();
            targetVersion = await InstallLoaderAsync(launcher, path, versionName, loader, token, loaderVersion);
            StatusChanged?.Invoke("加载器已生成版本：" + targetVersion + "，检查游戏文件…");
        }

        var version = await launcher.GetVersionAsync(targetVersion, token);
        StatusChanged?.Invoke("检查并安装游戏文件…");

        var fileProgress = new InlineProgress<InstallerProgressChangedEventArgs>(e =>
        {
            long now = Environment.TickCount64;
            if (now - Interlocked.Read(ref _lastFileTick) < 200) return;
            Interlocked.Exchange(ref _lastFileTick, now);
            string text = e.TotalTasks > 0 ? $"{e.ProgressedTasks}/{e.TotalTasks}  {e.Name}" : (e.Name ?? "");
            double ratio = e.TotalTasks > 0 ? e.ProgressedTasks / (double)e.TotalTasks : 0;
            ProgressChanged?.Invoke(Math.Clamp(ratio, 0, 1), text);
        });
        var byteProgress = new InlineProgress<ByteProgress>(e =>
        {
            long now = Environment.TickCount64;
            if (now - Interlocked.Read(ref _lastByteTick) < 150) return;
            Interlocked.Exchange(ref _lastByteTick, now);
            long total = Math.Max(e.TotalBytes, 1);
            ProgressChanged?.Invoke(Math.Clamp(e.ProgressedBytes / total, 0, 1),
                $"下载 {e.ProgressedBytes / 1048576.0:0.0}/{total / 1048576.0:0.0} MB");
        });

        await InstallWithRetryAsync(launcher, version, fileProgress, byteProgress, token);
        token.ThrowIfCancellationRequested();

        MinecraftPath? instancePath = null;
        if (!string.IsNullOrWhiteSpace(instanceName))
        {
            instancePath = PrepareInstance(path, instanceName!, targetVersion, loader, loaderVersion);
        }

        if (!launch)
        {
            StatusChanged?.Invoke("安装完成：" + targetVersion + "（未启动游戏）");
            return targetVersion;
        }

        var lo = launchOptions ?? new MinecraftLaunchOptions();
        string? javaPath = !string.IsNullOrWhiteSpace(lo.JavaPath)
            ? lo.JavaPath
            : launcher.GetJavaPath(version) ?? launcher.GetDefaultJavaPath();
        if (string.IsNullOrWhiteSpace(javaPath))
            throw new InvalidOperationException("没有找到可用的 Java 运行时；Mojang Java 下载可能在下载阶段失败了。");

        StatusChanged?.Invoke("构建启动参数，准备启动 " + targetVersion + "…");
        var option = new MLaunchOption
        {
            Session = _microsoftSession ?? MSession.CreateOfflineSession(username.Trim()),
            JavaPath = javaPath,
            MaximumRamMb = memoryMb,
            MinimumRamMb = Math.Min(512, memoryMb / 2),
            ScreenWidth = Math.Max(320, lo.Width),
            ScreenHeight = Math.Max(240, lo.Height),
            FullScreen = lo.FullScreen,
            GameLauncherName = "Lyra Viewer",
            GameLauncherVersion = "0.1.0",
            Path = instancePath,
        };
        if (!string.IsNullOrWhiteSpace(lo.ServerIp))
        {
            option.ServerIp = lo.ServerIp.Trim();
            option.ServerPort = Math.Clamp(lo.ServerPort, 1, 65535);
        }
        if (lo.ExtraJvmArgs.Count > 0)
            option.ExtraJvmArguments = lo.ExtraJvmArgs
                .Where(a => !string.IsNullOrWhiteSpace(a))
                .Select(a => new MArgument(a.Trim()))
                .ToList();
        Process process = await launcher.BuildProcessAsync(targetVersion, option, token);
        token.ThrowIfCancellationRequested();
        AttachGameProcess(process);
        string accountLabel = _microsoftSession != null ? "微软账号：" + _microsoftSession.Username : "离线账号：" + username.Trim();
        StatusChanged?.Invoke("正在启动 Minecraft " + targetVersion + "（" + accountLabel + "）…");
        try { process.Start(); }
        catch { _gameProcess = null; process.Dispose(); throw; }
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        StatusChanged?.Invoke("Minecraft " + targetVersion + " 已启动，可在「运行日志」查看输出。");
        return targetVersion;
    }

    private async Task<string> InstallLoaderAsync(MinecraftLauncher launcher, MinecraftPath path,
        string gameVersion, MinecraftLoaderKind loader, CancellationToken ct, string? loaderVersion = null)
    {
        var http = new HttpClient();
        switch (loader)
        {
            case MinecraftLoaderKind.Fabric:
            {
                StatusChanged?.Invoke("正在安装 Fabric…");
                var installer = new FabricInstaller(http);
                var installed = await RetryLoaderAsync(() => string.IsNullOrWhiteSpace(loaderVersion)
                    ? installer.Install(gameVersion, path)
                    : installer.Install(gameVersion, loaderVersion!, path), ct);
                if (string.IsNullOrWhiteSpace(installed)) throw new InvalidOperationException("Fabric 安装没有返回版本名。");
                return installed;
            }
            case MinecraftLoaderKind.Quilt:
            {
                StatusChanged?.Invoke("正在安装 Quilt…");
                var installer = new QuiltInstaller(http);
                var installed = await RetryLoaderAsync(() => string.IsNullOrWhiteSpace(loaderVersion)
                    ? installer.Install(gameVersion, path)
                    : installer.Install(gameVersion, loaderVersion!, path), ct);
                if (string.IsNullOrWhiteSpace(installed)) throw new InvalidOperationException("Quilt 安装没有返回版本名。");
                return installed;
            }
            case MinecraftLoaderKind.Forge:
            {
                string? javaPath = await EnsureBaseAndJavaAsync(launcher, gameVersion, ct);
                StatusChanged?.Invoke("正在安装 Forge（会下载 Forge 安装器并运行它）…");
                var options = new ForgeInstallOptions
                {
                    JavaPath = javaPath,
                    FileProgress = MakeFileProgress(),
                    ByteProgress = MakeByteProgress(),
                    InstallerOutput = new InlineProgress<string>(line => LogReceived?.Invoke("[forge] " + line)),
                    CancellationToken = ct,
                };
                var forgeInstaller = new ForgeInstaller(launcher);
                var installed = await RetryLoaderAsync(() => string.IsNullOrWhiteSpace(loaderVersion)
                    ? forgeInstaller.Install(gameVersion, options)
                    : forgeInstaller.Install(gameVersion, loaderVersion!, options), ct);
                if (string.IsNullOrWhiteSpace(installed)) throw new InvalidOperationException("Forge 安装没有返回版本名。");
                return installed;
            }
            case MinecraftLoaderKind.NeoForge:
            {
                string? javaPath = await EnsureBaseAndJavaAsync(launcher, gameVersion, ct);
                StatusChanged?.Invoke("正在安装 NeoForge（会下载 NeoForge 安装器并运行它）…");
                var options = new NeoForgeInstallOptions
                {
                    JavaPath = javaPath,
                    FileProgress = MakeFileProgress(),
                    ByteProgress = MakeByteProgress(),
                    InstallerOutput = new InlineProgress<string>(line => LogReceived?.Invoke("[neoforge] " + line)),
                    CancellationToken = ct,
                };
                var neoInstaller = new NeoForgeInstaller(launcher);
                var installed = await RetryLoaderAsync(() => string.IsNullOrWhiteSpace(loaderVersion)
                    ? neoInstaller.Install(gameVersion, options)
                    : neoInstaller.Install(gameVersion, loaderVersion!, options), ct);
                if (string.IsNullOrWhiteSpace(installed)) throw new InvalidOperationException("NeoForge 安装没有返回版本名。");
                return installed;
            }
            default:
                return gameVersion;
        }
    }

    private async Task<string?> EnsureBaseAndJavaAsync(MinecraftLauncher launcher, string gameVersion, CancellationToken ct)
    {
        StatusChanged?.Invoke("准备原版文件与 Java 运行时（安装器需要 Java）…");
        var baseVersion = await launcher.GetVersionAsync(gameVersion, ct);
        await InstallWithRetryAsync(launcher, baseVersion, MakeFileProgress(), MakeByteProgress(), ct);
        return launcher.GetJavaPath(baseVersion) ?? launcher.GetDefaultJavaPath();
    }

    private static async Task<T> RetryLoaderAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        Exception? last = null;
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            try { return await action(); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                last = ex;
                if (attempt < 3) await Task.Delay(1200 * attempt, ct);
            }
        }
        throw last ?? new InvalidOperationException("加载器安装失败");
    }

    private static async Task InstallWithRetryAsync(MinecraftLauncher launcher, IVersion version,
        IProgress<InstallerProgressChangedEventArgs> fileProgress, IProgress<ByteProgress> byteProgress,
        CancellationToken ct)
    {
        Exception? last = null;
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                await launcher.InstallAsync(version, fileProgress, byteProgress, ct);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                last = ex;
                if (attempt < 3) await Task.Delay(1000 * attempt, ct);
            }
        }
        throw last ?? new InvalidOperationException("安装失败");
    }

    public static string GetInstanceDirectory(string gameDirectory, string instanceName) =>
        Path.Combine(Path.GetFullPath(gameDirectory), "instances", SanitizeInstanceName(instanceName));

    public static string SanitizeInstanceName(string name)
    {
        string cleaned = new string((name ?? "").Trim().Select(ch =>
            Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch).ToArray()).Trim('.', ' ');
        if (cleaned.Length > 64) cleaned = cleaned[..64];
        return string.IsNullOrWhiteSpace(cleaned) ? "instance" : cleaned;
    }

    public static IReadOnlyList<string> ListInstances(string gameDirectory)
    {
        string root = Path.Combine(Path.GetFullPath(gameDirectory), "instances");
        if (!Directory.Exists(root)) return Array.Empty<string>();
        return Directory.GetDirectories(root)
            .Select(Path.GetFileName)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n!)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static IReadOnlyList<MinecraftInstanceInfo> GetInstances(string gameDirectory)
    {
        string root = Path.Combine(Path.GetFullPath(gameDirectory), "instances");
        if (!Directory.Exists(root)) return Array.Empty<MinecraftInstanceInfo>();
        var result = new List<MinecraftInstanceInfo>();
        foreach (string dir in Directory.GetDirectories(root))
        {
            try
            {
                string metaPath = Path.Combine(dir, "instance.json");
                if (!File.Exists(metaPath)) continue;
                using var doc = JsonDocument.Parse(File.ReadAllText(metaPath));
                var r = doc.RootElement;
                result.Add(new MinecraftInstanceInfo(
                    GetJsonString(r, "name", Path.GetFileName(dir)),
                    dir,
                    GetJsonString(r, "version", ""),
                    GetJsonString(r, "loader", "Vanilla"),
                    GetJsonString(r, "loaderVersion", ""),
                    GetJsonString(r, "createdAt", "")));
            }
            catch { }
        }
        return result.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<string> LaunchInstanceAsync(string gameDirectory, string instanceName, string username,
        int memoryMb, CancellationToken ct, MinecraftLaunchOptions? launchOptions = null)
    {
        string safe = SanitizeInstanceName(instanceName);
        var info = GetInstances(gameDirectory).FirstOrDefault(i =>
            string.Equals(i.Name, safe, StringComparison.OrdinalIgnoreCase));
        if (info == null || string.IsNullOrWhiteSpace(info.Version))
            throw new InvalidOperationException("实例不存在或缺少版本信息：" + instanceName);
        // 版本文件与加载器已经在共享目录里安装好，这里按已安装版本启动，并保留实例隔离目录。
        return await InstallAndLaunchAsync(gameDirectory, info.Version, username, memoryMb, ct,
            MinecraftLoaderKind.Vanilla, launch: true, instanceName: safe, launchOptions: launchOptions);
    }

    public static bool DeleteInstance(string gameDirectory, string instanceName)
    {
        string root = Path.Combine(Path.GetFullPath(gameDirectory), "instances");
        string dir = GetInstanceDirectory(gameDirectory, instanceName);
        if (!dir.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase))
            return false;
        try
        {
            if (!Directory.Exists(dir)) return true;
            foreach (string sub in new[] { "assets", "libraries", "versions", "runtime" })
            {
                string link = Path.Combine(dir, sub);
                try
                {
                    var di = new DirectoryInfo(link);
                    if (di.Exists && (di.Attributes & FileAttributes.ReparsePoint) != 0)
                        Directory.Delete(link); // 只删除目录联接本身，不碰共享目标
                }
                catch { }
            }
            Directory.Delete(dir, recursive: true);
            return true;
        }
        catch { return false; }
    }

    /// <summary>查询某个加载器对指定 Minecraft 版本可用的版本列表（最新在前）。</summary>
    public async Task<IReadOnlyList<LoaderVersionInfo>> GetLoaderVersionsAsync(MinecraftLoaderKind loader,
        string gameVersion, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(gameVersion)) return Array.Empty<LoaderVersionInfo>();
        if (loader == MinecraftLoaderKind.Vanilla) return Array.Empty<LoaderVersionInfo>();
        string mc = gameVersion.Trim();
        try
        {
            if (loader is MinecraftLoaderKind.Fabric or MinecraftLoaderKind.Quilt)
            {
                string baseUrl = loader == MinecraftLoaderKind.Fabric
                    ? "https://meta.fabricmc.net/v2/versions/loader/"
                    : "https://meta.quiltmc.org/v3/versions/loader/";
                byte[] bytes = await HttpGetBytesAsync(baseUrl + Uri.EscapeDataString(mc), ct);
                using var doc = JsonDocument.Parse(bytes);
                var result = new List<LoaderVersionInfo>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in doc.RootElement.EnumerateArray())
                    {
                        if (!item.TryGetProperty("loader", out var l) || l.ValueKind != JsonValueKind.Object) continue;
                        string version = GetJsonString(l, "version");
                        if (string.IsNullOrWhiteSpace(version) || !seen.Add(version)) continue;
                        string lower = version.ToLowerInvariant();
                        string channel = lower.Contains("beta") ? "beta"
                            : (lower.Contains("alpha") || lower.Contains("snapshot")) ? "alpha" : "stable";
                        result.Add(new LoaderVersionInfo(version, channel));
                    }
                }
                return result;
            }
            if (loader == MinecraftLoaderKind.Forge)
            {
                var versions = await GetMavenVersionsAsync(
                    "https://maven.minecraftforge.net/net/minecraftforge/forge/maven-metadata.xml", ct);
                string prefix = mc + "-";
                return versions
                    .Where(v => v.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    .Select(v => new LoaderVersionInfo(v[prefix.Length..], ChannelOf(v)))
                    .DistinctBy(v => v.Version)
                    .Reverse()
                    .ToList();
            }
            // NeoForge 1.20.1 是旧 net.neoforged:forge 坐标；之后是 neoforge 坐标，版本号按 MC 版本重排（1.20.4→20.4.x）。
            if (mc == "1.20.1")
            {
                var legacy = await GetMavenVersionsAsync(
                    "https://maven.neoforged.net/releases/net/neoforged/forge/maven-metadata.xml", ct);
                string prefix = mc + "-";
                return legacy.Where(v => v.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    .Select(v => new LoaderVersionInfo(v[prefix.Length..], ChannelOf(v)))
                    .DistinctBy(v => v.Version).Reverse().ToList();
            }
            var neo = await GetMavenVersionsAsync(
                "https://maven.neoforged.net/releases/net/neoforged/neoforge/maven-metadata.xml", ct);
            string neoPrefix = mc.StartsWith("1.", StringComparison.Ordinal) ? mc[2..] + "." : mc + ".";
            return neo.Where(v => v.StartsWith(neoPrefix, StringComparison.OrdinalIgnoreCase))
                .Select(v => new LoaderVersionInfo(v, ChannelOf(v)))
                .DistinctBy(v => v.Version).Reverse().ToList();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogReceived?.Invoke("查询加载器版本失败：" + ex.Message);
            throw new HttpRequestException("查询加载器版本失败：" + ex.Message, ex);
        }
    }

    private static string ChannelOf(string version)
    {
        string lower = version.ToLowerInvariant();
        if (lower.Contains("beta")) return "beta";
        if (lower.Contains("alpha") || lower.Contains("snapshot")) return "alpha";
        return "stable";
    }

    private static async Task<List<string>> GetMavenVersionsAsync(string url, CancellationToken ct)
    {
        byte[] bytes = await HttpGetBytesAsync(url, ct);
        using var stream = new MemoryStream(bytes);
        var doc = XDocument.Load(stream);
        return doc.Descendants("version").Select(x => x.Value.Trim()).Where(v => v.Length > 0).ToList();
    }

    private static async Task<byte[]> HttpGetBytesAsync(string url, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(40) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("LyraViewer/0.1.0 (https://github.com/Lyrueyn/Lyra-Viewer)");
        Exception? last = null;
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                using var resp = await http.GetAsync(url, ct);
                resp.EnsureSuccessStatusCode();
                return await resp.Content.ReadAsByteArrayAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                last = ex;
                if (attempt < 3) await Task.Delay(800 * attempt, ct);
            }
        }
        throw last ?? new HttpRequestException("请求失败");
    }

    private static string GetJsonString(JsonElement element, string name, string fallback = "") =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? fallback
            : fallback;

    private MinecraftPath PrepareInstance(MinecraftPath shared, string instanceName, string versionName,
        MinecraftLoaderKind loader, string? loaderVersion)
    {
        string dir = GetInstanceDirectory(shared.BasePath, instanceName);
        Directory.CreateDirectory(dir);
        foreach (string sub in new[] { "mods", "resourcepacks", "shaderpacks", "saves", "config" })
            Directory.CreateDirectory(Path.Combine(dir, sub));
        EnsureJunction(Path.Combine(dir, "assets"), shared.Assets);
        EnsureJunction(Path.Combine(dir, "libraries"), shared.Library);
        EnsureJunction(Path.Combine(dir, "versions"), shared.Versions);
        try
        {
            if (Directory.Exists(shared.Runtime))
                EnsureJunction(Path.Combine(dir, "runtime"), shared.Runtime);
        }
        catch { }
        try
        {
            string metaPath = Path.Combine(dir, "instance.json");
            string? oldVersion = null, oldLoader = null, oldLoaderVersion = null, oldCreated = null;
            if (File.Exists(metaPath))
            {
                try
                {
                    using var old = JsonDocument.Parse(File.ReadAllText(metaPath));
                    oldVersion = GetJsonString(old.RootElement, "version");
                    oldLoader = GetJsonString(old.RootElement, "loader");
                    oldLoaderVersion = GetJsonString(old.RootElement, "loaderVersion");
                    oldCreated = GetJsonString(old.RootElement, "createdAt");
                }
                catch { }
            }
            // 启动已有实例时 InstallAndLaunchAsync 只知道目标版本、不知道它原来的加载器；
            // 版本没变就保留原加载器/创建时间，否则会把 Forge/Fabric 实例元数据覆盖成 Vanilla。
            bool sameVersion = !string.IsNullOrWhiteSpace(oldVersion) && oldVersion == versionName;
            var meta = new
            {
                name = Path.GetFileName(dir),
                version = versionName,
                loader = sameVersion && !string.IsNullOrWhiteSpace(oldLoader) ? oldLoader : loader.ToString(),
                loaderVersion = sameVersion && !string.IsNullOrWhiteSpace(oldLoaderVersion)
                    ? oldLoaderVersion : loaderVersion ?? "",
                createdAt = sameVersion && !string.IsNullOrWhiteSpace(oldCreated)
                    ? oldCreated : DateTimeOffset.Now.ToString("O"),
            };
            File.WriteAllText(metaPath, JsonSerializer.Serialize(meta,
                new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
        LogReceived?.Invoke("实例目录已准备：" + dir);
        return new MinecraftPath(dir);
    }

    private void EnsureJunction(string link, string target)
    {
        if (Directory.Exists(link) || File.Exists(link)) return;
        if (!Directory.Exists(target)) return;
        try
        {
            var psi = new ProcessStartInfo("cmd.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add("/c");
            psi.ArgumentList.Add("mklink");
            psi.ArgumentList.Add("/J");
            psi.ArgumentList.Add(link);
            psi.ArgumentList.Add(target);
            using var p = Process.Start(psi);
            if (p == null) return;
            p.WaitForExit(5000);
            if (p.ExitCode != 0)
                LogReceived?.Invoke("创建目录联接失败：" + link + " -> " + target + " (" + p.ExitCode + ")");
        }
        catch (Exception ex)
        {
            LogReceived?.Invoke("创建目录联接异常：" + ex.Message);
        }
    }

    private IProgress<InstallerProgressChangedEventArgs> MakeFileProgress() => new InlineProgress<InstallerProgressChangedEventArgs>(e =>
    {
        long now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _lastFileTick) < 200) return;
        Interlocked.Exchange(ref _lastFileTick, now);
        string text = e.TotalTasks > 0 ? $"{e.ProgressedTasks}/{e.TotalTasks}  {e.Name}" : (e.Name ?? "");
        double ratio = e.TotalTasks > 0 ? e.ProgressedTasks / (double)e.TotalTasks : 0;
        ProgressChanged?.Invoke(Math.Clamp(ratio, 0, 1), text);
    });

    private IProgress<ByteProgress> MakeByteProgress() => new InlineProgress<ByteProgress>(e =>
    {
        long now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _lastByteTick) < 150) return;
        Interlocked.Exchange(ref _lastByteTick, now);
        long total = Math.Max(e.TotalBytes, 1);
        ProgressChanged?.Invoke(Math.Clamp(e.ProgressedBytes / total, 0, 1),
            $"下载 {e.ProgressedBytes / 1048576.0:0.0}/{total / 1048576.0:0.0} MB");
    });

    private void AttachGameProcess(Process process)
    {
        try
        {
            process.StartInfo.UseShellExecute = false;
            process.StartInfo.RedirectStandardOutput = true;
            process.StartInfo.RedirectStandardError = true;
            process.StartInfo.CreateNoWindow = true;
        }
        catch { }
        process.EnableRaisingEvents = true;
        process.OutputDataReceived += (_, e) => { if (e.Data != null) LogReceived?.Invoke(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) LogReceived?.Invoke("[stderr] " + e.Data); };
        process.Exited += (_, _) =>
        {
            int? code = null;
            try { code = process.ExitCode; } catch { }
            GameExited?.Invoke(code);
            StatusChanged?.Invoke("Minecraft 已退出" + (code.HasValue ? "，退出码 " + code.Value : ""));
            if (ReferenceEquals(_gameProcess, process)) _gameProcess = null;
        };
        _gameProcess = process;
    }

    public void CancelInstall()
    {
        try { _operationCts?.Cancel(); } catch { }
    }

    public void StopGame()
    {
        try
        {
            if (_gameProcess is { HasExited: false })
            {
                _gameProcess.Kill(entireProcessTree: true);
                StatusChanged?.Invoke("已请求结束 Minecraft 进程。");
            }
        }
        catch (Exception ex)
        {
            LogReceived?.Invoke("停止游戏失败：" + ex.Message);
        }
    }

    public void Dispose()
    {
        try { _operationCts?.Cancel(); } catch { }
    }

    private sealed class InlineProgress<T> : IProgress<T>
    {
        private readonly Action<T> _action;
        public InlineProgress(Action<T> action) => _action = action;
        public void Report(T value) => _action(value);
    }
}
