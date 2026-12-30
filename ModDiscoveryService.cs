namespace LyraMinecraft;

public enum ModSource { Modrinth, CurseForge }

public sealed record DiscoveryHit(
    string ProjectId, string Slug, string Title, string Description, string ProjectType,
    string Author, string IconUrl, long Downloads);

public sealed record DiscoveryVersionInfo(
    string Id, string VersionNumber, string Name, DateTimeOffset Published, IReadOnlyList<string> Loaders,
    long FileSize, int RequiredDependencies, IReadOnlyList<string> GameVersions, string ReleaseType = "release");

public sealed record DiscoveryInstallResult(
    string ProjectId, string Title, string VersionNumber, string TargetPath, int InstalledDependencies);

/// <summary>把 Modrinth 与 CurseForge 统一成同一套发现、版本查询和安装接口。</summary>
public sealed class ModDiscoveryService
{
    private readonly ModrinthService _modrinth = new();
    private readonly CurseForgeService _curseForge = new();

    public async Task<IReadOnlyList<DiscoveryHit>> SearchAsync(ModSource source, string query, string projectType,
        string gameVersion, MinecraftLoaderKind loader, int limit = 20, int offset = 0, CancellationToken ct = default)
    {
        if (source == ModSource.CurseForge)
        {
            var hits = await _curseForge.SearchAsync(query, projectType, gameVersion, loader, limit, offset, ct);
            return hits.Select(h => new DiscoveryHit(h.ProjectId, h.Slug, h.Title, h.Description,
                h.ProjectType, h.Author, h.IconUrl, h.Downloads)).ToList();
        }
        var mods = await _modrinth.SearchAsync(query, projectType, gameVersion, loader, limit, offset, ct);
        return mods.Select(h => new DiscoveryHit(h.ProjectId, h.Slug, h.Title, h.Description,
            h.ProjectType, h.Author, h.IconUrl, h.Downloads)).ToList();
    }

    public async Task<IReadOnlyList<DiscoveryVersionInfo>> GetVersionsAsync(ModSource source, string projectId,
        string kind, string gameVersion, MinecraftLoaderKind loader, CancellationToken ct = default)
    {
        if (source == ModSource.CurseForge)
        {
            var files = await _curseForge.GetFilesAsync(projectId, gameVersion, loader, ct,
                filterLoader: kind is "mod" or "modpack");
            return files.Select(FromCurseForgeFile).ToList();
        }
        var versions = await _modrinth.GetVersionsAsync(projectId, gameVersion, loader, ct,
            filterLoader: kind is "mod" or "modpack");
        return versions.Select(FromModrinthVersion).ToList();
    }

    /// <summary>获取项目的所有版本，不按当前实例的游戏版本或加载器筛选。</summary>
    public async Task<IReadOnlyList<DiscoveryVersionInfo>> GetAllVersionsAsync(ModSource source, string projectId,
        string kind, CancellationToken ct = default)
    {
        if (source == ModSource.CurseForge)
        {
            var files = await _curseForge.GetAllFilesAsync(projectId, ct);
            return files.Select(FromCurseForgeFile).ToList();
        }
        var versions = await _modrinth.GetAllVersionsAsync(projectId, ct);
        return versions.Select(FromModrinthVersion).ToList();
    }

    public async Task<DiscoveryInstallResult> InstallAsync(ModSource source, string gameDirectory,
        string projectId, string projectType, string gameVersion, MinecraftLoaderKind loader,
        CancellationToken ct = default)
    {
        if (source == ModSource.CurseForge)
        {
            var r = await _curseForge.InstallAsync(gameDirectory, projectId, projectType, gameVersion, loader, ct);
            return new DiscoveryInstallResult(r.ProjectId, r.Title, r.VersionNumber, r.TargetPath, r.InstalledDependencies);
        }
        var m = await _modrinth.InstallAsync(gameDirectory, projectId, projectType, gameVersion, loader, ct);
        return new DiscoveryInstallResult(m.ProjectId, m.Title, m.VersionNumber, m.TargetPath, m.InstalledDependencies);
    }

    public async Task<DiscoveryInstallResult> InstallVersionAsync(ModSource source, string gameDirectory,
        string projectId, string projectType, string versionId, CancellationToken ct = default)
    {
        if (source == ModSource.CurseForge)
        {
            var r = await _curseForge.InstallFileAsync(gameDirectory, projectId, versionId, projectType, ct);
            return new DiscoveryInstallResult(r.ProjectId, r.Title, r.VersionNumber, r.TargetPath, r.InstalledDependencies);
        }
        var m = await _modrinth.InstallVersionAsync(gameDirectory, versionId, projectType, ct);
        return new DiscoveryInstallResult(m.ProjectId, m.Title, m.VersionNumber, m.TargetPath, m.InstalledDependencies);
    }

    private static DiscoveryVersionInfo FromModrinthVersion(ModrinthVersion v)
    {
        var file = v.Files.FirstOrDefault(f => f.Primary) ?? v.Files.FirstOrDefault();
        return new DiscoveryVersionInfo(v.Id, v.VersionNumber, v.Name, v.DatePublished, v.Loaders,
            file?.Size ?? 0, v.Dependencies.Count(d => d.DependencyType == "required"), v.GameVersions,
            string.IsNullOrWhiteSpace(v.VersionType) ? "release" : v.VersionType);
    }

    private static DiscoveryVersionInfo FromCurseForgeFile(CurseForgeFileInfo f)
    {
        var gameVersions = f.GameVersions.Where(v => v.Length > 0 && char.IsDigit(v[0])).Distinct().ToList();
        string release = f.ReleaseType switch { 2 => "beta", 3 => "alpha", _ => "release" };
        return new DiscoveryVersionInfo(f.FileId, f.DisplayName, f.DisplayName, f.DatePublished,
            f.GameVersions.Where(IsLoaderName).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            f.Size, f.Dependencies.Count(d => d.RelationType == 3), gameVersions, release);
    }

    private static bool IsLoaderName(string s) => s is "Fabric" or "Forge" or "NeoForge" or "Quilt" or "Quilt Loader";
}
