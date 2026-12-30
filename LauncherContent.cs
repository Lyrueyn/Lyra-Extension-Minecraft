using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.System;

namespace LyraMinecraft;

internal sealed partial class MinecraftLauncherView
{
    private const string ContentBlue = Sky, ContentMuted = Muted;
    private const int ContentPageSize = 16, DiscoverPageSize = 10;
    private ComboBox _contentType = null!;
    private TextBlock _contentPath = null!, _contentCount = null!, _contentTarget = null!;
    private StackPanel _contentRows = null!;
    private Button _contentBack = null!, _contentNext = null!;
    private Button _contentCheckUpdates = null!;
    private int _contentPage, _contentRevision;
    private string? _contentRoot;

    private readonly ModDiscoveryService _discoverService = new();
    private readonly MinecraftModUpdateService _modUpdateService = new();
    private ComboBox _discoverSource = null!;
    private ComboBox _discoverType = null!;
    private TextBox _discoverQuery = null!;
    private TextBlock _discoverContext = null!, _discoverCount = null!;
    private StackPanel _discoverRows = null!;
    private Grid _discoverSummary = null!;
    private Border _discoverSuggestions = null!;
    private string? _suggestedKind;
    private string _discoverTerm = "";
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

    // 图标占固定宽度，文字列获得余下空间，长路径和项目名称不会挤走操作按钮。
    private static Grid ContentLead(FrameworkElement icon, FrameworkElement text)
    {
        var grid = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() } };
        Grid.SetColumn(text, 1);
        grid.Children.Add(icon);
        grid.Children.Add(text);
        return grid;
    }

    // 窗口缩放只调整行列，不重读元数据、不丢失已展开的兼容版本。
    private static Grid ContentTiles(IEnumerable<FrameworkElement> tiles, bool suggestions = false)
    {
        var grid = new Grid { RowSpacing = 10, ColumnSpacing = 10 };
        foreach (var tile in tiles) grid.Children.Add(tile);
        void ArrangeTiles(double width)
        {
            int columns = Math.Min(grid.Children.Count, suggestions ? (width >= 800 ? 4 : 2) : (width >= 990 ? 2 : 1));
            if (columns == grid.ColumnDefinitions.Count) return;
            grid.ColumnDefinitions.Clear();
            grid.RowDefinitions.Clear();
            for (int i = 0; i < columns; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < grid.Children.Count; i++)
            {
                if (i % columns == 0) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetRow((FrameworkElement)grid.Children[i], i / columns);
                Grid.SetColumn((FrameworkElement)grid.Children[i], i % columns);
            }
        }
        ArrangeTiles(0);
        grid.SizeChanged += (_, e) => ArrangeTiles(e.NewSize.Width);
        return grid;
    }

    private static void ContentPager(Button back, Button next, bool hasBack, bool hasNext)
    {
        back.Visibility = hasBack ? Visibility.Visible : Visibility.Collapsed;
        next.Visibility = hasNext ? Visibility.Visible : Visibility.Collapsed;
        if (back.Parent is StackPanel pager) pager.Visibility = hasBack || hasNext ? Visibility.Visible : Visibility.Collapsed;
    }

    private FrameworkElement BuildContentPage()
    {
        _contentType = Id(Choice("模组", "资源包", "光影包"), "ContentKind", "已安装内容类型");
        _contentType.Width = 112;
        _contentTarget = Id(ContentLine("", 1, 18, Ink, true), "ContentTarget");
        _contentPath = Id(ContentLine("", 2, 13), "ContentPath");
        _contentPath.IsTextSelectionEnabled = true;
        _contentCount = Id(Txt("", 13, ContentBlue, true), "ContentCount");
        _contentRows = Stack(10);
        _contentBack = Id(Btn("上一页", () => ContentLoad(_contentPage - 1)), "ContentBack");
        _contentNext = Id(Btn("下一页", () => ContentLoad(_contentPage + 1)), "ContentNext");
        var pager = Row(6, _contentBack, _contentNext);
        pager.HorizontalAlignment = HorizontalAlignment.Right;
        ContentPager(_contentBack, _contentNext, false, false);
        _contentType.SelectionChanged += (_, _) => ContentLoad(0);
        var refresh = Id(Btn("刷新", RefreshContent, false, "\uE72C"), "ContentRefresh");
        var open = Id(Btn("打开目录", OpenContentFolder, false, "\uE8B7"), "ContentOpen");
        _contentCheckUpdates = Id(Btn("检查更新", CheckModUpdates, false, "\uE72C"), "ContentCheckUpdates");
        return Stack(12,
            Panel(Stack(12,
                Pair(WithArt("Content", Stack(2, _contentTarget, _contentCount)), Row(8, _contentType, _contentCheckUpdates, refresh)),
                Pair(_contentPath, open)), 18),
            pager, _contentRows);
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
        if (_disposed || _contentRows is null || _contentType.SelectedIndex < 0) return;
        int revision = ++_contentRevision;
        ContentPager(_contentBack, _contentNext, false, false);
        _contentRows.Children.Clear();
        _contentTarget.Text = ActiveName;
        ToolTipService.SetToolTip(_contentTarget, ActiveName);
        _contentCount.Text = "正在读取已安装内容…";
        _contentPath.Text = "";
        try
        {
            string root = TargetDirectory();
            if (string.IsNullOrWhiteSpace(root)) throw new InvalidOperationException("请先选择游戏目录。");
            if (!string.Equals(_contentRoot, root, StringComparison.OrdinalIgnoreCase)) page = 0;
            _contentRoot = root;
            var kind = (MinecraftContentKind)_contentType.SelectedIndex;
            _contentCheckUpdates.Visibility = Visibility.Visible;
            _contentPath.Text = MinecraftContentService.GetDirectory(root, kind);
            ToolTipService.SetToolTip(_contentPath, _contentPath.Text);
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
            _contentCount.Text = $"共 {items.Count} 项  ·  已启用 {items.Count(i => i.Enabled)}" +
                (pages > 1 ? $"  ·  {_contentPage + 1} / {pages} 页" : "");
            ContentPager(_contentBack, _contentNext, _contentPage > 0, _contentPage + 1 < pages);
            if (items.Count == 0)
            {
                string label = $"{_contentType.SelectedItem}";
                string format = kind == MinecraftContentKind.Mods ? ".jar 文件" : ".zip 文件或文件夹";
                var discover = Id(Btn($"去下载{label}", () =>
                {
                    if (Busy || revision != _contentRevision) return;
                    _discoverType.SelectedIndex = (int)kind;
                    _discoverQuery.Text = "";
                    ResetDiscovery();
                    Navigate(PageId.Discover);
                }, true, "\uE721"), "ContentDiscover");
                var empty = SectionText($"还没有{label}", $"也可将 {format}放入上方目录，再刷新。");
                _contentRows.Children.Add(Panel(Pair(WithArt("Discover", empty, 62), discover), 22));
                return;
            }
            _contentRows.Children.Add(ContentTiles(entries.Select(entry => ContentCard(root, kind, entry.item, entry.metadata, revision))));
        }
        catch (Exception ex)
        {
            if (revision != _contentRevision) return;
            _contentCount.Text = "读取失败，请刷新重试";
            Note("无法读取已安装内容：" + ex.Message, true);
        }
    }

    private async void CheckModUpdates()
    {
        if (Busy) return;
        string root = TargetDirectory(), version = GameVersion;
        var loader = LoaderKind;
        var kind = (MinecraftContentKind)_contentType.SelectedIndex;
        string kindName = _contentType.SelectedItem?.ToString() ?? "内容";
        int revision = _contentRevision;
        if (string.IsNullOrWhiteSpace(root)) { Note("请先选择游戏目录。", true); return; }
        if (string.IsNullOrWhiteSpace(version))
        {
            Note("请先在启动页选择游戏版本，再检查更新。", true);
            return;
        }
        if (kind == MinecraftContentKind.Mods && loader == MinecraftLoaderKind.Vanilla)
        {
            Note("请先在启动页选择模组加载器，再检查更新。", true);
            return;
        }
        await Work($"正在检查{kindName}更新…", async ct =>
        {
            var r = await Task.Run(() => _modUpdateService.CheckUpdatesAsync(root, kind, version, loader, ct), ct);
            if (_disposed || revision != _contentRevision ||
                !string.Equals(root, TargetDirectory(), StringComparison.OrdinalIgnoreCase) ||
                version != GameVersion || loader != LoaderKind ||
                (int)kind != _contentType.SelectedIndex) return;
            if (r.Updates.Count == 0)
            {
                string hint = r.CheckedFiles == 0 ? $"当前目录没有已启用的{kindName}文件。"
                    : r.MatchedFiles == 0 ? $"这些{kindName}未在 Modrinth 或 CurseForge 找到匹配版本。"
                    : $"已检查 {r.CheckedFiles} 个{kindName}，均为最新兼容版本。";
                Note(hint);
                return;
            }
            var panel = Stack(8);
            var updates = r.Updates.ToList();
            panel.Children.Add(Pair(SectionText($"发现 {updates.Count} 个可更新{kindName}",
                $"已检查 {r.CheckedFiles} 个 · 匹配 {r.MatchedFiles} 个 · 已是最新 {r.UpToDateFiles} 个"),
                Btn("全部更新", () => UpdateAllContent(updates, root, version, loader, kind), true)));
            foreach (var found in updates)
            {
                var update = found;
                var row = Pair(Stack(3, Txt(update.Title, 15, Ink, true),
                    ContentLine($"当前 {update.CurrentVersion}  →  最新 {update.LatestVersion}", 2, 12, ContentBlue)),
                    Btn("更新", () => ApplyModUpdate(update, root, version, loader, kind), true));
                panel.Children.Add(row);
            }
            _contentRows.Children.Insert(0, Panel(panel, 16));
            Note($"发现 {r.Updates.Count} 个可更新{kindName}");
        });
    }

    private async void ApplyModUpdate(ModUpdateInfo update, string root, string version,
        MinecraftLoaderKind loader, MinecraftContentKind kind)
    {
        if (Busy) return;
        await Work($"正在更新 {update.Title}…", async ct =>
        {
            var result = await Task.Run(() => _modUpdateService.ApplyUpdateAsync(root, update, version, loader, kind, ct), ct);
            ct.ThrowIfCancellationRequested();
            Note($"已更新 {result.Title} → {result.LatestVersion}（依赖 {result.InstalledDependencies} 项；旧文件已备份）");
        });
        if (!_disposed) RefreshContent();
    }

    private async void UpdateAllContent(IReadOnlyList<ModUpdateInfo> updates, string root, string version,
        MinecraftLoaderKind loader, MinecraftContentKind kind)
    {
        if (Busy || updates.Count == 0) return;
        if (!await Confirm("更新全部内容？",
            $"将逐个更新 {updates.Count} 个文件。\n每个旧文件都会先备份到游戏目录的 backups/content-updates；任何一项失败都会恢复旧文件并继续尝试其余项目。\n\n更新过程中请不要启动游戏。", "全部更新")) return;
        int ok = 0, failed = 0;
        foreach (var update in updates)
        {
            if (Busy || _disposed) break;
            await Work($"正在更新 {update.Title}…", async ct =>
            {
                try
                {
                    var result = await Task.Run(() => _modUpdateService.ApplyUpdateAsync(root, update, version, loader, kind, ct), ct);
                    ct.ThrowIfCancellationRequested();
                    ok++;
                    Note($"已更新 {result.Title} → {result.LatestVersion}（依赖 {result.InstalledDependencies} 项；旧文件已备份）");
                }
                catch
                {
                    failed++;
                    throw;
                }
            });
        }
        if (_disposed) return;
        RefreshContent();
        Note($"全部更新结束：成功 {ok} 个，失败 {failed} 个。旧文件备份在 backups/content-updates。", failed > 0);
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
        var info = Stack(4, ContentLine(title, 2, 15, Ink, true),
            ContentLine(string.Join("  ·  ", facts), 2, 12, item.Enabled ? ContentBlue : ContentMuted));
        string file = Path.GetFileName(item.FullPath);
        if (title != file) info.Children.Add(ContentLine(file));
        var toggle = Btn(item.Enabled ? "禁用" : "启用", () => Change(false));
        var delete = Btn("删除", () => Change(true));
        delete.Foreground = Brush(Danger);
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
        _discoverSource = Id(Choice("Modrinth", "CurseForge"), "DiscoverSource", "资源来源");
        _discoverSource.Width = 142;
        _discoverQuery = Id(Entry("搜索项目名称或关键词"), "DiscoverQuery", "资源搜索");
        _discoverQuery.MaxLength = 200;
        _discoverContext = Id(Txt("", 13, ContentMuted), "DiscoverContext");
        _discoverCount = Id(Txt("", 14, ContentBlue, true), "DiscoverCount");
        _discoverBack = Id(Btn("上一页", () => DiscoverSearch(_discoverPage - 1)), "DiscoverBack");
        _discoverNext = Id(Btn("下一页", () => DiscoverSearch(_discoverPage + 1)), "DiscoverNext");
        _discoverSummary = Pair(_discoverCount, Row(6, _discoverBack, _discoverNext));
        _discoverSuggestions = Panel(Stack(0), 18);
        _discoverRows = Stack(10);
        _discoverQuery.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Enter) return;
            e.Handled = true;
            DiscoverSearch(0);
        };
        _discoverType.SelectionChanged += (_, _) => ResetDiscovery();
        _discoverSource.SelectionChanged += (_, _) => ResetDiscovery();
        // TextChanged 也可能在推荐按钮已发起请求后才触发，不能作废刚提交的同一关键词。
        _discoverQuery.TextChanged += (_, _) =>
        {
            if (_discoverQuery.Text.Trim() != _discoverTerm) ResetDiscovery();
        };
        var popular = Id(Btn("浏览热门", () => DiscoverTerm(""), false, "\uE734"), "DiscoverPopular");
        var search = Id(Btn("搜索", () => DiscoverSearch(0), true, "\uE721"), "DiscoverSearch");
        var source = WithArt("Discover", Stack(3, Row(8, Txt("下载资源", 20, Ink, true), _discoverSource), _discoverContext), 52);
        ResetDiscovery();
        return Stack(12,
            Panel(Stack(15, Pair(source, popular), Pair(_discoverQuery, Row(8, _discoverType, search))), 18),
            _discoverSummary, _discoverRows, _discoverSuggestions);
    }

    private string DiscoverKind => _discoverType.SelectedIndex switch
    {
        1 => "resourcepack", 2 => "shader", 3 => "modpack", _ => "mod"
    };

    private ModSource DiscoverSource => _discoverSource.SelectedIndex == 1 ? ModSource.CurseForge : ModSource.Modrinth;
    private string DiscoverSourceName => DiscoverSource == ModSource.CurseForge ? "CurseForge" : "Modrinth";

    private void DiscoverTerm(string term)
    {
        if (Busy) return;
        _discoverQuery.Text = term;
        DiscoverSearch(0);
    }

    private FrameworkElement SuggestedSearches(string kind)
    {
        // 这些是本地关键词，并非联网拉取的项目或排行。
        (string topic, string term, string glyph)[] terms = kind switch
        {
            "resourcepack" => [("高清材质", "Faithful", "\uE91B"), ("简约风格", "Bare Bones", "\uE790"),
                ("界面美化", "GUI", "\uECAA"), ("生物动画", "Fresh Animations", "\uE768")],
            "shader" => [("自然光照", "Complementary", "\uE706"), ("轻量光影", "MakeUp", "\uE945"),
                ("电影质感", "Bliss", "\uE8B2"), ("原版风格", "Vanilla", "\uE790")],
            "modpack" => [("性能优化", "Fabulously Optimized", "\uE945"), ("机械自动化", "Create", "\uE713"),
                ("冒险探索", "Adventure", "\uE707"), ("空岛生存", "Skyblock", "\uE753")],
            _ => [("渲染优化", "Sodium", "\uE945"), ("小地图", "Minimap", "\uE707"),
                ("合成配方", "JEI", "\uE8FD"), ("机械自动化", "Create", "\uE713")]
        };
        var cards = terms.Select((item, index) =>
        {
            var button = Id(Btn($"{item.topic}：{item.term}", () => DiscoverTerm(item.term)), $"DiscoverSuggestion{index}");
            button.HorizontalAlignment = button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.VerticalAlignment = VerticalAlignment.Stretch;
            button.Padding = new Thickness(14, 15, 14, 15);
            var icon = Icon(item.glyph, 20);
            icon.Foreground = Brush(index % 2 == 0 ? Sky : Mint);
            button.Content = ContentLead(icon, Stack(4, Txt(item.topic, 15, Ink, true), ContentLine(item.term, 2, 13, ContentBlue)));
            return button;
        });
        return Stack(12, Txt($"{_discoverType.SelectedItem}推荐搜索", 16, Ink, true), ContentTiles(cards, true));
    }

    private void ResetDiscovery()
    {
        ++_discoverRevision;
        if (_disposed || _discoverRows is null) return;
        _discoverTerm = _discoverQuery.Text.Trim();
        _discoverPage = 0;
        _discoverRows.Children.Clear();
        _discoverRows.Visibility = _discoverSummary.Visibility = Visibility.Collapsed;
        _discoverSuggestions.Visibility = Visibility.Visible;
        ContentPager(_discoverBack, _discoverNext, false, false);
        string version = GameVersion;
        bool hasVersion = !string.IsNullOrWhiteSpace(version);
        string filter = DiscoverKind is "resourcepack" or "shader" ? "仅按游戏版本筛选"
            : LoaderKind != MinecraftLoaderKind.Vanilla ? LoaderKind.ToString()
            : DiscoverKind == "mod" ? "原版仅浏览，安装需加载器" : "全部加载器";
        string sourceName = DiscoverSourceName;
        _discoverContext.Text = hasVersion ? $"{sourceName}  ·  Minecraft {version}  ·  {filter}" : sourceName + " · 按游戏版本筛选兼容资源";
        string key = sourceName + ":" + (hasVersion ? DiscoverKind : DiscoverKind + ":offline");
        if (_suggestedKind == key) return;
        _suggestedKind = key;
        var suggestions = SuggestedSearches(DiscoverKind);
        _discoverSuggestions.Child = hasVersion ? suggestions : Stack(14,
            Pair(Txt("搜索前请先选择游戏版本。", 14, Ink, true),
                Id(Btn("选择版本", () => Navigate(PageId.Home), true), "DiscoverChooseVersion")), suggestions);
    }

    private async void DiscoverSearch(int page)
    {
        if (Busy || _disposed || page < 0) return;
        string version = GameVersion, query = _discoverQuery.Text.Trim(), kind = DiscoverKind;
        var source = DiscoverSource;
        string sourceName = DiscoverSourceName;
        if (string.IsNullOrWhiteSpace(version)) { Note("请先选择游戏版本，再搜索资源。", true); return; }
        var loader = LoaderKind;
        int revision = ++_discoverRevision;
        _discoverTerm = query;
        _discoverRows.Children.Clear();
        _discoverRows.Visibility = _discoverSummary.Visibility = Visibility.Visible;
        _discoverSuggestions.Visibility = Visibility.Collapsed;
        _discoverCount.Text = $"正在查找{_discoverType.SelectedItem}…";
        ContentPager(_discoverBack, _discoverNext, false, false);
        _discoverRows.Children.Add(Id(new ProgressBar { IsIndeterminate = true, Foreground = Brush(Sky) }, "DiscoverProgress"));
        await Work($"正在搜索 {sourceName}…", async ct =>
        {
            IReadOnlyList<DiscoveryHit> hits;
            try
            {
                // 多取一项判断是否确有下一页，偏移仍按完整页长计算。
                hits = await _discoverService.SearchAsync(source, query, kind, version, loader,
                    DiscoverPageSize + 1, page * DiscoverPageSize, ct);
                ct.ThrowIfCancellationRequested();
            }
            catch (Exception ex)
            {
                if (revision != _discoverRevision) return;
                _discoverRows.Children.Clear();
                _discoverCount.Text = ct.IsCancellationRequested ? "搜索已取消" : ex is OperationCanceledException ? "搜索超时" : "搜索失败";
                var retry = Id(Btn("重试", () => DiscoverSearch(page), true, "\uE72C"), "DiscoverRetry");
                string reason = ct.IsCancellationRequested ? "可重新搜索本页。" : $"无法获取 {sourceName} 资源，请检查网络连接。";
                _discoverRows.Children.Add(Panel(Pair(Txt(reason, 13, ContentMuted), retry), 16));
                throw; // Work 仍负责状态栏、日志与取消处理。
            }
            if (revision != _discoverRevision) return;
            _discoverPage = page;
            bool more = hits.Count > DiscoverPageSize;
            ContentPager(_discoverBack, _discoverNext, page > 0, more);
            _discoverRows.Children.Clear();
            if (hits.Count == 0)
            {
                _discoverCount.Text = page > 0 ? "本页暂无项目" : $"未找到与当前配置匹配的{_discoverType.SelectedItem}";
                var change = Id(Btn("更换版本", () => Navigate(PageId.Home)), "DiscoverChangeVersion");
                string hint = kind is "resourcepack" or "shader" ? "试试其他关键词或游戏版本。" : "试试其他关键词、游戏版本或加载器。";
                _discoverRows.Children.Add(Panel(Pair(Txt(hint, 13, ContentMuted), change), 16));
                _discoverSuggestions.Visibility = Visibility.Visible;
                return;
            }
            string title = query.Length == 0 ? $"热门{_discoverType.SelectedItem}" : "搜索结果";
            _discoverCount.Text = page > 0 || more ? $"{title}  ·  第 {page + 1} 页" : $"{title}  ·  {hits.Count} 项";
            _discoverRows.Children.Add(ContentTiles(hits.Take(DiscoverPageSize).Select(hit => DiscoverCard(hit, source, kind, version, loader, revision))));
        });
    }

    private Border DiscoverCard(DiscoveryHit hit, ModSource source, string kind, string version, MinecraftLoaderKind loader, int revision)
    {
        bool pack = kind == "modpack";
        var title = ContentLine(hit.Title, 2, 16, Ink, true);
        var credit = ContentLine($"{hit.Author}  ·  {hit.Downloads:N0} 次下载", 2, 12, ContentBlue);
        var details = Stack(4);
        details.Visibility = Visibility.Collapsed;
        var body = Stack(7);
        Button install = null!;
        install = Btn(pack ? "去导入" : "下载", Install, true);
        var versions = Btn("兼容版本", ShowVersions);
        if (kind == "mod" && loader == MinecraftLoaderKind.Vanilla) install.IsEnabled = false;
        if (!pack) ToolTipService.SetToolTip(install, "下载最新匹配版本及其必需依赖");
        var lead = new Border { Width = 48, Height = 48, CornerRadius = new(11), Background = Brush("D8F1FF"), Child = Prism(pack ? "Packs" : "Content", 36) };
        if (Uri.TryCreate(hit.IconUrl, UriKind.Absolute, out var url) && url.Scheme == "https" &&
            (url.Host == "cdn.modrinth.com" || url.Host.EndsWith("forgecdn.net", StringComparison.OrdinalIgnoreCase)))
        {
            var image = new BitmapImage { DecodePixelWidth = 96 };
            image.ImageOpened += (_, _) => lead.Child = null;
            image.UriSource = url;
            lead.Background = new ImageBrush { ImageSource = image, Stretch = Stretch.UniformToFill };
        }
        var head = ContentLead(lead, Stack(4, title, credit));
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
                var matches = await _discoverService.GetVersionsAsync(source, hit.ProjectId, kind, version, loader, ct);
                ct.ThrowIfCancellationRequested();
                if (revision != _discoverRevision) return;
                details.Visibility = Visibility.Visible;
                if (matches.Count == 0)
                {
                    details.Children.Add(Txt("未找到匹配版本。", 12, Danger));
                    install.IsEnabled = false;
                    return;
                }
                details.Children.Add(Txt($"Minecraft {version}  ·  匹配 {matches.Count} 个版本，按发布时间倒序显示最近 3 个", 12, ContentBlue));
                foreach (var match in matches.Take(3))
                {
                    string number = string.IsNullOrWhiteSpace(match.VersionNumber) ? match.Name : match.VersionNumber;
                    var facts = new List<string> { number };
                    if (match.Loaders.Count > 0) facts.Add(string.Join(" / ", match.Loaders));
                    if (match.Published != default) facts.Add(match.Published.ToString("yyyy-MM-dd"));
                    if (match.FileSize > 0) facts.Add(ContentSize(match.FileSize));
                    if (match.RequiredDependencies > 0) facts.Add($"{match.RequiredDependencies} 个必需依赖");
                    details.Children.Add(ContentLine(string.Join("  ·  ", facts), 2));
                }
            });
        }

        async void Install()
        {
            if (Busy || revision != _discoverRevision) return;
            if (pack) { PreparePack(hit.ProjectId, source); return; }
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
                    var result = await Task.Run(() => _discoverService.InstallAsync(source, root, hit.ProjectId, kind, version, loader, ct), ct);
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
