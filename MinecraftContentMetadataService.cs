using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LyraMinecraft;

public sealed record MinecraftContentMetadata(
    string Title, string Version, string Id, string Loader, string Description,
    IReadOnlyList<string> Authors, string Source, int PackFormat = 0);

/// <summary>读取 mods / resourcepacks / shaderpacks 内部的名称、版本、作者等展示信息。</summary>
public static class MinecraftContentMetadataService
{
    public static MinecraftContentMetadata? Describe(string gameDirectory, MinecraftContentKind kind, string name)
    {
        string safe = Path.GetFileName(name);
        if (string.IsNullOrWhiteSpace(safe) || safe != name) return null;
        string dir = MinecraftContentService.GetDirectory(gameDirectory, kind);
        string? path = new[] { Path.Combine(dir, safe), Path.Combine(dir, safe + ".disabled") }
            .FirstOrDefault(File.Exists) ?? new[] { Path.Combine(dir, safe), Path.Combine(dir, safe + ".disabled") }
            .FirstOrDefault(Directory.Exists);
        if (path == null) return null;
        string fallbackTitle = safe.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase)
            ? safe[..^".disabled".Length] : safe;
        if (kind == MinecraftContentKind.Mods)
            return File.Exists(path) ? ReadModJar(path, fallbackTitle) : ReadDirectoryMod(path, fallbackTitle);
        return File.Exists(path) ? ReadPackZip(path, kind, fallbackTitle) : ReadPackDirectory(path, kind, fallbackTitle);
    }

    private static MinecraftContentMetadata? ReadModJar(string path, string fallbackTitle)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            var fabric = ReadEntryText(zip, "fabric.mod.json");
            if (fabric != null) return ParseFabric(fabric, fallbackTitle);
            var quilt = ReadEntryText(zip, "quilt.mod.json");
            if (quilt != null) return ParseQuilt(quilt, fallbackTitle);
            var toml = ReadEntryText(zip, "META-INF/neoforge.mods.toml")
                       ?? ReadEntryText(zip, "META-INF/mods.toml");
            if (toml != null) return ParseForge(toml, fallbackTitle);
            return new MinecraftContentMetadata(fallbackTitle, "", "", "unknown", "", Array.Empty<string>(), "file");
        }
        catch { return null; }
    }

    private static MinecraftContentMetadata ReadDirectoryMod(string path, string fallbackTitle)
    {
        string? fabric = ReadFileText(Path.Combine(path, "fabric.mod.json"));
        if (fabric != null) return ParseFabric(fabric, fallbackTitle);
        string? quilt = ReadFileText(Path.Combine(path, "quilt.mod.json"));
        if (quilt != null) return ParseQuilt(quilt, fallbackTitle);
        return new MinecraftContentMetadata(fallbackTitle, "", "", "unknown", "", Array.Empty<string>(), "folder");
    }

    private static MinecraftContentMetadata ParseFabric(string json, string fallbackTitle)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            var authors = new List<string>();
            if (r.TryGetProperty("authors", out var arr) && arr.ValueKind == JsonValueKind.Array)
                foreach (var a in arr.EnumerateArray())
                {
                    if (a.ValueKind == JsonValueKind.String) authors.Add(a.GetString() ?? "");
                    else if (a.ValueKind == JsonValueKind.Object && a.TryGetProperty("name", out var n) &&
                             n.ValueKind == JsonValueKind.String) authors.Add(n.GetString() ?? "");
                }
            return new MinecraftContentMetadata(
                GetString(r, "name", fallbackTitle), GetString(r, "version"), GetString(r, "id"),
                "Fabric", GetString(r, "description"), authors.Where(a => a.Length > 0).ToList(), "fabric.mod.json");
        }
        catch { return new MinecraftContentMetadata(fallbackTitle, "", "", "Fabric", "", Array.Empty<string>(), "fabric.mod.json"); }
    }

    private static MinecraftContentMetadata ParseQuilt(string json, string fallbackTitle)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            var loader = r.TryGetProperty("quilt_loader", out var q) && q.ValueKind == JsonValueKind.Object ? q : r;
            var meta = loader.TryGetProperty("metadata", out var m) && m.ValueKind == JsonValueKind.Object ? m : default;
            var authors = new List<string>();
            if (meta.ValueKind == JsonValueKind.Object && meta.TryGetProperty("contributors", out var contributors) &&
                contributors.ValueKind == JsonValueKind.Object)
                foreach (var c in contributors.EnumerateObject())
                    if (c.Value.ValueKind == JsonValueKind.String) authors.Add(c.Value.GetString() ?? "");
            return new MinecraftContentMetadata(
                GetString(meta, "name", fallbackTitle), GetString(loader, "version"), GetString(loader, "id"),
                "Quilt", GetString(meta, "description"), authors.Where(a => a.Length > 0).ToList(), "quilt.mod.json");
        }
        catch { return new MinecraftContentMetadata(fallbackTitle, "", "", "Quilt", "", Array.Empty<string>(), "quilt.mod.json"); }
    }

    private static MinecraftContentMetadata ParseForge(string toml, string fallbackTitle)
    {
        string version = TomlValue(toml, "version");
        string title = TomlValue(toml, "displayName");
        string description = TomlValue(toml, "description");
        string authors = TomlValue(toml, "authors");
        string modId = TomlValue(toml, "modId");
        // 没有顶层 version/displayName 时，回退到 [[mods]] 块里的字段。
        if (string.IsNullOrEmpty(title)) title = fallbackTitle;
        return new MinecraftContentMetadata(title, version, modId, "Forge / NeoForge", description,
            authors.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), "mods.toml");
    }

    private static string TomlValue(string toml, string key)
    {
        var m = Regex.Match(toml, @"(?m)^\s*" + Regex.Escape(key) + @"\s*=\s*(?:'([^']*)'|""([^""]*)""|([^\s#]+))");
        if (!m.Success) return "";
        return (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value).Trim();
    }

    private static MinecraftContentMetadata? ReadPackZip(string path, MinecraftContentKind kind, string fallbackTitle)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            var mcmeta = ReadEntryText(zip, "pack.mcmeta");
            string title = fallbackTitle, description = "";
            int packFormat = 0;
            if (mcmeta != null)
            {
                using var doc = JsonDocument.Parse(mcmeta);
                if (doc.RootElement.TryGetProperty("pack", out var p) && p.ValueKind == JsonValueKind.Object)
                {
                    var desc = p.TryGetProperty("description", out var d) ? d : default;
                    description = desc.ValueKind == JsonValueKind.String ? desc.GetString() ?? ""
                        : desc.ValueKind == JsonValueKind.Object ? desc.GetRawText() : "";
                    if (p.TryGetProperty("pack_format", out var pf) && pf.TryGetInt32(out int number)) packFormat = number;
                }
            }
            string loader = kind == MinecraftContentKind.ShaderPacks ? "Shader" : "ResourcePack";
            return new MinecraftContentMetadata(title, "", "", loader, description, Array.Empty<string>(), "pack.mcmeta", packFormat);
        }
        catch { return null; }
    }

    private static MinecraftContentMetadata ReadPackDirectory(string path, MinecraftContentKind kind, string fallbackTitle)
    {
        var zipLike = ReadFileText(Path.Combine(path, "pack.mcmeta"));
        string description = "";
        int packFormat = 0;
        if (zipLike != null)
        {
            try
            {
                using var doc = JsonDocument.Parse(zipLike);
                if (doc.RootElement.TryGetProperty("pack", out var p) && p.ValueKind == JsonValueKind.Object)
                {
                    var desc = p.TryGetProperty("description", out var d) ? d : default;
                    description = desc.ValueKind == JsonValueKind.String ? desc.GetString() ?? "" : "";
                    if (p.TryGetProperty("pack_format", out var pf) && pf.TryGetInt32(out int number)) packFormat = number;
                }
            }
            catch { }
        }
        return new MinecraftContentMetadata(fallbackTitle, "", "",
            kind == MinecraftContentKind.ShaderPacks ? "Shader" : "ResourcePack", description,
            Array.Empty<string>(), "pack.mcmeta", packFormat);
    }

    private static string? ReadEntryText(ZipArchive zip, string entryName)
    {
        var entry = zip.GetEntry(entryName) ??
                    zip.Entries.FirstOrDefault(e => e.FullName.Equals(entryName, StringComparison.OrdinalIgnoreCase));
        if (entry == null) return null;
        return ReadEntryText(entry);
    }

    private static string? ReadEntryText(ZipArchiveEntry entry)
    {
        try
        {
            if (entry.Length > 512 * 1024) return null;
            using var stream = entry.Open();
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch { return null; }
    }

    private static string? ReadFileText(string path) => File.Exists(path) ? File.ReadAllText(path) : null;

    private static string GetString(JsonElement element, string name, string fallback = "") =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() ?? fallback : fallback;
}
