using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.System;

namespace LyraMinecraft;

internal sealed partial class MinecraftLauncherView
{
    private const string ContentBlue = "83D4FF", ContentMuted = "A4BBD2";
    private const int ContentPageSize = 16, DiscoverPageSize = 10;
    private ComboBox _contentType = null!;
    private TextBlock _contentPath = null!, _contentCount = null!;
    private StackPanel _contentRows = null!;
    private Button _contentBack = null!, _contentNext = null!;
    private int _contentPage, _contentRevision;
    private string? _contentRoot;

    private readonly ModrinthService _discoverService = new();
    private ComboBox _discoverType = null!;
    private TextBox _discoverQuery = null!;
    private TextBlock _discoverContext = null!, _discoverCount = null!;
    private StackPanel _discoverRows = null!;
    private Button _discoverBack = null!, _discoverNext = null!;
    private int _discoverPage, _discoverRevision;

    private TextBlock ContentLine(string text, int lines = 1, double size = 12,
        string color = ContentMuted, bool bold = false)
    {
        var label = Txt(text, size, color, bold);
        label.TextWrapping = lines > 1 ? TextWrapping.Wrap : TextWrapping.NoWrap;
        label.MaxLines = lines;
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        if (text.Length > 26) ToolTipService.SetToolTip(label, text);
        return label;
    }

    private static string ContentSize(long bytes) => bytes switch
    {
        >= 1073741824 => $"{bytes / 1073741824d:0.##} GB",
        >= 1048576 => $"{bytes / 1048576d:0.##} MB",
        >= 1024 => $"{bytes / 1024d:0.#} KB",
        _ => $"{bytes} B"
    };

    private FrameworkElement BuildContentPage()
    {
        _contentType = Id(Choice("模组", "资源包", "光影包"), "ContentKind", "本地内容类型");
        _contentType.Width = 112;
        _contentPath = Txt("", 12, ContentMuted);
        _contentPath.TextWrapping = TextWrapping.Wrap;
        _contentPath.IsTextSelectionEnabled = true;
        _contentCount = Txt("", 13, ContentBlue, true);
        _contentCount.VerticalAlignment = VerticalAlignment.Center;
        _contentRows = Stack(8);
        _contentBack = Btn("上一页", () => ContentLoad(_contentPage - 1));
        _contentNext = Btn("下一页", () => ContentLoad(_contentPage + 1));
        _contentBack.IsEnabled = _contentNext.IsEnabled = false;
        _contentType.SelectionChanged += (_, _) => ContentLoad(0);
        return Stack(12,
            Panel(Stack(10,
                Pair(Txt("本地内容", 19, "F3F8FF", true), Row(8, _contentType, Btn("刷新", RefreshContent, false, "\uE72C"))),
                Pair(_contentPath, Btn("打开目录", OpenContentFolder, false, "\uE8B7")),
                Pair(_contentCount, Row(6, _contentBack, _contentNext))), 16),
            _contentRows);
    }

    private void RefreshContent() => ContentLoad(_contentPage);

    private async void OpenContentFolder()
    {
        if (Busy) return;
        try
        {
            var path = MinecraftContentService.GetDirectory(TargetDirectory(), (MinecraftContentKind)_contentType.SelectedIndex);
            Directory.CreateDirectory(path);
            if (!await Launcher.LaunchFolderAsync(await Windows.Storage.StorageFolder.GetFolderFromPathAsync(path)))
                Note("无法打开目录：" + path, true);
        }
        catch (Exception ex) { Note(ex.Message, true); }
    }

    // 只在后台解读当前页。切换目录、类别或页码后，旧任务不得覆盖新列表。
    private async void ContentLoad(int page)
    {
        if (_contentRows is null || _contentType.SelectedIndex < 0) return;
        int revision = ++_contentRevision;
        _contentBack.IsEnabled = _contentNext.IsEnabled = false;
        _contentRows.Children.Clear();
        _contentCount.Text = "正在读取本地内容…";
        _contentPath.Text = "";
        try
        {
            string root = TargetDirectory();
            if (string.IsNullOrWhiteSpace(root)) throw new InvalidOperationException("请先选择游戏目录。");
            if (!string.Equals(_contentRoot, root, StringComparison.OrdinalIgnoreCase)) page = 0;
            _contentRoot = root;
            var kind = (MinecraftContentKind)_contentType.SelectedIndex;
            _contentPath.Text = MinecraftContentService.GetDirectory(root, kind);
            var items = await Task.Run(() => MinecraftContentService.List(root, kind));
            if (revision != _contentRevision) return;
            int pages = Math.Max(1, (items.Count + ContentPageSize - 1) / ContentPageSize);
            _contentPage = Math.Clamp(page, 0, pages - 1);
            var visible = items.Skip(_contentPage * ContentPageSize).Take(ContentPageSize).ToArray();
            var entries = await Task.Run(() => visible.Select(item =>
            {
                MinecraftContentMetadata? metadata;
                try { metadata = MinecraftContentMetadataService.Describe(root, kind, Path.GetFileName(item.FullPath)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { metadata = null; }
                return (item, metadata);
            }).ToArray());
            if (revision != _contentRevision) return;
            _contentCount.Text = $"共 {items.Count} 项  ·  已启用 {items.Count(i => i.Enabled)}  ·  {_contentPage + 1} / {pages} 页";
            _contentBack.IsEnabled = _contentPage > 0;
            _contentNext.IsEnabled = _contentPage + 1 < pages;
            if (items.Count == 0)
                _contentRows.Children.Add(Panel(Txt($"此目录还没有{_contentType.SelectedItem}。可在资源发现页搜索并下载。", 13, ContentMuted), 16));
            foreach (var (item, metadata) in entries)
                _contentRows.Children.Add(ContentCard(root, kind, item, metadata, revision));
        }
        catch (Exception ex)
        {
            if (revision != _contentRevision) return;
            _contentCount.Text = "读取失败，请刷新重试";
            Note("无法读取本地内容：" + ex.Message, true);
        }
    }

    private Border ContentCard(string root, MinecraftContentKind kind, MinecraftContentItem item,
        MinecraftContentMetadata? meta, int revision)
    {
        string title = string.IsNullOrWhiteSpace(meta?.Title) ? item.Name : meta.Title;
        var facts = new List<string> { item.Enabled ? "已启用" : "已禁用", item.IsDirectory ? "文件夹" : ContentSize(item.Size) };
        if (meta != null)
        {
            if (meta.Loader is not ("" or "unknown" or "ResourcePack" or "Shader")) facts.Add(meta.Loader);
            if (meta.Version.Length > 0) facts.Add(meta.Version);
            if (meta.PackFormat > 0) facts.Add($"包格式 {meta.PackFormat}");
            if (meta.Authors.Count != 0) facts.Add(string.Join("、", meta.Authors));
        }
        var info = Stack(4, ContentLine(title, 2, 15, "F3F8FF", true),
            ContentLine(string.Join("  ·  ", facts), 2, 12, item.Enabled ? ContentBlue : ContentMuted));
        string file = Path.GetFileName(item.FullPath);
        if (title != file) info.Children.Add(ContentLine(file));
        var toggle = Btn(item.Enabled ? "禁用" : "启用", () => Change(false));
        var delete = Btn("删除", () => Change(true));
        delete.Foreground = Brush("FFADAC");
        var body = Stack(6, Pair(info, Row(6, toggle, delete)));
        if (!string.IsNullOrWhiteSpace(meta?.Description)) body.Children.Add(ContentLine(meta.Description, 2));
        return Panel(body, 14);

        async void Change(bool remove)
        {
            if (Busy || revision != _contentRevision) return;
            string action = remove ? "删除" : item.Enabled ? "禁用" : "启用";
            await Work($"正在{action} {item.Name}", async ct =>
            {
                if (remove && !await Confirm(item.IsDirectory ? "永久删除文件夹？" : "永久删除文件？",
                    item.FullPath + (item.IsDirectory ? "\n\n将同时删除其中的全部文件和子目录。" : "\n\n此操作不可撤销。"), "永久删除")) return;
                if (revision != _contentRevision || !string.Equals(root, TargetDirectory(), StringComparison.OrdinalIgnoreCase)) return;
                try
                {
                    await Task.Run(() =>
                    {
                        ct.ThrowIfCancellationRequested();
                        // 服务以去后缀的名字操作。若启用和禁用副本同时存在，不能误删另一份。
                        string name = item.Name;
                        if (string.IsNullOrWhiteSpace(name) || name.EndsWith('.') || name.EndsWith(' '))
                            throw new IOException("文件名异常，请在文件夹中处理。");
                        string other = Path.Combine(MinecraftContentService.GetDirectory(root, kind), item.Enabled ? name + ".disabled" : name);
                        if (Path.Exists(other)) throw new IOException("存在同名启用和禁用副本，请先在文件夹中处理冲突。");
                        bool exists = item.IsDirectory ? Directory.Exists(item.FullPath) : File.Exists(item.FullPath);
                        if (!exists) throw new IOException("文件或文件夹已变化，请刷新后重试。");
                        bool ok = remove ? MinecraftContentService.Delete(root, kind, name)
                                         : MinecraftContentService.SetEnabled(root, kind, name, !item.Enabled);
                        if (!ok) throw new IOException($"{action}失败，请检查目录权限或文件是否被占用。");
                    }, ct);
                    Note($"已{action}：{item.Name}");
                }
                finally { RefreshContent(); }
            });
        }
    }

    private FrameworkElement BuildDiscoverPage()
    {
        _discoverType = Id(Choice("模组", "资源包", "光影包", "整合包"), "DiscoverKind", "资源类型");
        _discoverType.Width = 110;
        _discoverQuery = Id(Entry("输入关键词，留空浏览热门项目"), "ModrinthQuery", "资源搜索");
        _discoverQuery.MaxLength = 200;
        _discoverContext = Txt("", 12, ContentMuted);
        _discoverContext.TextWrapping = TextWrapping.Wrap;
        _discoverCount = Txt("", 13, ContentBlue, true);
        _discoverCount.VerticalAlignment = VerticalAlignment.Center;
        _discoverBack = Btn("上一页", () => DiscoverSearch(_discoverPage - 1));
        _discoverNext = Btn("下一页", () => DiscoverSearch(_discoverPage + 1));
        _discoverRows = Stack(8);
        _discoverQuery.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Enter) return;
            e.Handled = true;
            DiscoverSearch(0);
        };
        _discoverType.SelectionChanged += (_, _) => ResetDiscovery();
        _discoverQuery.TextChanged += (_, _) => ResetDiscovery();
        ResetDiscovery();
        return Stack(12,
            Panel(Stack(10,
                Txt("Modrinth 资源发现", 19, "F3F8FF", true),
                Pair(_discoverQuery, Row(8, _discoverType, Btn("搜索", () => DiscoverSearch(0), true, "\uE721"))),
                _discoverContext,
                Pair(_discoverCount, Row(6, _discoverBack, _discoverNext))), 16),
            _discoverRows);
    }

    private string DiscoverKind => _discoverType.SelectedIndex switch
    {
        1 => "resourcepack", 2 => "shader", 3 => "modpack", _ => "mod"
    };

    private void ResetDiscovery()
    {
        ++_discoverRevision;
        if (_discoverRows is null) return;
        _discoverPage = 0;
        _discoverRows.Children.Clear();
        _discoverBack.IsEnabled = _discoverNext.IsEnabled = false;
        _discoverCount.Text = "等待搜索";
        string version = GameVersion;
        string filter = DiscoverKind is "resourcepack" or "shader" ? "仅按游戏版本筛选"
            : LoaderKind != MinecraftLoaderKind.Vanilla ? LoaderKind.ToString()
            : DiscoverKind == "mod" ? "原版可浏览，安装模组前请先选择加载器" : "全部加载器";
        _discoverContext.Text = string.IsNullOrWhiteSpace(version) ? "请先选择游戏版本。" : $"Minecraft {version}  ·  {filter}";
    }

    private async void DiscoverSearch(int page)
    {
        if (Busy || page < 0) return;
        string version = GameVersion, query = _discoverQuery.Text.Trim(), kind = DiscoverKind;
        if (string.IsNullOrWhiteSpace(version)) { Note("请先选择游戏版本，再搜索资源。", true); return; }
        var loader = LoaderKind;
        int revision = _discoverRevision;
        await Work("正在搜索 Modrinth…", async ct =>
        {
            // 多取一项判断是否确有下一页，偏移仍按完整页长计算。
            var hits = await _discoverService.SearchAsync(query, kind, version, loader,
                DiscoverPageSize + 1, page * DiscoverPageSize, ct);
            ct.ThrowIfCancellationRequested();
            if (revision != _discoverRevision) return;
            int current = ++_discoverRevision;
            _discoverPage = page;
            _discoverBack.IsEnabled = page > 0;
            _discoverNext.IsEnabled = hits.Count > DiscoverPageSize;
            _discoverCount.Text = $"第 {page + 1} 页  ·  本页 {Math.Min(hits.Count, DiscoverPageSize)} 项";
            _discoverRows.Children.Clear();
            if (hits.Count == 0)
                _discoverRows.Children.Add(Panel(Txt("没有找到匹配项目，请尝试其他关键词或游戏版本。", 13, ContentMuted), 16));
            foreach (var hit in hits.Take(DiscoverPageSize))
                _discoverRows.Children.Add(DiscoverCard(hit, kind, version, loader, current));
        });
    }

    private Border DiscoverCard(ModrinthSearchHit hit, string kind, string version, MinecraftLoaderKind loader, int revision)
    {
        bool pack = kind == "modpack";
        var title = ContentLine(hit.Title, 2, 16, "F3F8FF", true);
        var credit = ContentLine($"{hit.Author}  ·  {hit.Downloads:N0} 次下载", 1, 12, ContentBlue);
        var details = Stack(4);
        details.Visibility = Visibility.Collapsed;
        var body = Stack(7);
        Button install = null!;
        install = Btn(pack ? "去导入" : "下载", Install, true);
        var versions = Btn("兼容版本", ShowVersions);
        if (kind == "mod" && loader == MinecraftLoaderKind.Vanilla) install.IsEnabled = false;
        if (!pack) ToolTipService.SetToolTip(install, "下载最新匹配版本及其必需依赖");
        var lead = new Border { Width = 48, Height = 48, CornerRadius = new(11), Background = Brush("243F5B"), Child = Icon("\uE8B7", 20) };
        if (Uri.TryCreate(hit.IconUrl, UriKind.Absolute, out var url) && url.Scheme == "https" && url.Host == "cdn.modrinth.com")
        {
            var image = new BitmapImage { DecodePixelWidth = 96 };
            image.ImageOpened += (_, _) => lead.Child = null;
            image.UriSource = url;
            lead.Background = new ImageBrush { ImageSource = image, Stretch = Stretch.UniformToFill };
        }
        var summary = Stack(4, title, credit);
        var head = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() } };
        Grid.SetColumn(summary, 1); head.Children.Add(lead); head.Children.Add(summary);
        body.Children.Add(Pair(head, Row(6, versions, install)));
        if (!string.IsNullOrWhiteSpace(hit.Description)) body.Children.Add(ContentLine(hit.Description, 3, 13));
        body.Children.Add(details);
        return Panel(body, 14);

        async void ShowVersions()
        {
            if (Busy || revision != _discoverRevision) return;
            if (details.Children.Count > 0)
            {
                details.Visibility = details.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
                return;
            }
            await Work("正在查询兼容版本…", async ct =>
            {
                var matches = await _discoverService.GetVersionsAsync(hit.ProjectId, version, loader, ct,
                    filterLoader: kind is "mod" or "modpack");
                ct.ThrowIfCancellationRequested();
                if (revision != _discoverRevision) return;
                details.Visibility = Visibility.Visible;
                if (matches.Count == 0)
                {
                    details.Children.Add(Txt("未找到匹配版本。", 12, "FFBC9F"));
                    install.IsEnabled = false;
                    return;
                }
                details.Children.Add(Txt($"Minecraft {version}  ·  匹配 {matches.Count} 个版本，按发布时间倒序显示最近 3 个", 12, ContentBlue));
                foreach (var match in matches.Take(3))
                {
                    var file = match.Files.FirstOrDefault(f => f.Primary) ?? match.Files.FirstOrDefault();
                    string number = string.IsNullOrWhiteSpace(match.VersionNumber) ? match.Name : match.VersionNumber;
                    var facts = new List<string> { number };
                    if (match.Loaders.Count > 0) facts.Add(string.Join(" / ", match.Loaders));
                    if (match.DatePublished != default) facts.Add(match.DatePublished.ToString("yyyy-MM-dd"));
                    if (file != null) facts.Add(ContentSize(file.Size));
                    int required = match.Dependencies.Count(d => d.DependencyType == "required");
                    if (required > 0) facts.Add($"{required} 个必需依赖");
                    details.Children.Add(ContentLine(string.Join("  ·  ", facts), 2));
                }
            });
        }

        async void Install()
        {
            if (Busy || revision != _discoverRevision) return;
            if (pack) { PreparePack(hit.ProjectId); return; }
            if (string.IsNullOrWhiteSpace(GameVersion) || version != GameVersion || loader != LoaderKind)
            {
                ResetDiscovery();
                Note("游戏版本或加载器已变化，请重新搜索。", true);
                return;
            }
            await Work($"正在下载 {hit.Title} 及必需依赖…", async ct =>
            {
                string root = TargetDirectory();
                if (string.IsNullOrWhiteSpace(root)) throw new InvalidOperationException("请先选择游戏目录。");
                try
                {
                    var result = await Task.Run(() => _discoverService.InstallAsync(root, hit.ProjectId, kind, version, loader, ct), ct);
                    ct.ThrowIfCancellationRequested();
                    string message = $"已下载 {result.Title} {result.VersionNumber}  ·  处理依赖 {result.InstalledDependencies} 项";
                    Note(message);
                    if (revision == _discoverRevision)
                    {
                        install.IsEnabled = false;
                        body.Children.Add(ContentLine(message, 2, 12, ContentBlue));
                    }
                }
                finally { RefreshContent(); }
            });
        }
    }
}
