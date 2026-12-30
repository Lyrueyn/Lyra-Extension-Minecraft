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
    private TextBox _discoverVersionFilter = null!;
    private ComboBox _discoverLoaderFilter = null!;
    private StackPanel _discoverMain = null!, _discoverDetail = null!, _detailVersions = null!;
    private TextBox _detailVersionFilter = null!;
    private ComboBox _detailLoaderFilter = null!;
    private TextBlock _detailTitle = null!, _detailMeta = null!, _detailDescription = null!, _detailTarget = null!, _detailCount = null!;
    private IReadOnlyList<DiscoveryVersionInfo> _detailAll = [];
    private DiscoveryHit? _detailHit;
    private ModSource _detailSource;
    private string _detailKind = "";
    private bool _detailSync;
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
        _discoverVersionFilter = Id(Entry("全部游戏版本（可输入 1.20.4 后搜索）"), "DiscoverVersionFilter", "按游戏版本筛选，可留空");
        _discoverVersionFilter.MaxLength = 32;
        _discoverLoaderFilter = Id(Choice("全部加载器", "Fabric", "Quilt", "Forge", "NeoForge"), "DiscoverLoaderFilter", "按加载器筛选");
        _discoverLoaderFilter.Width = 145;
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
        _discoverVersionFilter.TextChanged += (_, _) => { if (_discoverMain?.Visibility == Visibility.Visible) ResetDiscovery(); };
        _discoverLoaderFilter.SelectionChanged += (_, _) => { if (_discoverMain?.Visibility == Visibility.Visible) ResetDiscovery(); };
        // TextChanged 也可能在推荐按钮已发起请求后才触发，不能作废刚提交的同一关键词。
        _discoverQuery.TextChanged += (_, _) =>
        {
            if (_discoverQuery.Text.Trim() != _discoverTerm) ResetDiscovery();
        };
        var popular = Id(Btn("浏览热门", () => DiscoverTerm(""), false, "\uE734"), "DiscoverPopular");
        var search = Id(Btn("搜索", () => DiscoverSearch(0), true, "\uE721"), "DiscoverSearch");
        var source = WithArt("Discover", Stack(3, Row(8, Txt("下载资源", 20, Ink, true), _discoverSource), _discoverContext), 52);
        var filters = Pair(Field("按游戏版本筛选（可留空）", _discoverVersionFilter),
            Row(8, Field("按加载器筛选（可留空）", _discoverLoaderFilter)));
        _discoverMain = Stack(12,
            Panel(Stack(15, Pair(source, popular), Pair(_discoverQuery, Row(8, _discoverType, search)), filters), 18),
            _discoverSummary, _discoverRows, _discoverSuggestions);

        _detailTitle = Id(ContentLine("", 2, 24, Ink, true), "DetailTitle");
        _detailMeta = Id(Txt("", 13, ContentBlue), "DetailMeta");
        _detailDescription = Id(ContentLine("", 5, 13), "DetailDescription");
        _detailTarget = Id(ContentLine("", 2, 12), "DetailTarget");
        _detailCount = Id(Txt("", 13, ContentBlue, true), "DetailCount");
        _detailVersionFilter = Id(Entry("输入游戏版本或版本号筛选，例如 1.20.4"), "DetailVersionFilter", "按版本筛选");
        _detailLoaderFilter = Id(Choice("全部加载器", "Fabric", "Quilt", "Forge", "NeoForge"), "DetailLoaderFilter", "按加载器筛选");
        _detailLoaderFilter.Width = 145;
        _detailVersionFilter.TextChanged += (_, _) => { if (!_detailSync) RenderDetailVersions(true); };
        _detailLoaderFilter.SelectionChanged += (_, _) => { if (!_detailSync) RenderDetailVersions(true); };
        _detailVersions = Stack(10);
        var detailHeader = Panel(Stack(14,
            Pair(Id(Btn("← 返回搜索结果", CloseDetail, false, "\uE72B"), "DetailBack"), _detailTarget),
            _detailTitle, _detailMeta, _detailDescription,
            Split(Field("版本筛选（可留空）", _detailVersionFilter), Field("加载器筛选", _detailLoaderFilter)),
            _detailCount), 18);
        _discoverDetail = Stack(12, detailHeader, _detailVersions);
        _discoverDetail.Visibility = Visibility.Collapsed;
        ResetDiscovery();
        return new Grid { Children = { _discoverMain, _discoverDetail } };
    }

    private string DiscoverKind => _discoverType.SelectedIndex switch
    {
        1 => "resourcepack", 2 => "shader", 3 => "modpack", _ => "mod"
    };

    private ModSource DiscoverSource => _discoverSource.SelectedIndex == 1 ? ModSource.CurseForge : ModSource.Modrinth;
    private string DiscoverSourceName => DiscoverSource == ModSource.CurseForge ? "CurseForge" : "Modrinth";
    private string DiscoverVersionFilterText => _discoverVersionFilter.Text.Trim();
    private MinecraftLoaderKind? DiscoverLoaderFilter => LoaderFilterAt(_discoverLoaderFilter.SelectedIndex);
    private MinecraftLoaderKind? DetailLoaderFilter => LoaderFilterAt(_detailLoaderFilter.SelectedIndex);

    private static MinecraftLoaderKind? LoaderFilterAt(int index) => index switch
    {
        1 => MinecraftLoaderKind.Fabric,
        2 => MinecraftLoaderKind.Quilt,
        3 => MinecraftLoaderKind.Forge,
        4 => MinecraftLoaderKind.NeoForge,
        _ => null,
    };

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
        string version = DiscoverVersionFilterText;
        string filter = version.Length == 0 ? "全部游戏版本" : "游戏版本 " + version;
        string loaderFilter = DiscoverLoaderFilter is { } lf ? " · " + lf : " · 全部加载器";
        string sourceName = DiscoverSourceName;
        _discoverContext.Text = $"{sourceName}  ·  {filter}{loaderFilter}  ·  搜索不绑定当前实例版本";
        string key = sourceName + ":" + DiscoverKind + ":" + version + ":" + (DiscoverLoaderFilter?.ToString() ?? "");
        if (_suggestedKind == key) return;
        _suggestedKind = key;
        _discoverSuggestions.Child = SuggestedSearches(DiscoverKind);
    }

    private async void DiscoverSearch(int page)
    {
        if (Busy || _disposed || page < 0) return;
        string version = DiscoverVersionFilterText, query = _discoverQuery.Text.Trim(), kind = DiscoverKind;
        var source = DiscoverSource;
        string sourceName = DiscoverSourceName;
        var loader = DiscoverLoaderFilter ?? MinecraftLoaderKind.Vanilla;
        _discoverDetail.Visibility = Visibility.Collapsed;
        _discoverMain.Visibility = Visibility.Visible;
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
                _discoverCount.Text = page > 0 ? "本页暂无项目" : $"未找到匹配的{_discoverType.SelectedItem}";
                var clear = Id(Btn("清空筛选", () =>
                {
                    _discoverVersionFilter.Text = "";
                    _discoverLoaderFilter.SelectedIndex = 0;
                    ResetDiscovery();
                    DiscoverSearch(0);
                }), "DiscoverClearFilters");
                _discoverRows.Children.Add(Panel(Pair(Txt("试试其他关键词，或放宽游戏版本 / 加载器筛选。", 13, ContentMuted), clear), 16));
                _discoverSuggestions.Visibility = Visibility.Visible;
                return;
            }
            string title = query.Length == 0 ? $"热门{_discoverType.SelectedItem}" : "搜索结果";
            _discoverCount.Text = page > 0 || more ? $"{title}  ·  第 {page + 1} 页" : $"{title}  ·  {hits.Count} 项";
            _discoverRows.Children.Add(ContentTiles(hits.Take(DiscoverPageSize).Select(hit => DiscoverCard(hit, source, kind))));
        });
    }

    private Border DiscoverCard(DiscoveryHit hit, ModSource source, string kind)
    {
        bool pack = kind == "modpack";
        var title = ContentLine(hit.Title, 2, 16, Ink, true);
        var credit = ContentLine($"{hit.Author}  ·  {hit.Downloads:N0} 次下载", 2, 12, ContentBlue);
        var body = Stack(7);
        var detail = Btn("查看详情", () => OpenDetail(hit, source, kind), true);
        FrameworkElement actions = pack
            ? Row(6, detail, Btn("去导入", () => PreparePack(hit.ProjectId, source)))
            : Row(6, detail);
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
        body.Children.Add(Pair(head, actions));
        if (!string.IsNullOrWhiteSpace(hit.Description)) body.Children.Add(ContentLine(hit.Description, 3, 13));
        body.Children.Add(ContentLine("点「查看详情」可查看全部版本，不按当前实例版本筛选", 2, 12, ContentMuted));
        return Panel(body, 14);
    }

    private void CloseDetail()
    {
        _discoverDetail.Visibility = Visibility.Collapsed;
        _discoverMain.Visibility = Visibility.Visible;
        _scroll.ChangeView(null, 0, null, true);
    }

    private async void OpenDetail(DiscoveryHit hit, ModSource source, string kind)
    {
        if (Busy || _disposed) return;
        _detailHit = hit; _detailSource = source; _detailKind = kind; _detailAll = [];
        _discoverMain.Visibility = Visibility.Collapsed;
        _discoverDetail.Visibility = Visibility.Visible;
        _scroll.ChangeView(null, 0, null, true);
        _detailTitle.Text = hit.Title;
        string typeName = kind switch { "mod" => "模组", "resourcepack" => "资源包", "shader" => "光影包", _ => "整合包" };
        _detailMeta.Text = $"{source}  ·  {typeName}  ·  {hit.Author}  ·  {hit.Downloads:N0} 次下载";
        _detailDescription.Text = hit.Description;
        _detailTarget.Text = kind == "modpack"
            ? "整合包：可查看全部版本；导入请返回搜索点「去导入」或前往「导入整合包」页。"
            : $"安装目标：{ActiveName}  ·  {TargetDirectory()}";
        _detailSync = true;
        _detailVersionFilter.Text = DiscoverVersionFilterText;
        _detailLoaderFilter.SelectedIndex = _discoverLoaderFilter.SelectedIndex;
        _detailSync = false;
        _detailCount.Text = "正在读取全部版本…";
        _detailVersions.Children.Clear();
        _detailVersions.Children.Add(new ProgressBar { IsIndeterminate = true, Foreground = Brush(Sky) });
        await Work($"正在读取 {hit.Title} 的全部版本…", async ct =>
        {
            IReadOnlyList<DiscoveryVersionInfo> all;
            try
            {
                all = await _discoverService.GetAllVersionsAsync(source, hit.ProjectId, kind, ct);
                ct.ThrowIfCancellationRequested();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (_detailHit == hit && _discoverDetail.Visibility == Visibility.Visible)
                {
                    _detailCount.Text = "版本列表加载失败";
                    _detailVersions.Children.Clear();
                    _detailVersions.Children.Add(Panel(Pair(Txt("无法读取版本列表：" + ex.Message, 13, Danger),
                        Id(Btn("重试", () => OpenDetail(hit, source, kind), true, "\uE72C"), "DetailRetry")), 16));
                }
                throw;
            }
            if (_disposed || _detailHit != hit || _discoverDetail.Visibility != Visibility.Visible) return;
            _detailAll = all;
            RenderDetailVersions(scrollToFirst: true);
        });
    }

    private async void RenderDetailVersions(bool scrollToFirst)
    {
        if (_disposed || _detailHit == null) return;
        string versionFilter = _detailVersionFilter.Text.Trim();
        var loaderFilter = DetailLoaderFilter;
        var matches = _detailAll.Where(v =>
            (versionFilter.Length == 0 ||
             v.VersionNumber.Contains(versionFilter, StringComparison.OrdinalIgnoreCase) ||
             v.Name.Contains(versionFilter, StringComparison.OrdinalIgnoreCase) ||
             v.GameVersions.Any(g => g.Contains(versionFilter, StringComparison.OrdinalIgnoreCase))) &&
            (loaderFilter == null || v.Loaders.Any(l => l.Replace(" ", "").Contains(loaderFilter.ToString()!, StringComparison.OrdinalIgnoreCase))))
            .ToList();
        _detailCount.Text = versionFilter.Length == 0 && loaderFilter == null
            ? $"共 {_detailAll.Count} 个版本  ·  按发布时间倒序"
            : $"筛选后 {matches.Count} / {_detailAll.Count} 个版本";
        _detailVersions.Children.Clear();
        if (matches.Count == 0)
        {
            _detailVersions.Children.Add(Panel(Txt(_detailAll.Count == 0 ? "这个项目没有公开版本。" : "没有符合筛选条件的版本。", 13, ContentMuted), 16));
            return;
        }
        var rows = new List<FrameworkElement>();
        foreach (var version in matches)
        {
            string number = string.IsNullOrWhiteSpace(version.VersionNumber) ? version.Name : version.VersionNumber;
            var facts = new List<string>();
            if (!string.IsNullOrWhiteSpace(version.ReleaseType) && version.ReleaseType != "release")
                facts.Add(version.ReleaseType == "beta" ? "Beta" : "Alpha");
            if (version.Published != default) facts.Add(version.Published.ToString("yyyy-MM-dd"));
            if (version.Loaders.Count > 0) facts.Add(string.Join(" / ", version.Loaders));
            if (version.FileSize > 0) facts.Add(ContentSize(version.FileSize));
            if (version.RequiredDependencies > 0) facts.Add($"{version.RequiredDependencies} 个必需依赖");
            string gv = version.GameVersions.Count == 0 ? "未声明游戏版本"
                : "Minecraft " + string.Join(" / ", version.GameVersions.Take(12)) + (version.GameVersions.Count > 12 ? $" 等 {version.GameVersions.Count} 个" : "");
            var info = Stack(3,
                ContentLine(number, 2, 16, Ink, true),
                ContentLine(gv, 2, 12, ContentMuted),
                ContentLine(string.Join("  ·  ", facts), 2, 12, ContentBlue));
            FrameworkElement action;
            if (_detailKind == "modpack")
                action = Txt("查看版本", 12, Muted);
            else
                action = Btn("安装此版本", () => _ = InstallDetailVersion(_detailHit!, _detailSource, _detailKind, version), true);
            var row = Panel(Pair(info, action), 14);
            rows.Add(row);
            _detailVersions.Children.Add(row);
        }
        if (scrollToFirst)
        {
            if (versionFilter.Length > 0 || loaderFilter != null)
            {
                var target = rows[0];
                DispatcherQueue.TryEnqueue(() => { try { target.StartBringIntoView(); } catch { } });
            }
            else
            {
                DispatcherQueue.TryEnqueue(() => _scroll.ChangeView(null, 0, null, true));
            }
        }
    }

    private async Task InstallDetailVersion(DiscoveryHit hit, ModSource source, string kind, DiscoveryVersionInfo version)
    {
        if (Busy || _disposed) return;
        string root = TargetDirectory();
        if (string.IsNullOrWhiteSpace(root)) { Note("请先选择游戏目录。", true); return; }
        await Work($"正在安装 {hit.Title} {version.VersionNumber}…", async ct =>
        {
            var result = await Task.Run(() => _discoverService.InstallVersionAsync(source, root, hit.ProjectId, kind, version.Id, ct), ct);
            ct.ThrowIfCancellationRequested();
            Note($"已安装 {result.Title} {result.VersionNumber} 到 {ActiveName}（依赖 {result.InstalledDependencies} 项）");
            RefreshContent();
        });
    }
}
