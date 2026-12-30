namespace LyraMinecraft;

public sealed record ModUpdateInfo(
    string ProjectId, string Title, string CurrentVersion, string LatestVersion, string VersionId,
    string LocalPath, string NewFileName, string DownloadUrl, long Size, string Sha512);

public sealed record ModUpdateCheckResult(
    int CheckedFiles, int MatchedFiles, int UpToDateFiles,
    IReadOnlyList<ModUpdateInfo> Updates, IReadOnlyList<string> UnmatchedFiles);

public sealed record ModUpdateApplyResult(
    string Title, string OldPath, string NewPath, string LatestVersion, int InstalledDependencies);

/// <summary>通过 Modrinth 的文件哈希更新接口检查并更新本地已安装模组。</summary>
public sealed class MinecraftModUpdateService
{
    private readonly ModrinthService _modrinth;

    public MinecraftModUpdateService(ModrinthService? modrinth = null)
    {
        _modrinth = modrinth ?? new ModrinthService();
    }

    public async Task<ModUpdateCheckResult> CheckUpdatesAsync(string gameDirectory, string gameVersion,
        MinecraftLoaderKind loader, CancellationToken ct = default)
    {
        var mods = MinecraftContentService.List(gameDirectory, MinecraftContentKind.Mods)
            .Where(m => m.Enabled && !m.IsDirectory && m.Name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var hashes = new Dictionary<string, MinecraftContentItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in mods)
        {
            try
            {
                string hash = MinecraftContentService.HashFile(mod.FullPath);
                hashes.TryAdd(hash, mod);
            }
            catch { }
        }
        var latest = await _modrinth.CheckUpdatesAsync(hashes.Keys.ToList(), gameVersion, loader, ct);
        var updates = new List<ModUpdateInfo>();
        var unmatched = new List<string>();
        int matched = 0, upToDate = 0;
        foreach (var (hash, mod) in hashes)
        {
            if (!latest.TryGetValue(hash, out var version))
            {
                unmatched.Add(mod.Name);
                continue;
            }
            matched++;
            var file = version.Files.FirstOrDefault(f => f.Primary) ?? version.Files.FirstOrDefault();
            if (file == null)
            {
                unmatched.Add(mod.Name);
                continue;
            }
            if (!string.IsNullOrWhiteSpace(file.Sha512) &&
                string.Equals(file.Sha512, hash, StringComparison.OrdinalIgnoreCase))
            {
                upToDate++;
                continue;
            }
            var project = await _modrinth.GetProjectAsync(version.ProjectId, ct);
            var meta = MinecraftContentMetadataService.Describe(gameDirectory, MinecraftContentKind.Mods, mod.Name);
            string current = meta?.Version ?? mod.Name;
            updates.Add(new ModUpdateInfo(version.ProjectId, project?.Title ?? version.Name,
                current, string.IsNullOrWhiteSpace(version.VersionNumber) ? version.Name : version.VersionNumber,
                version.Id, mod.FullPath, file.Filename, file.Url, file.Size, file.Sha512));
        }
        return new ModUpdateCheckResult(mods.Count, matched, upToDate, updates, unmatched);
    }

    public async Task<ModUpdateApplyResult> ApplyUpdateAsync(string gameDirectory, ModUpdateInfo update,
        string gameVersion, MinecraftLoaderKind loader, CancellationToken ct = default)
    {
        if (!File.Exists(update.LocalPath))
            throw new FileNotFoundException("要更新的模组文件不存在", update.LocalPath);
        var result = await _modrinth.InstallAsync(gameDirectory, update.ProjectId, "mod", gameVersion, loader, ct);
        if (!string.Equals(Path.GetFullPath(result.TargetPath), Path.GetFullPath(update.LocalPath),
                StringComparison.OrdinalIgnoreCase) && File.Exists(update.LocalPath))
        {
            File.Delete(update.LocalPath);
        }
        return new ModUpdateApplyResult(result.Title, update.LocalPath, result.TargetPath,
            result.VersionNumber, result.InstalledDependencies);
    }
}
