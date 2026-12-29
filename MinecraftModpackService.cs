using System.IO.Compression;
using System.Text.Json;

namespace LyraMinecraft;

public sealed record ModpackProgress(string Stage, double Ratio, string Detail);

public sealed record ModpackImportResult(
    string InstanceName, string InstanceDirectory, string BaseVersion, string Loader,
    string LoaderVersion, string VersionName, int DownloadedFiles, int ExtractedOverrides);

/// <summary>导入 Modrinth .mrpack：解析依赖、安装加载器、下载文件、校验哈希、解压 overrides。</summary>
public sealed class MinecraftModpackService
{
    private static readonly HttpClient Http = CreateHttp();

    private static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("LyraViewer/0.1.0 (https://github.com/Lyrueyn/Lyra-Viewer)");
        return http;
    }

    public async Task<ModpackImportResult> ImportAsync(MinecraftLauncherService launcher, string gameDirectory,
        string mrpackPath, string? instanceName = null, IProgress<ModpackProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (!File.Exists(mrpackPath)) throw new FileNotFoundException("整合包文件不存在", mrpackPath);
        using var archive = ZipFile.OpenRead(mrpackPath);
        var indexEntry = archive.GetEntry("modrinth.index.json")
            ?? throw new InvalidDataException("不是有效的 Modrinth 整合包：缺少 modrinth.index.json");
        using var indexStream = indexEntry.Open();
        using var doc = await JsonDocument.ParseAsync(indexStream, cancellationToken: ct);
        var root = doc.RootElement;
        string packName = GetString(root, "name");
        string versionId = GetString(root, "versionId");
        if (!root.TryGetProperty("dependencies", out var deps) || deps.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("整合包缺少 dependencies。");
        string minecraft = GetString(deps, "minecraft");
        if (string.IsNullOrWhiteSpace(minecraft))
            throw new InvalidDataException("整合包没有声明 minecraft 版本。");

        MinecraftLoaderKind loader = MinecraftLoaderKind.Vanilla;
        string loaderVersion = "";
        foreach (string key in new[] { "fabric-loader", "quilt-loader", "neoforge", "forge" })
        {
            string value = GetString(deps, key);
            if (string.IsNullOrWhiteSpace(value)) continue;
            loader = key switch
            {
                "fabric-loader" => MinecraftLoaderKind.Fabric,
                "quilt-loader" => MinecraftLoaderKind.Quilt,
                "neoforge" => MinecraftLoaderKind.NeoForge,
                "forge" => MinecraftLoaderKind.Forge,
                _ => MinecraftLoaderKind.Vanilla,
            };
            loaderVersion = value;
            break;
        }
        if (loader == MinecraftLoaderKind.NeoForge && string.IsNullOrWhiteSpace(loaderVersion))
        {
            // 某些旧格式使用 neoforge 字段；保留空值由 CmlLib 选择最新版本。
        }

        string safeName = MinecraftLauncherService.SanitizeInstanceName(instanceName ?? packName);
        string instanceDir = MinecraftLauncherService.GetInstanceDirectory(gameDirectory, safeName);
        if (Directory.Exists(instanceDir) && Directory.EnumerateFileSystemEntries(instanceDir).Any())
            throw new InvalidOperationException("实例已存在且不是空目录：" + safeName);

        progress?.Report(new ModpackProgress("准备加载器", 0, loader + (string.IsNullOrWhiteSpace(loaderVersion) ? "" : " " + loaderVersion)));
        string targetVersion = await launcher.InstallAndLaunchAsync(gameDirectory, minecraft, "Player", 2048,
            ct, loader, launch: false, instanceName: safeName, loaderVersion: string.IsNullOrWhiteSpace(loaderVersion) ? null : loaderVersion);
        instanceDir = MinecraftLauncherService.GetInstanceDirectory(gameDirectory, safeName);

        int downloaded = 0;
        var files = root.TryGetProperty("files", out var farr) && farr.ValueKind == JsonValueKind.Array
            ? farr.EnumerateArray().ToList()
            : new List<JsonElement>();
        for (int i = 0; i < files.Count; i++)
        {
            var f = files[i];
            if (f.TryGetProperty("env", out var env) && env.TryGetProperty("client", out var client) &&
                client.ValueKind == JsonValueKind.String && client.GetString() == "unsupported")
                continue;
            string path = GetString(f, "path");
            if (string.IsNullOrWhiteSpace(path)) throw new InvalidDataException("整合包文件路径为空。");
            string target = SafeCombine(instanceDir, path);
            string url = "";
            if (f.TryGetProperty("downloads", out var downloads) && downloads.ValueKind == JsonValueKind.Array)
                foreach (var d in downloads.EnumerateArray())
                    if (d.ValueKind == JsonValueKind.String && Uri.TryCreate(d.GetString(), UriKind.Absolute, out var uri) &&
                        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                    { url = d.GetString()!; break; }
            if (string.IsNullOrWhiteSpace(url)) throw new InvalidDataException("整合包文件没有可用下载地址：" + path);

            string sha512 = "", sha1 = "";
            if (f.TryGetProperty("hashes", out var hashes))
            {
                sha512 = GetString(hashes, "sha512");
                sha1 = GetString(hashes, "sha1");
            }
            bool valid = false;
            if (File.Exists(target))
            {
                string h512 = MinecraftContentService.HashFile(target, sha512: true);
                string h1 = MinecraftContentService.HashFile(target, sha512: false);
                valid = (string.IsNullOrEmpty(sha512) || h512.Equals(sha512, StringComparison.OrdinalIgnoreCase)) &&
                        (string.IsNullOrEmpty(sha1) || h1.Equals(sha1, StringComparison.OrdinalIgnoreCase));
            }
            if (!valid) await DownloadAsync(url, target, sha512, sha1, ct);
            downloaded++;
            progress?.Report(new ModpackProgress("下载文件", files.Count > 0 ? (i + 1.0) / files.Count : 1,
                Path.GetFileName(path)));
        }

        int overrides = ExtractOverrides(archive, instanceDir, "overrides") +
                        ExtractOverrides(archive, instanceDir, "client-overrides");
        progress?.Report(new ModpackProgress("完成", 1, packName));
        return new ModpackImportResult(safeName, instanceDir, minecraft, loader.ToString(), loaderVersion,
            targetVersion, downloaded, overrides);
    }

    public async Task<ModpackImportResult> ImportFromUrlAsync(MinecraftLauncherService launcher,
        string gameDirectory, string url, string? instanceName = null, IProgress<ModpackProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new InvalidOperationException("整合包地址必须是 http:// 或 https://");
        string temp = Path.Combine(Path.GetTempPath(), "lyra_modpack_" + Guid.NewGuid().ToString("N") + ".mrpack");
        try
        {
            progress?.Report(new ModpackProgress("下载整合包", 0, uri.Host));
            await DownloadAsync(url, temp, "", "", ct);
            return await ImportAsync(launcher, gameDirectory, temp, instanceName, progress, ct);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }

    /// <summary>从 Modrinth 项目（ID / slug / 网页地址）选择最新兼容的 .mrpack 并导入实例。</summary>
    public async Task<ModpackImportResult> ImportFromModrinthAsync(MinecraftLauncherService launcher,
        string gameDirectory, string projectOrUrl, string? gameVersion = null,
        MinecraftLoaderKind? loader = null, string? instanceName = null,
        IProgress<ModpackProgress>? progress = null, CancellationToken ct = default)
    {
        string projectId = projectOrUrl.Trim();
        if (Uri.TryCreate(projectId, UriKind.Absolute, out var uri) &&
            (uri.Host.EndsWith("modrinth.com", StringComparison.OrdinalIgnoreCase)))
        {
            var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            // modrinth.com/<类型>/<slug>[/version/<版本id>]；类型包括 modpack/mod/resourcepack/shader 等。
            int skip = segments.Length > 1 ? 1 : 0;
            projectId = segments.Length > skip ? segments[skip] : projectId;
        }
        if (string.IsNullOrWhiteSpace(projectId)) throw new InvalidOperationException("Modrinth 项目 ID 为空。");
        var modrinth = new ModrinthService();
        progress?.Report(new ModpackProgress("查询整合包", 0, projectId));
        var project = await modrinth.GetProjectAsync(projectId, ct)
            ?? throw new InvalidOperationException("没有找到 Modrinth 项目：" + projectId);
        if (!string.Equals(project.ProjectType, "modpack", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(project.Title + " 不是整合包项目（类型：" + project.ProjectType + "）。");
        bool filterLoader = loader.HasValue && loader.Value != MinecraftLoaderKind.Vanilla;
        var versions = await modrinth.GetVersionsAsync(project.Id, gameVersion ?? "",
            loader ?? MinecraftLoaderKind.Vanilla, ct, filterLoader);
        if (versions.Count == 0) throw new InvalidOperationException("没有找到符合条件的整合包版本：" + project.Title);
        var version = versions[0];
        var file = version.Files.FirstOrDefault(f => f.Primary && f.Filename.EndsWith(".mrpack", StringComparison.OrdinalIgnoreCase))
                   ?? version.Files.FirstOrDefault(f => f.Filename.EndsWith(".mrpack", StringComparison.OrdinalIgnoreCase));
        if (file == null) throw new InvalidDataException("该 Modrinth 版本没有 .mrpack 文件。");
        string temp = Path.Combine(Path.GetTempPath(), "lyra_modrinth_" + Guid.NewGuid().ToString("N") + ".mrpack");
        try
        {
            progress?.Report(new ModpackProgress("下载整合包", 0, project.Title + " " + version.VersionNumber));
            await DownloadAsync(file.Url, temp, file.Sha512, file.Sha1, ct);
            progress?.Report(new ModpackProgress("下载整合包", 1, project.Title + " " + version.VersionNumber));
            return await ImportAsync(launcher, gameDirectory, temp, instanceName, progress, ct);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }

    /// <summary>从 CurseForge 项目（ID / slug / 网页地址）选择兼容的整合包 zip 并导入。</summary>
    public async Task<ModpackImportResult> ImportFromCurseForgeAsync(MinecraftLauncherService launcher,
        string gameDirectory, string projectOrUrl, string? gameVersion = null,
        MinecraftLoaderKind? loader = null, string? instanceName = null,
        IProgress<ModpackProgress>? progress = null, CancellationToken ct = default)
    {
        var cf = new CurseForgeService();
        progress?.Report(new ModpackProgress("查询 CurseForge 整合包", 0, projectOrUrl));
        var project = await cf.GetProjectAsync(projectOrUrl, ct)
            ?? throw new InvalidOperationException("没有找到 CurseForge 项目：" + projectOrUrl);
        if (!string.Equals(project.ProjectType, "modpack", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(project.Title + " 不是整合包项目（类型：" + project.ProjectType + "）。");
        bool filterLoader = loader.HasValue && loader.Value != MinecraftLoaderKind.Vanilla;
        var files = await cf.GetFilesAsync(project.Id, gameVersion ?? "", loader ?? MinecraftLoaderKind.Vanilla,
            ct, filterLoader);
        if (files.Count == 0) throw new InvalidOperationException("没有找到符合条件的 CurseForge 整合包版本：" + project.Title);
        var packFile = files.FirstOrDefault(f => f.ReleaseType == 1) ?? files[0];
        string temp = Path.Combine(Path.GetTempPath(), "lyra_curseforge_" + Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            progress?.Report(new ModpackProgress("下载整合包", 0, project.Title + " " + packFile.DisplayName));
            await cf.DownloadFileAsync(packFile, temp, ct);
            progress?.Report(new ModpackProgress("下载整合包", 1, project.Title + " " + packFile.DisplayName));
            using var archive = ZipFile.OpenRead(temp);
            var manifestEntry = archive.GetEntry("manifest.json")
                ?? throw new InvalidDataException("不是有效的 CurseForge 整合包：缺少 manifest.json");
            using var stream = manifestEntry.Open();
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var root = doc.RootElement;
            string packName = GetString(root, "name");
            if (string.IsNullOrWhiteSpace(packName)) packName = project.Title;
            if (!root.TryGetProperty("minecraft", out var minecraft) || minecraft.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("CurseForge 整合包缺少 minecraft 信息。");
            string mcVersion = GetString(minecraft, "version");
            if (string.IsNullOrWhiteSpace(mcVersion)) throw new InvalidDataException("CurseForge 整合包没有声明 Minecraft 版本。");
            MinecraftLoaderKind packLoader = MinecraftLoaderKind.Vanilla;
            string loaderVersion = "";
            if (minecraft.TryGetProperty("modLoaders", out var ml) && ml.ValueKind == JsonValueKind.Array)
            {
                string loaderId = "";
                foreach (var m in ml.EnumerateArray())
                {
                    string id = GetString(m, "id");
                    if (id.Length == 0) continue;
                    if (m.TryGetProperty("primary", out var prim) && prim.ValueKind == JsonValueKind.True) { loaderId = id; break; }
                    if (loaderId.Length == 0) loaderId = id;
                }
                int dash = loaderId.IndexOf('-');
                string kind = dash > 0 ? loaderId[..dash] : loaderId;
                loaderVersion = dash > 0 ? loaderId[(dash + 1)..] : "";
                packLoader = kind.ToLowerInvariant() switch
                {
                    "fabric" => MinecraftLoaderKind.Fabric,
                    "quilt" => MinecraftLoaderKind.Quilt,
                    "forge" => MinecraftLoaderKind.Forge,
                    "neoforge" => MinecraftLoaderKind.NeoForge,
                    _ => MinecraftLoaderKind.Vanilla,
                };
            }
            string safeName = MinecraftLauncherService.SanitizeInstanceName(instanceName ?? packName);
            string instanceDir = MinecraftLauncherService.GetInstanceDirectory(gameDirectory, safeName);
            if (Directory.Exists(instanceDir) && Directory.EnumerateFileSystemEntries(instanceDir).Any())
                throw new InvalidOperationException("实例已存在且不是空目录：" + safeName);

            progress?.Report(new ModpackProgress("准备加载器", 0, packLoader + (loaderVersion.Length == 0 ? "" : " " + loaderVersion)));
            string targetVersion = await launcher.InstallAndLaunchAsync(gameDirectory, mcVersion, "Player", 2048,
                ct, packLoader, launch: false, instanceName: safeName,
                loaderVersion: string.IsNullOrWhiteSpace(loaderVersion) ? null : loaderVersion);
            instanceDir = MinecraftLauncherService.GetInstanceDirectory(gameDirectory, safeName);

            var manifestFiles = root.TryGetProperty("files", out var farr) && farr.ValueKind == JsonValueKind.Array
                ? farr.EnumerateArray().ToList() : new List<JsonElement>();
            int downloaded = 0;
            for (int i = 0; i < manifestFiles.Count; i++)
            {
                var f = manifestFiles[i];
                string projectId = GetString(f, "projectID");
                string fileId = GetString(f, "fileID");
                if (projectId.Length == 0 || fileId.Length == 0) continue;
                var file = await cf.GetFileAsync(projectId, fileId, ct)
                    ?? throw new InvalidDataException("CurseForge 文件不存在：" + projectId + "/" + fileId);
                var pInfo = await cf.GetProjectAsync(projectId, ct);
                string folder = pInfo?.ProjectType switch
                {
                    "resourcepack" => "resourcepacks",
                    "shader" => "shaderpacks",
                    _ => "mods",
                };
                string filename = Path.GetFileName(file.FileName);
                if (string.IsNullOrWhiteSpace(filename)) throw new InvalidDataException("CurseForge 模组文件名为空。");
                string target = SafeCombine(instanceDir, folder + "/" + filename);
                await cf.DownloadFileAsync(file, target, ct);
                downloaded++;
                progress?.Report(new ModpackProgress("下载模组文件", manifestFiles.Count > 0 ? (i + 1.0) / manifestFiles.Count : 1,
                    Path.GetFileName(file.FileName)));
            }
            string overrideFolder = GetString(root, "overrides");
            if (string.IsNullOrWhiteSpace(overrideFolder)) overrideFolder = "overrides";
            int overrides = ExtractOverrides(archive, instanceDir, overrideFolder.TrimEnd('/'));
            progress?.Report(new ModpackProgress("完成", 1, packName));
            return new ModpackImportResult(safeName, instanceDir, mcVersion, packLoader.ToString(), loaderVersion,
                targetVersion, downloaded, overrides);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }

    private static int ExtractOverrides(ZipArchive archive, string instanceDir, string prefix)
    {
        int count = 0;
        string prefixSlash = prefix + "/";
        foreach (var entry in archive.Entries)
        {
            if (!entry.FullName.StartsWith(prefixSlash, StringComparison.OrdinalIgnoreCase)) continue;
            string relative = entry.FullName[prefixSlash.Length..].Replace('\\', '/');
            if (string.IsNullOrWhiteSpace(relative) || relative.EndsWith('/')) continue;
            string target = SafeCombine(instanceDir, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
            count++;
        }
        return count;
    }

    private static string SafeCombine(string root, string relative)
    {
        string normalized = relative.Replace('\\', '/').TrimStart('/');
        if (normalized.Split('/').Any(x => x == ".." || x == "."))
            throw new InvalidDataException("整合包包含非法路径：" + relative);
        string rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string full = Path.GetFullPath(Path.Combine(root, normalized.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("整合包路径越出实例目录：" + relative);
        return full;
    }

    private static async Task DownloadAsync(string url, string target, string sha512, string sha1, CancellationToken ct)
    {
        string temp = target + ".part";
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        Exception? last = null;
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                response.EnsureSuccessStatusCode();
                await using (var input = await response.Content.ReadAsStreamAsync(ct))
                await using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                    await input.CopyToAsync(output, ct);
                string h512 = MinecraftContentService.HashFile(temp, sha512: true);
                string h1 = MinecraftContentService.HashFile(temp, sha512: false);
                if (!string.IsNullOrEmpty(sha512) && !h512.Equals(sha512, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("SHA-512 校验失败");
                if (!string.IsNullOrEmpty(sha1) && !h1.Equals(sha1, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("SHA-1 校验失败");
                File.Move(temp, target, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                last = ex;
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
                if (attempt < 3) await Task.Delay(800 * attempt, ct);
            }
        }
        throw new IOException("下载失败：" + Path.GetFileName(target), last);
    }

    private static string GetString(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var v)) return "";
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() ?? "",
            JsonValueKind.Number => v.GetRawText(),
            _ => "",
        };
    }
}
