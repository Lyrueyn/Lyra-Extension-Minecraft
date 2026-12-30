using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace LyraMinecraft;

public sealed record CurseForgeSearchHit(
    string ProjectId, string Slug, string Title, string Description, string ProjectType,
    string Author, string IconUrl, long Downloads);

public sealed record CurseForgeDependency(string ProjectId, int RelationType);

public sealed record CurseForgeFileInfo(
    string FileId, string ProjectId, string DisplayName, string FileName, string Url,
    string Sha1, string Md5, long Size, DateTimeOffset DatePublished, int ReleaseType,
    IReadOnlyList<string> GameVersions, IReadOnlyList<CurseForgeDependency> Dependencies);

public sealed record CurseForgeProjectInfo(
    string Id, string Slug, string Title, string ProjectType, string Description,
    long Downloads, string IconUrl, string Author, int ClassId);

public sealed record CurseForgeInstallResult(
    string ProjectId, string Title, string VersionNumber, string TargetPath, int InstalledDependencies);

public sealed record CurseForgeFingerprintMatch(string ProjectId, CurseForgeFileInfo File);

/// <summary>
/// CurseForge 内容源。默认走公开 Curse.Tools 镜像（不需要 API Key）；
/// 传入 CurseForge 官方 API Key 时改走 api.curseforge.com 官方端点。
/// </summary>
public sealed class CurseForgeService
{
    private static readonly HttpClient SharedHttp = CreateHttp();
    private readonly HttpClient _http;
    private readonly string _baseUrl;
    private readonly Dictionary<string, CurseForgeProjectInfo?> _projectCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _cacheLock = new();

    public CurseForgeService(string? apiKey = null, HttpClient? http = null)
    {
        _http = http ?? SharedHttp;
        string key = apiKey ?? Environment.GetEnvironmentVariable("CURSEFORGE_API_KEY") ?? "";
        if (!string.IsNullOrWhiteSpace(key))
        {
            _baseUrl = "https://api.curseforge.com/v1";
            if (!_http.DefaultRequestHeaders.Contains("x-api-key"))
                _http.DefaultRequestHeaders.TryAddWithoutValidation("x-api-key", key.Trim());
        }
        else
        {
            // 直接走 /v1 路径，避免 /v1/cf 的 302 重定向到 http://（.NET HttpClient 不跟随 HTTPS→HTTP 降级）。
            _baseUrl = "https://api.curse.tools/v1";
        }
    }

    private static HttpClient CreateHttp()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(40) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("LyraViewer/0.1.0 (https://github.com/Lyrueyn/Lyra-Viewer)");
        return client;
    }

    public async Task<IReadOnlyList<CurseForgeSearchHit>> SearchAsync(string query, string projectType,
        string gameVersion, MinecraftLoaderKind loader, int limit = 20, int offset = 0, CancellationToken ct = default)
    {
        string classId = projectType switch
        {
            "resourcepack" => "12",
            "shader" => "6552",
            "modpack" => "4471",
            _ => "6",
        };
        var q = new List<string>
        {
            "gameId=432",
            "classId=" + classId,
            "searchFilter=" + Uri.EscapeDataString(query ?? ""),
            "sortField=2",
            "sortOrder=desc",
            "index=" + Math.Max(0, offset),
            "pageSize=" + Math.Clamp(limit, 1, 50),
        };
        if (!string.IsNullOrWhiteSpace(gameVersion))
            q.Add("gameVersion=" + Uri.EscapeDataString(gameVersion.Trim()));
        if (projectType is "mod" or "modpack" && loader != MinecraftLoaderKind.Vanilla)
            q.Add("modLoaderType=" + LoaderNumber(loader));
        using var doc = await GetJsonAsync("/mods/search?" + string.Join("&", q), ct);
        var hits = new List<CurseForgeSearchHit>();
        if (doc.RootElement.TryGetProperty("data", out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var x in arr.EnumerateArray())
            {
                var info = ReadProject(x);
                hits.Add(new CurseForgeSearchHit(info.Id, info.Slug, info.Title, info.Description,
                    info.ProjectType, info.Author, info.IconUrl, info.Downloads));
            }
        return hits;
    }

    public async Task<CurseForgeProjectInfo?> GetProjectAsync(string projectOrSlug, CancellationToken ct = default)
    {
        string key = projectOrSlug.Trim();
        if (Uri.TryCreate(key, UriKind.Absolute, out var uri))
        {
            var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            key = parts.Length > 0 ? parts[^1] : key;
        }
        lock (_cacheLock)
            if (_projectCache.TryGetValue(key, out var cached)) return cached;
        CurseForgeProjectInfo? project = null;
        try
        {
            if (long.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out _))
            {
                using var doc = await GetJsonAsync("/mods/" + Uri.EscapeDataString(key), ct);
                if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
                    project = ReadProject(data);
            }
            else
            {
                // CurseForge 正式接口的 /mods/{slug} 不接受短名称；用搜索定位精确 slug。
                string url = "/mods/search?gameId=432&searchFilter=" + Uri.EscapeDataString(key) +
                             "&index=0&pageSize=20&sortField=2&sortOrder=desc";
                using var doc = await GetJsonAsync(url, ct);
                if (doc.RootElement.TryGetProperty("data", out var arr) && arr.ValueKind == JsonValueKind.Array)
                    foreach (var x in arr.EnumerateArray())
                    {
                        var p = ReadProject(x);
                        if (string.Equals(p.Slug, key, StringComparison.OrdinalIgnoreCase)) { project = p; break; }
                    }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            project = null;
        }
        lock (_cacheLock) _projectCache[key] = project;
        if (project != null) lock (_cacheLock) _projectCache[project.Id] = project;
        return project;
    }

    public async Task<IReadOnlyList<CurseForgeFileInfo>> GetFilesAsync(string projectId, string gameVersion,
        MinecraftLoaderKind loader, CancellationToken ct = default, bool filterLoader = true, int pageSize = 50)
    {
        var q = new List<string>
        {
            "index=0",
            "pageSize=" + Math.Clamp(pageSize, 1, 50),
        };
        if (!string.IsNullOrWhiteSpace(gameVersion))
            q.Add("gameVersion=" + Uri.EscapeDataString(gameVersion.Trim()));
        if (filterLoader && loader != MinecraftLoaderKind.Vanilla)
            q.Add("modLoaderType=" + LoaderNumber(loader));
        using var doc = await GetJsonAsync("/mods/" + Uri.EscapeDataString(projectId) + "/files?" + string.Join("&", q), ct);
        var files = new List<CurseForgeFileInfo>();
        if (doc.RootElement.TryGetProperty("data", out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var x in arr.EnumerateArray())
            {
                var file = ReadFile(x);
                if (file != null) files.Add(file);
            }
        return files.OrderByDescending(f => f.DatePublished).ToList();
    }

    public async Task<IReadOnlyList<CurseForgeFileInfo>> GetAllFilesAsync(string projectId,
        CancellationToken ct = default, int maxFiles = 2000)
    {
        var files = new List<CurseForgeFileInfo>();
        int index = 0;
        while (index < maxFiles)
        {
            using var doc = await GetJsonAsync("/mods/" + Uri.EscapeDataString(projectId) +
                                               "/files?index=" + index + "&pageSize=50", ct);
            var page = new List<CurseForgeFileInfo>();
            if (doc.RootElement.TryGetProperty("data", out var arr) && arr.ValueKind == JsonValueKind.Array)
                foreach (var x in arr.EnumerateArray())
                {
                    var file = ReadFile(x);
                    if (file != null) page.Add(file);
                }
            files.AddRange(page);
            int total = 0;
            if (doc.RootElement.TryGetProperty("pagination", out var pg) && pg.TryGetProperty("totalCount", out var tc))
                tc.TryGetInt32(out total);
            index += page.Count;
            if (page.Count < 50 || (total > 0 && index >= total)) break;
        }
        return files.OrderByDescending(f => f.DatePublished).ToList();
    }

    public async Task<CurseForgeFileInfo?> GetFileAsync(string projectId, string fileId, CancellationToken ct = default)
    {
        using var doc = await GetJsonAsync("/mods/" + Uri.EscapeDataString(projectId) +
                                           "/files/" + Uri.EscapeDataString(fileId), ct);
        if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
            return ReadFile(data);
        return null;
    }

    /// <summary>CurseForge 指纹：去掉 TAB/LF/CR/空格后按 MurmurHash2（seed=1，小端）计算。</summary>
    public static uint ComputeFingerprint(string path)
    {
        byte[] raw = File.ReadAllBytes(path);
        byte[] data = new byte[raw.Length];
        int len = 0;
        foreach (byte b in raw)
            if (b != 0x09 && b != 0x0A && b != 0x0D && b != 0x20) data[len++] = b;
        const uint m = 0x5bd1e995;
        const int r = 24;
        uint h = unchecked(1u ^ (uint)len);
        int i = 0;
        unchecked
        {
            while (len - i >= 4)
            {
                uint k = (uint)(data[i] | data[i + 1] << 8 | data[i + 2] << 16 | data[i + 3] << 24);
                k *= m; k ^= k >> r; k *= m;
                h *= m; h ^= k;
                i += 4;
            }
            switch (len - i)
            {
                case 3: h ^= (uint)data[i + 2] << 16; goto case 2;
                case 2: h ^= (uint)data[i + 1] << 8; goto case 1;
                case 1: h ^= data[i]; h *= m; break;
            }
            h ^= h >> 13; h *= m; h ^= h >> 15;
        }
        return h;
    }

    /// <summary>用官方 CurseForge 指纹接口精确识别本地文件（只发送 32 位指纹，不上传文件内容）。</summary>
    public async Task<IReadOnlyDictionary<uint, CurseForgeFingerprintMatch>> MatchFingerprintsAsync(
        IReadOnlyCollection<uint> fingerprints, CancellationToken ct = default)
    {
        var result = new Dictionary<uint, CurseForgeFingerprintMatch>();
        if (fingerprints.Count == 0) return result;
        string body = JsonSerializer.Serialize(new { fingerprints });
        Exception? last = null;
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, _baseUrl + "/fingerprints/432")
                {
                    Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
                };
                using var response = await _http.SendAsync(request, ct);
                response.EnsureSuccessStatusCode();
                using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
                if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
                    return result;
                var matches = data.TryGetProperty("exactMatches", out var em) && em.ValueKind == JsonValueKind.Array
                    ? em.EnumerateArray().ToList() : new List<JsonElement>();
                var fps = data.TryGetProperty("exactFingerprints", out var ef) && ef.ValueKind == JsonValueKind.Array
                    ? ef.EnumerateArray().ToList() : new List<JsonElement>();
                int count = Math.Min(matches.Count, fps.Count);
                for (int i = 0; i < count; i++)
                {
                    if (!fps[i].TryGetUInt32(out uint fp)) continue;
                    var m = matches[i];
                    if (!m.TryGetProperty("file", out var f) || f.ValueKind != JsonValueKind.Object) continue;
                    var file = ReadFile(f);
                    if (file == null) continue;
                    string pid = GetString(m, "id");
                    if (pid.Length == 0) pid = file.ProjectId;
                    result[fp] = new CurseForgeFingerprintMatch(pid, file);
                }
                return result;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                last = ex;
                if (attempt < 3) await Task.Delay(700 * attempt, ct);
            }
        }
        throw new HttpRequestException("CurseForge 指纹查询失败：" + last?.Message, last);
    }

    public async Task<CurseForgeInstallResult> InstallAsync(string gameDirectory, string projectId,
        string projectType, string gameVersion, MinecraftLoaderKind loader, CancellationToken ct = default)
    {
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = await InstallCoreAsync(gameDirectory, projectId, projectType, gameVersion, loader, visited, 0, ct);
        return result with { InstalledDependencies = Math.Max(0, visited.Count - 1) };
    }

    public async Task<CurseForgeInstallResult> InstallFileAsync(string gameDirectory, string projectId,
        string fileId, string? projectType, CancellationToken ct = default)
    {
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = await InstallFileCoreAsync(gameDirectory, projectId, fileId, projectType, visited, 0, ct);
        return result with { InstalledDependencies = Math.Max(0, visited.Count - 1) };
    }

    private async Task<CurseForgeInstallResult> InstallFileCoreAsync(string gameDirectory, string projectId,
        string fileId, string? projectType, HashSet<string> visited, int depth, CancellationToken ct)
    {
        if (depth > 12) throw new InvalidOperationException("CurseForge 依赖层级过深，已停止。");
        var project = await GetProjectAsync(projectId, ct);
        string actualType = project?.ProjectType ?? projectType ?? "mod";
        if (actualType == "modpack")
            throw new InvalidOperationException("整合包请使用 MinecraftModpackService.ImportFromCurseForgeAsync 导入。");
        var file = await GetFileAsync(projectId, fileId, ct)
            ?? throw new InvalidOperationException("没有找到 CurseForge 文件：" + fileId);
        if (!visited.Add(projectId))
            return new CurseForgeInstallResult(projectId, project?.Title ?? file.DisplayName, file.DisplayName, "", 0);
        string filename = Path.GetFileName(file.FileName);
        if (string.IsNullOrWhiteSpace(filename)) throw new InvalidOperationException("CurseForge 文件名无效。");
        MinecraftContentKind kind = actualType switch
        {
            "resourcepack" => MinecraftContentKind.ResourcePacks,
            "shader" => MinecraftContentKind.ShaderPacks,
            _ => MinecraftContentKind.Mods,
        };
        string dir = MinecraftContentService.GetDirectory(gameDirectory, kind);
        Directory.CreateDirectory(dir);
        string target = Path.Combine(dir, filename);
        await DownloadFileAsync(file, target, ct);
        string gameVersion = file.GameVersions.FirstOrDefault(v => v.Length > 0 && char.IsDigit(v[0])) ?? "";
        var loader = file.GameVersions.Select(LoaderKindFromName).FirstOrDefault(l => l != MinecraftLoaderKind.Vanilla);
        int deps = 0;
        foreach (var dep in file.Dependencies.Where(d => d.RelationType == 3 && !string.IsNullOrWhiteSpace(d.ProjectId)))
        {
            await InstallCoreAsync(gameDirectory, dep.ProjectId, null, gameVersion, loader, visited, depth + 1, ct);
            deps++;
        }
        return new CurseForgeInstallResult(projectId, project?.Title ?? file.DisplayName, file.DisplayName, target, deps);
    }

    private static MinecraftLoaderKind LoaderKindFromName(string name) => name.ToLowerInvariant() switch
    {
        "fabric" => MinecraftLoaderKind.Fabric,
        "quilt" => MinecraftLoaderKind.Quilt,
        "forge" => MinecraftLoaderKind.Forge,
        "neoforge" => MinecraftLoaderKind.NeoForge,
        _ => MinecraftLoaderKind.Vanilla,
    };

    private async Task<CurseForgeInstallResult> InstallCoreAsync(string gameDirectory, string projectId,
        string? projectType, string gameVersion, MinecraftLoaderKind loader, HashSet<string> visited,
        int depth, CancellationToken ct)
    {
        if (depth > 12) throw new InvalidOperationException("CurseForge 依赖层级过深，已停止。");
        if (!visited.Add(projectId)) return new CurseForgeInstallResult(projectId, projectId, "", "", 0);
        var project = await GetProjectAsync(projectId, ct);
        string actualType = project?.ProjectType ?? projectType ?? "mod";
        if (actualType == "modpack")
            throw new InvalidOperationException("整合包请使用 MinecraftModpackService.ImportFromCurseForgeAsync 导入。");
        var files = await GetFilesAsync(projectId, gameVersion, loader, ct,
            filterLoader: actualType is "mod" or "modpack");
        if (files.Count == 0)
            throw new InvalidOperationException($"没有找到 {project?.Title ?? projectId} 的 {gameVersion} 兼容文件。");
        var file = files.FirstOrDefault(f => f.ReleaseType == 1) ?? files[0];
        string filename = Path.GetFileName(file.FileName);
        if (string.IsNullOrWhiteSpace(filename)) throw new InvalidOperationException("CurseForge 文件名无效。");
        MinecraftContentKind kind = actualType switch
        {
            "resourcepack" => MinecraftContentKind.ResourcePacks,
            "shader" => MinecraftContentKind.ShaderPacks,
            _ => MinecraftContentKind.Mods,
        };
        string dir = MinecraftContentService.GetDirectory(gameDirectory, kind);
        Directory.CreateDirectory(dir);
        string target = Path.Combine(dir, filename);
        await DownloadFileAsync(file, target, ct);
        int deps = 0;
        foreach (var dep in file.Dependencies.Where(d => d.RelationType == 3 && !string.IsNullOrWhiteSpace(d.ProjectId)))
        {
            await InstallCoreAsync(gameDirectory, dep.ProjectId, null, gameVersion, loader, visited, depth + 1, ct);
            deps++;
        }
        return new CurseForgeInstallResult(projectId, project?.Title ?? file.DisplayName, file.DisplayName, target, deps);
    }

    public async Task DownloadFileAsync(CurseForgeFileInfo file, string target, CancellationToken ct = default)
    {
        string url = file.Url;
        if (string.IsNullOrWhiteSpace(url))
        {
            using var doc = await GetJsonAsync("/mods/" + Uri.EscapeDataString(file.ProjectId) +
                                               "/files/" + Uri.EscapeDataString(file.FileId) + "/download-url", ct);
            url = doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.String
                ? data.GetString() ?? "" : "";
        }
        if (string.IsNullOrWhiteSpace(url))
            throw new InvalidOperationException("该 CurseForge 文件没有可用下载地址（作者可能关闭了第三方分发）。");
        if (File.Exists(target) && VerifyHashes(target, file.Sha1, file.Md5)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        string temp = target + ".part";
        Exception? last = null;
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                resp.EnsureSuccessStatusCode();
                await using (var input = await resp.Content.ReadAsStreamAsync(ct))
                await using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                    await input.CopyToAsync(output, ct);
                if (!VerifyHashes(temp, file.Sha1, file.Md5))
                    throw new InvalidDataException("CurseForge 文件哈希校验失败：" + file.FileName);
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
        throw new IOException("CurseForge 下载失败：" + file.FileName, last);
    }

    private static bool VerifyHashes(string path, string sha1, string md5)
    {
        try
        {
            using var stream = File.OpenRead(path);
            byte[] s1 = SHA1.HashData(stream);
            stream.Position = 0;
            byte[] m5 = MD5.HashData(stream);
            string a = Convert.ToHexString(s1).ToLowerInvariant();
            string b = Convert.ToHexString(m5).ToLowerInvariant();
            return (string.IsNullOrEmpty(sha1) || string.Equals(a, sha1, StringComparison.OrdinalIgnoreCase)) &&
                   (string.IsNullOrEmpty(md5) || string.Equals(b, md5, StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; }
    }

    private CurseForgeProjectInfo ReadProject(JsonElement x)
    {
        string id = GetString(x, "id");
        string slug = GetString(x, "slug");
        int classId = x.TryGetProperty("classId", out var ci) && ci.TryGetInt32(out int cid) ? cid : 6;
        string type = classId switch { 4471 => "modpack", 12 => "resourcepack", 6552 => "shader", _ => "mod" };
        string author = "";
        if (x.TryGetProperty("authors", out var authors) && authors.ValueKind == JsonValueKind.Array)
            foreach (var a in authors.EnumerateArray())
            {
                author = GetString(a, "name");
                if (author.Length > 0) break;
            }
        string icon = "";
        if (x.TryGetProperty("logo", out var logo) && logo.ValueKind == JsonValueKind.Object)
            icon = GetString(logo, "thumbnailUrl");
        if (icon.Length == 0) icon = GetString(logo, "url");
        long downloads = x.TryGetProperty("downloadCount", out var dc) && dc.TryGetInt64(out long d) ? d : 0;
        return new CurseForgeProjectInfo(id, slug, GetString(x, "name"), type, GetString(x, "summary"),
            downloads, icon, author, classId);
    }

    private CurseForgeFileInfo? ReadFile(JsonElement x)
    {
        string id = GetString(x, "id"), projectId = GetString(x, "modId");
        if (id.Length == 0) return null;
        string sha1 = "", md5 = "";
        if (x.TryGetProperty("hashes", out var hashes) && hashes.ValueKind == JsonValueKind.Array)
            foreach (var h in hashes.EnumerateArray())
            {
                int algo = h.TryGetProperty("algo", out var al) && al.TryGetInt32(out int a) ? a : 0;
                string value = GetString(h, "value");
                if (algo == 1) sha1 = value;
                else if (algo == 2) md5 = value;
            }
        DateTimeOffset date = default;
        if (x.TryGetProperty("fileDate", out var fd) && fd.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(fd.GetString(), CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d)) date = d;
        var gameVersions = new List<string>();
        if (x.TryGetProperty("gameVersions", out var gv) && gv.ValueKind == JsonValueKind.Array)
            foreach (var g in gv.EnumerateArray())
                if (g.ValueKind == JsonValueKind.String) gameVersions.Add(g.GetString() ?? "");
        var deps = new List<CurseForgeDependency>();
        if (x.TryGetProperty("dependencies", out var da) && da.ValueKind == JsonValueKind.Array)
            foreach (var dep in da.EnumerateArray())
            {
                string pid = GetString(dep, "modId");
                int rel = dep.TryGetProperty("relationType", out var rt) && rt.TryGetInt32(out int n) ? n : 0;
                if (pid.Length > 0) deps.Add(new CurseForgeDependency(pid, rel));
            }
        return new CurseForgeFileInfo(id, projectId, GetString(x, "displayName"), GetString(x, "fileName"),
            GetString(x, "downloadUrl"), sha1, md5,
            x.TryGetProperty("fileLength", out var fl) && fl.TryGetInt64(out long len) ? len : 0,
            date, x.TryGetProperty("releaseType", out var r) && r.TryGetInt32(out int rn) ? rn : 0,
            gameVersions, deps);
    }

    private async Task<JsonDocument> GetJsonAsync(string path, CancellationToken ct)
    {
        Exception? last = null;
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                using var resp = await _http.GetAsync(_baseUrl + path, ct);
                resp.EnsureSuccessStatusCode();
                var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
                return JsonDocument.Parse(bytes);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                last = ex;
                if (attempt < 3) await Task.Delay(700 * attempt, ct);
            }
        }
        throw new HttpRequestException("CurseForge API 请求失败：" + last?.Message, last);
    }

    private static string LoaderNumber(MinecraftLoaderKind loader) => loader switch
    {
        MinecraftLoaderKind.Forge => "1",
        MinecraftLoaderKind.Fabric => "4",
        MinecraftLoaderKind.Quilt => "5",
        MinecraftLoaderKind.NeoForge => "6",
        _ => "0",
    };

    private static string GetString(JsonElement el, string name)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(name, out var v)) return "";
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() ?? "",
            JsonValueKind.Number => v.GetRawText(),
            _ => "",
        };
    }
}
