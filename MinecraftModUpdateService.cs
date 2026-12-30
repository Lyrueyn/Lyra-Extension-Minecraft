namespace LyraMinecraft;

public sealed record ModUpdateInfo(
    string ProjectId, string Title, string CurrentVersion, string LatestVersion, string VersionId,
    string LocalPath, string NewFileName, string DownloadUrl, long Size, string Sha512,
    string Source = "Modrinth");

public sealed record ModUpdateCheckResult(
    int CheckedFiles, int MatchedFiles, int UpToDateFiles,
    IReadOnlyList<ModUpdateInfo> Updates, IReadOnlyList<string> UnmatchedFiles);

public sealed record ModUpdateApplyResult(
    string Title, string OldPath, string NewPath, string LatestVersion, int InstalledDependencies,
    string? BackupPath = null);

/// <summary>通过 Modrinth 的文件哈希更新接口检查并更新本地已安装模组。</summary>
public sealed class MinecraftModUpdateService
{
    private readonly ModrinthService _modrinth;
    private readonly CurseForgeService _curseForge;

    public MinecraftModUpdateService(ModrinthService? modrinth = null, CurseForgeService? curseForge = null)
    {
        _modrinth = modrinth ?? new ModrinthService();
        _curseForge = curseForge ?? new CurseForgeService();
    }

    public async Task<ModUpdateCheckResult> CheckUpdatesAsync(string gameDirectory, string gameVersion,
        MinecraftLoaderKind loader, CancellationToken ct = default)
        => await CheckUpdatesAsync(gameDirectory, MinecraftContentKind.Mods, gameVersion, loader, ct);

    public async Task<ModUpdateCheckResult> CheckUpdatesAsync(string gameDirectory, MinecraftContentKind kind,
        string gameVersion, MinecraftLoaderKind loader, CancellationToken ct = default)
    {
        var mods = MinecraftContentService.List(gameDirectory, kind)
            .Where(m => m.Enabled && !m.IsDirectory &&
                        (kind != MinecraftContentKind.Mods || m.Name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)))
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
        var latest = await _modrinth.CheckUpdatesAsync(hashes.Keys.ToList(), gameVersion,
            kind == MinecraftContentKind.Mods ? loader : MinecraftLoaderKind.Vanilla, ct);
        var updates = new List<ModUpdateInfo>();
        var unmatched = new List<string>();
        var matchedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int upToDate = 0;
        foreach (var (hash, mod) in hashes)
        {
            if (!latest.TryGetValue(hash, out var version))
            {
                continue;
            }
            matchedPaths.Add(mod.FullPath);
            var file = version.Files.FirstOrDefault(f => f.Primary) ?? version.Files.FirstOrDefault();
            if (file == null)
            {
                matchedPaths.Remove(mod.FullPath);
                continue;
            }
            if (!string.IsNullOrWhiteSpace(file.Sha512) &&
                string.Equals(file.Sha512, hash, StringComparison.OrdinalIgnoreCase))
            {
                upToDate++;
                continue;
            }
            var project = await _modrinth.GetProjectAsync(version.ProjectId, ct);
            var meta = MinecraftContentMetadataService.Describe(gameDirectory, kind, mod.Name);
            string current = meta?.Version ?? mod.Name;
            updates.Add(new ModUpdateInfo(version.ProjectId, project?.Title ?? version.Name,
                current, string.IsNullOrWhiteSpace(version.VersionNumber) ? version.Name : version.VersionNumber,
                version.Id, mod.FullPath, file.Filename, file.Url, file.Size, file.Sha512, "Modrinth"));
        }

        // 再对 Modrinth 未命中的文件尝试 CurseForge 精确指纹（只发送 32 位指纹，不上传文件）。
        var fpToMod = new Dictionary<uint, MinecraftContentItem>();
        foreach (var mod in mods)
        {
            if (matchedPaths.Contains(mod.FullPath)) continue;
            try
            {
                uint fp = CurseForgeService.ComputeFingerprint(mod.FullPath);
                fpToMod.TryAdd(fp, mod);
            }
            catch { }
        }
        if (fpToMod.Count > 0)
        {
            try
            {
                var cfMatches = await _curseForge.MatchFingerprintsAsync(fpToMod.Keys.ToList(), ct);
                foreach (var (fp, match) in cfMatches)
                {
                    if (!fpToMod.TryGetValue(fp, out var mod) || matchedPaths.Contains(mod.FullPath)) continue;
                    matchedPaths.Add(mod.FullPath);
                    var cfFiles = await _curseForge.GetFilesAsync(match.ProjectId, gameVersion,
                        kind == MinecraftContentKind.Mods ? loader : MinecraftLoaderKind.Vanilla, ct,
                        filterLoader: kind == MinecraftContentKind.Mods);
                    var cfLatest = cfFiles.FirstOrDefault(f => f.ReleaseType == 1) ?? cfFiles.FirstOrDefault();
                    if (cfLatest == null)
                    {
                        matchedPaths.Remove(mod.FullPath);
                        continue;
                    }
                    if (string.Equals(cfLatest.FileId, match.File.FileId, StringComparison.OrdinalIgnoreCase))
                    {
                        upToDate++;
                        continue;
                    }
                    var cfProject = await _curseForge.GetProjectAsync(match.ProjectId, ct);
                    updates.Add(new ModUpdateInfo(match.ProjectId, cfProject?.Title ?? match.File.DisplayName,
                        match.File.DisplayName, cfLatest.DisplayName, cfLatest.FileId, mod.FullPath,
                        cfLatest.FileName, cfLatest.Url, cfLatest.Size, "", "CurseForge"));
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // CurseForge 指纹接口失败不影响 Modrinth 的更新结果；未命中项仍列为未知。
            }
        }
        var updatePaths = updates.Select(u => u.LocalPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in mods)
            if (!matchedPaths.Contains(mod.FullPath) && !updatePaths.Contains(mod.FullPath))
                unmatched.Add(mod.Name);
        return new ModUpdateCheckResult(mods.Count, matchedPaths.Count, upToDate, updates, unmatched);
    }

    public async Task<ModUpdateApplyResult> ApplyUpdateAsync(string gameDirectory, ModUpdateInfo update,
        string gameVersion, MinecraftLoaderKind loader, CancellationToken ct = default)
        => await ApplyUpdateAsync(gameDirectory, update, gameVersion, loader, MinecraftContentKind.Mods, ct);

    public async Task<ModUpdateApplyResult> ApplyUpdateAsync(string gameDirectory, ModUpdateInfo update,
        string gameVersion, MinecraftLoaderKind loader, MinecraftContentKind kind, CancellationToken ct = default)
    {
        string gameRoot = Path.GetFullPath(gameDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string contentRoot = Path.GetFullPath(MinecraftContentService.GetDirectory(gameDirectory, kind))
            .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string oldFull = Path.GetFullPath(update.LocalPath);
        if (!oldFull.StartsWith(contentRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("要更新的文件不在当前内容目录，已拒绝更新。");
        if (!File.Exists(oldFull))
            throw new FileNotFoundException("要更新的文件不存在", update.LocalPath);
        string newName = Path.GetFileName(update.NewFileName);
        if (string.IsNullOrWhiteSpace(newName) || !string.Equals(newName, update.NewFileName, StringComparison.Ordinal))
            throw new InvalidDataException("更新文件名无效，已拒绝更新。");
        string expectedTarget = Path.Combine(contentRoot, newName);
        if (!string.Equals(Path.GetFullPath(expectedTarget), oldFull, StringComparison.OrdinalIgnoreCase) &&
            File.Exists(expectedTarget))
            throw new IOException("目标文件已存在另一个同名文件，已中止更新，请先处理冲突。\n" + expectedTarget);

        // 防蠢：覆盖前先备份旧文件；安装失败或取消时恢复旧文件。
        string backupDir = Path.Combine(gameRoot, "backups", "content-updates",
            DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"), kind.ToString());
        Directory.CreateDirectory(backupDir);
        string backupPath = Path.Combine(backupDir, Path.GetFileName(oldFull));
        File.Copy(oldFull, backupPath, overwrite: true);

        string targetPath = "", title = "", latestVersion = "";
        int dependencies;
        try
        {
            if (string.Equals(update.Source, "CurseForge", StringComparison.OrdinalIgnoreCase))
            {
                string type = kind switch { MinecraftContentKind.ResourcePacks => "resourcepack", MinecraftContentKind.ShaderPacks => "shader", _ => "mod" };
                var cf = await _curseForge.InstallAsync(gameDirectory, update.ProjectId, type, gameVersion, loader, ct);
                targetPath = cf.TargetPath; title = cf.Title; latestVersion = cf.VersionNumber; dependencies = cf.InstalledDependencies;
            }
            else
            {
                string type = kind switch { MinecraftContentKind.ResourcePacks => "resourcepack", MinecraftContentKind.ShaderPacks => "shader", _ => "mod" };
                var result = await _modrinth.InstallAsync(gameDirectory, update.ProjectId, type, gameVersion, loader, ct);
                targetPath = result.TargetPath; title = result.Title; latestVersion = result.VersionNumber; dependencies = result.InstalledDependencies;
            }
            if (!Path.GetFullPath(targetPath).StartsWith(contentRoot, StringComparison.OrdinalIgnoreCase))
                throw new IOException("更新结果落在了当前内容目录之外，已中止更新。");
            if (!File.Exists(targetPath) || new FileInfo(targetPath).Length == 0)
                throw new IOException("更新后的文件不存在或为空。");
            if (!string.Equals(Path.GetFullPath(targetPath), oldFull, StringComparison.OrdinalIgnoreCase) && File.Exists(oldFull))
                File.Delete(oldFull);
        }
        catch (Exception ex)
        {
            try { File.Copy(backupPath, oldFull, overwrite: true); } catch { }
            try
            {
                if (targetPath.Length > 0 && !string.Equals(Path.GetFullPath(targetPath), oldFull, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(Path.GetFullPath(targetPath), Path.GetFullPath(expectedTarget), StringComparison.OrdinalIgnoreCase) &&
                    File.Exists(targetPath))
                    File.Delete(targetPath);
            }
            catch { }
            if (ex is OperationCanceledException) throw;
            throw new IOException("更新失败，已恢复旧文件；备份保存在 " + backupPath + "：" + ex.Message, ex);
        }
        return new ModUpdateApplyResult(title, update.LocalPath, targetPath, latestVersion, dependencies, backupPath);
    }
}
