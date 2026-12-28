using System.Text.Json;
using System.Text.RegularExpressions;

namespace LyraMinecraft;

internal static class LauncherStorage
{
    internal sealed class Preferences
    {
        public string GameDirectory { get; set; } = "";
        public string Username { get; set; } = "Player";
        public int MemoryMb { get; set; } = 2048;
        public int LoaderIndex { get; set; }
        public string? LoaderVersion { get; set; }
        public string Version { get; set; } = "";
        public string? Instance { get; set; }
        public bool RestoreMicrosoft { get; set; } = true;
        public bool MotionEnabled { get; set; } = true;
        public MinecraftLaunchOptions Options { get; set; } = new();
    }
    internal static Preferences ReadPreferences(string data, Action<string> warn)
    {
        string file = Path.Combine(data, "settings.json");
        Preferences p = new();
        try
        {
            if (File.Exists(file)) p = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(file)) ?? new();
            if (string.IsNullOrWhiteSpace(p.GameDirectory) || !Path.IsPathFullyQualified(p.GameDirectory)) p.GameDirectory = Path.Combine(data, ".minecraft");
            p.GameDirectory = Path.GetFullPath(p.GameDirectory);
        }
        catch (Exception ex) { warn("读取设置失败：" + ex.Message); p.GameDirectory = Path.Combine(data, ".minecraft"); }
        if (p.MemoryMb < 512) p.MemoryMb = 2048;
        if (string.IsNullOrWhiteSpace(p.Username)) p.Username = "Player";
        p.LoaderIndex = Math.Clamp(p.LoaderIndex, 0, 4);
        p.Version ??= ""; p.Options ??= new(); p.Options.ExtraJvmArgs ??= [];
        return p;
    }
    internal static void Save(string file, Preferences prefs)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(tmp, JsonSerializer.Serialize(prefs, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, file, true);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
    // 加载器实例元数据保存的是实际启动 ID；资源平台需要基础游戏版本。
    internal static string? BaseVersion(string root, string id)
    {
        if (string.IsNullOrEmpty(id) || Path.GetFileName(id) != id) return null;
        try
        {
            var path = Path.Combine(root, "versions", id, id + ".json");
            if (File.Exists(path))
            {
                using var json = JsonDocument.Parse(File.ReadAllText(path));
                if (json.RootElement.TryGetProperty("inheritsFrom", out var parent) && parent.GetString() is { Length: > 0 } s) return s;
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException) { }
        var match = Regex.Match(id, @"(?:^|[-_])((?:1|2\d)\.\d+(?:\.\d+)?)(?:$|[-_])");
        return match.Success ? match.Groups[1].Value : null;
    }
    internal static void CheckNewName(string root, string name)
    {
        if (name.Length == 0 || MinecraftLauncherService.SanitizeInstanceName(name) != name || Regex.IsMatch(name, @"[&%\^!()]|^(?:con|nul|prn|aux|com\d|lpt\d)(?:\.|$)", RegexOptions.IgnoreCase))
            throw new InvalidOperationException("请填写有效的实例名称（1–64 字，不能含路径或特殊符号）。");
        if (Path.Exists(MinecraftLauncherService.GetInstanceDirectory(root, name))) throw new IOException("已有同名目录，请换一个实例名。");
    }
}
