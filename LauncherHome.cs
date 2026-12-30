using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static LyraMinecraft.LauncherStorage;

namespace LyraMinecraft;

internal sealed partial class MinecraftLauncherView
{
    private readonly ComboBox _versions = Choice(), _loaders = Choice("原版", "Fabric", "Quilt", "Forge", "NeoForge"), _builds = Choice("自动选择"), _targets = Choice();
    private readonly ComboBox _newVersion = Choice(), _newLoader = Choice("原版", "Fabric", "Quilt", "Forge", "NeoForge"), _newBuild = Choice("自动选择");
    private readonly TextBox _newName = Entry("例如：星河生存");
    private readonly TextBlock _heroInfo = Txt("", 13, "285274", true), _versionInfo = Txt("", 13, Muted), _profileHint = Txt("", 13, Muted);
    private readonly TextBlock _heroVersion = Txt("", 13, Sky, true), _heroLoader = Txt("", 13, "246D62", true);
    private readonly TextBlock _isolationText = Txt("", 13, "246D62", true);
    private Border _isolationPill = null!;
    private Border _heroInstance = null!;
    private readonly StackPanel _instanceList = Stack(10);
    private readonly Grid _hero = new() { CornerRadius = new(25), Background = Fade("EBFAFF", "B5E5FF"), BorderThickness = new(1.5), BorderBrush = Brush("EBFFFFFF") };
    private StackPanel _heroCaption = null!;
    private readonly TextBlock _heroTitle = Txt("Minecraft", 44, Ink, true);
    private Grid _homeColumns = null!;
    private FrameworkElement _versionPanel = null!, _loaderLine = null!, _newLoaderLine = null!;
    private bool _syncNew;
    private TextBlock _creation = null!;
    private Button _launch = null!, _install = null!, _refresh = null!;
    private IReadOnlyList<MinecraftInstanceInfo> _instances = [];
    private IReadOnlyList<string> _versionNames = [];
    private MinecraftInstanceInfo? _active;
    private int _versionRequest;
    private string? _customBase;
    private string ActiveName => _active?.Name ?? "共享目录（未隔离）";
    private string TargetDirectory() => _active?.Directory ?? _prefs.GameDirectory;
    private MinecraftLoaderKind LoaderKind => _active != null && Enum.TryParse<MinecraftLoaderKind>(_active.Loader, true, out var type) ? type : (MinecraftLoaderKind)Math.Max(0, _loaders.SelectedIndex);
    private string GameVersion => _customBase ?? _active?.Version ?? _prefs.Version;
    private static string LoaderText(MinecraftLoaderKind kind) => kind == MinecraftLoaderKind.Vanilla ? "原版" : kind.ToString();
    private static string LoaderText(string kind) => kind == "Vanilla" ? "原版" : kind;
    private string? SelectedBuild => _builds.SelectedIndex > 0 ? _builds.SelectedItem?.ToString()?.Split(' ')[0] : null;

    private FrameworkElement BuildHome()
    {
        BuildScene();
        Lift(_hero, 16);
        var edition = Txt("JAVA EDITION", 12, Sky, true); edition.CharacterSpacing = 175;
        var eyebrow = Row(10, new Border { Width = 29, Height = 3, CornerRadius = new(1.5), Background = Fade("22BEC7", "3989F7") }, edition);
        _heroTitle.FontWeight = Microsoft.UI.Text.FontWeights.Bold;
        _heroTitle.Foreground = Fade("153357", "195D88");
        _launch = Id(Btn("启动游戏", () => Launch(true), true, "\uE768"), "LaunchGame");
        _launch.Padding = new(0); _launch.CornerRadius = new(19); _launch.Height = 59;
        _launch.Background = new LinearGradientBrush { StartPoint = new(0,0), EndPoint = new(.92, .68), GradientStops = {
            new GradientStop { Color = ColorOf("02AAB9") }, new GradientStop { Color = ColorOf("0682C8"), Offset = .46 }, new GradientStop { Color = ColorOf("3858CD"), Offset = 1 } } };
        _launch.BorderBrush = Fade("E4FCFFFF", "AF2156AD", true); _launch.BorderThickness = new(1, 1, 1, 4);
        _launch.Content = LaunchFace(); Lift(_launch, 21);
        _install = Id(Btn("仅安装", () => Launch(false), false, "\uE896"), "InstallOnly");
        _install.MinHeight = 51; _install.Background = Glass(); _install.CornerRadius = new(16);
        Lift(_install, 5);
        _heroInstance = Pill(_heroInfo, "285274", "\uE8B7");
        _isolationPill = Pill(_isolationText, "246D62", "\uE72E");
        var badges = Row(7, _heroInstance, Pill(_heroVersion, Sky, "\uE8F1"), Pill(_heroLoader, "246D62", "\uE74C"), _isolationPill);
        var actions = Row(14, _launch, _install); actions.Margin = new(0, 10, 0, 0);
        var caption = _heroCaption = Stack(7, eyebrow, _heroTitle, badges, actions);
        caption.HorizontalAlignment = HorizontalAlignment.Left; caption.VerticalAlignment = VerticalAlignment.Center;
        caption.Margin = new Thickness(30, 18, 30, 18); _hero.Children.Add(caption);
        _targets.SelectionChanged += (_, _) =>
        {
            if (_sync || _targets.SelectedIndex < 0) return;
            SelectTarget(_instances.ElementAtOrDefault(_targets.SelectedIndex - 1));
            Persist();
        };
        _versions.PlaceholderText = "读取版本中…";
        _versions.SelectionChanged += (_, _) =>
        {
            if (_sync || _versions.SelectedIndex < 0) return;
            _prefs.Version = _versionNames[_versions.SelectedIndex];
            ResetBuilds(); UpdateTarget(); Persist();
        };
        _loaders.SelectedIndex = Math.Clamp(_prefs.LoaderIndex, 0, 4);
        if (!string.IsNullOrEmpty(_prefs.LoaderVersion) && _loaders.SelectedIndex > 0)
        {
            _builds.Items.Add(_prefs.LoaderVersion); _builds.SelectedIndex = 1;
        }
        _loaders.SelectionChanged += (_, _) =>
        {
            if (_sync) return;
            _prefs.LoaderIndex = _loaders.SelectedIndex; ResetBuilds(); UpdateTarget(); Persist();
        };
        _builds.SelectionChanged += (_, _) => { if (!_sync && _builds.SelectedIndex >= 0) { _prefs.LoaderVersion = SelectedBuild; Persist(); } };
        _refresh = Id(Btn("刷新版本", () => _ = RefreshVersions(true), false, "\uE72C"), "RefreshVersions");
        _loaderLine = Pair(Field("加载器版本", Id(_builds, "LoaderVersion")), Btn("查询版本", QueryLoader, false, "\uE721"));
        _versionPanel = Stack(12, Split(Field("游戏版本", Id(_versions, "GameVersion")), Field("模组加载器", Id(_loaders, "Loader"))), _loaderLine, _versionInfo);
        var config = Panel(Stack(15, Pair(SectionLabel("游戏配置", "\uE9E9"), _refresh),
            Field("当前实例（版本隔离状态）", Id(_targets, "Target")), _profileHint, _versionPanel));
        var shortcuts = BuildShortcuts();
        _homeColumns = Split(config, shortcuts);
        _homeColumns.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _homeColumns.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _homeColumns.RowSpacing = 16;
        return Stack(20, _hero, _homeColumns);
    }
    private static StackPanel SectionLabel(string title, string glyph)
    {
        var icon = Icon(glyph, 18); icon.Foreground = Brush(Sky);
        var label = Row(9, icon, Txt(title, 18, Ink, true)); label.MinHeight = 37; return label;
    }
    private void LayoutHome(LauncherLayout sizing)
    {
        var width = sizing.ContentWidth;
        bool vertical = sizing.StackCards;
        var inset = Math.Clamp(width * .041, 16, 74);
        _heroCaption.Margin = new(inset, 15, 12, 15);
        _heroInfo.MaxWidth = Math.Clamp(width * .45 - 245, 80, 220);
        _heroInstance.Visibility = width < 770 ? Visibility.Collapsed : Visibility.Visible;
        _heroVersion.MaxWidth = Math.Clamp(width * .14, 70, 168);
        _hero.Height = sizing.HeroHeight;
        _heroTitle.CharacterSpacing = -35;
        _veil.Opacity = width < 690 ? 1 : .76;
        _launch.Width = width < 570 ? 153 : width < 960 ? 182 : 212;
        _homeColumns.ColumnDefinitions[0].Width = new GridLength(1.47, GridUnitType.Star);
        _homeColumns.ColumnDefinitions[1].Width = vertical ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        var secondary = (FrameworkElement)_homeColumns.Children[1];
        Grid.SetRow(secondary, vertical ? 1 : 0); Grid.SetColumn(secondary, vertical ? 0 : 1);
        Grid.SetColumnSpan((FrameworkElement)_homeColumns.Children[0], vertical ? 2 : 1);
        Grid.SetColumnSpan(secondary, vertical ? 2 : 1);
        _heroTitle.FontSize = Math.Clamp(width * .056, 33, 76);
    }
    private void ReloadLocal(string? selected)
    {
        try
        {
            var root = _prefs.GameDirectory;
            _instances = MinecraftLauncherService.GetInstances(root).Where(x =>
                string.Equals(x.Directory, MinecraftLauncherService.GetInstanceDirectory(root, x.Name), StringComparison.OrdinalIgnoreCase)
                && !new DirectoryInfo(x.Directory).Attributes.HasFlag(FileAttributes.ReparsePoint)).ToList();
            var local = Path.Combine(root, "versions");
            var installed = Directory.Exists(local) ? Directory.EnumerateDirectories(local)
                .Select(p => Path.GetFileName(p)).Where(n => File.Exists(Path.Combine(local, n, n + ".json")))
                .Select(v => new MinecraftVersionInfo(v, "local", default, true)).ToList() : [];
            PopulateVersions(installed);
        _sync = true; _targets.Items.Clear(); _targets.Items.Add("共享目录（未隔离）");
            foreach (var item in _instances) _targets.Items.Add(item.Name);
            _sync = false;
            SelectTarget(_instances.FirstOrDefault(x => x.Name == selected));
        }
        catch (Exception ex)
        {
            _sync = true;
            _instances = []; _targets.Items.Clear(); _targets.Items.Add("共享目录（未隔离）");
            PopulateVersions([]); SelectTarget(null);
            Note("读取本地游戏失败：" + ex.Message, true);
        }
    }
    private async Task RefreshVersions(bool manual)
    {
        if (_disposed) return;
        int request = ++_versionRequest;
        var root = _prefs.GameDirectory;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        cts.CancelAfter(TimeSpan.FromSeconds(35));
        _refresh.IsEnabled = false; _versionInfo.Text = "正在同步正式版本…";
        try
        {
            IReadOnlyList<MinecraftVersionInfo> entries;
            try { entries = await Task.Run(() => _service.GetVersionsAsync(root, cts.Token), cts.Token); }
            catch (HttpRequestException) when (!cts.IsCancellationRequested && request == _versionRequest)
            {
                // One retry for a transient first connection. Keep local versions usable.
                _versionInfo.Text = "连接暂时失败，正在重试…";
                await Task.Delay(650, cts.Token);
                if (_disposed || request != _versionRequest) return;
                entries = await Task.Run(() => _service.GetVersionsAsync(root, cts.Token), cts.Token);
            }
            if (_disposed || request != _versionRequest) return;
            string prior = _prefs.Version;
            PopulateVersions(entries);
            if (prior != _prefs.Version) UpdateTarget();
            if (manual) Note(_versionInfo.Text);
        }
        catch (Exception ex)
        {
            if (_disposed || request != _versionRequest) return;
            _versionInfo.Text = _versionNames.Count == 0 ? "没有可用版本，请检查网络后点击刷新版本。" : "未能同步在线版本，当前保留本机列表。";
            _versions.PlaceholderText = "暂无版本";
            if (manual || (!Busy && _active == null && _versionNames.Count == 0)) Note(_versionInfo.Text, true);
            Append(ex.Message);
        }
        finally { if (!_disposed && request == _versionRequest) _refresh.IsEnabled = true; }
    }
    private void PopulateVersions(IReadOnlyList<MinecraftVersionInfo> list)
    {
        string priorNew = _newVersion.SelectedIndex >= 0 && _newVersion.SelectedIndex < _versionNames.Count
            ? _versionNames[_newVersion.SelectedIndex] : "";
        var names = list.Select(x => x.Name).Distinct().ToList();
        if (!string.IsNullOrEmpty(_prefs.Version) && !names.Contains(_prefs.Version)) names.Insert(0, _prefs.Version);
        var installed = list.Where(x => x.Installed).Select(x => x.Name).ToHashSet();
        _sync = true;
        _versionNames = names;
        _versions.ItemsSource = names.Select(n => installed.Contains(n) ? n + "   ·   本地" : n).ToList();
        if (names.Count > 0)
        {
            _versions.SelectedIndex = Math.Max(0, names.IndexOf(_prefs.Version));
            _prefs.Version = names[_versions.SelectedIndex];
        }
        _sync = false;
        _syncNew = true;
        _newVersion.ItemsSource = _versions.ItemsSource;
        if (names.Count > 0)
        {
            int newIndex = names.IndexOf(priorNew);
            if (newIndex < 0) newIndex = Math.Max(0, names.IndexOf(_prefs.Version));
            _newVersion.SelectedIndex = newIndex;
        }
        _syncNew = false;
        UpdateNewSummary();
        _versionInfo.Text = $"{names.Count} 个版本   ·   本地 {installed.Count} 个   ·   启动时自动补齐缺失文件";
    }
    private void SelectTarget(MinecraftInstanceInfo? item)
    {
        _sync = true;
        _active = item;
        _prefs.Instance = item?.Name;
        _targets.SelectedIndex = item == null ? 0 : _instances.ToList().IndexOf(item) + 1;
        _sync = false;
        UpdateTarget(); RenderInstances();
    }
    private void UpdateTarget()
    {
        _customBase = BaseVersion(_prefs.GameDirectory, _active?.Version ?? _prefs.Version);
        _badge.Text = ActiveName;
        _heroInfo.Text = ActiveName;
        _heroVersion.Text = GameVersion.Length == 0 ? "待选版本" : GameVersion;
        _heroLoader.Text = LoaderText(LoaderKind);
        bool isolated = _active != null;
        _isolationText.Text = isolated ? "版本隔离：已开启" : "版本隔离：未开启";
        _isolationText.Foreground = Brush(isolated ? "246D62" : "6C7F95");
        _isolationPill.Background = Brush(isolated ? "D9F6EC" : "F3F7FB");
        _isolationPill.BorderBrush = Brush(isolated ? "8021A77B" : "667A8FA6");
        ToolTipService.SetToolTip(_heroInstance, ActiveName);
        ToolTipService.SetToolTip(_heroVersion, _active?.Version ?? _prefs.Version);
        _profileHint.Text = _active == null
            ? "版本隔离未开启：共享目录里的各版本共用 mods、saves、resourcepacks、shaderpacks 与 config。要继续隔离，请到「实例与版本隔离」新建独立实例。"
            : $"版本隔离已开启：此实例固定使用 {_active.Version}，存档、模组、资源包、光影包与配置独立；assets、libraries、versions、Java 共享。";
        _profileHint.Visibility = Visibility.Visible;
        _versionPanel.Visibility = _refresh.Visibility = _install.Visibility = _active == null ? Visibility.Visible : Visibility.Collapsed;
        _loaderLine.Visibility = _loaders.SelectedIndex > 0 ? Visibility.Visible : Visibility.Collapsed;
        _creation.Text = $"新实例将开启版本隔离；使用共享目录当前配置：{(_prefs.Version.Length == 0 ? "尚未选择版本" : _prefs.Version)}  ·  {LoaderText((MinecraftLoaderKind)_prefs.LoaderIndex)}";
        ResetDiscovery(); UpdateActions();
        if (_page == PageId.Content) RefreshContent();
    }
    private void ResetBuilds()
    {
        _prefs.LoaderVersion = null; _builds.Items.Clear(); _builds.Items.Add("自动选择"); _builds.SelectedIndex = 0;
    }
    private async void QueryLoader() => await Work("正在查询加载器版本…", async ct =>
    {
        var type = LoaderKind; var version = _prefs.Version;
        if (version.Length == 0) throw new InvalidOperationException("请选择游戏版本。");
        var list = await _service.GetLoaderVersionsAsync(type, version, ct);
        ct.ThrowIfCancellationRequested();
        if (_disposed || LoaderKind != type || _prefs.Version != version) return;
        var previous = SelectedBuild; _sync = true;
        ResetBuilds();
        foreach (var item in list)
        {
            _builds.Items.Add(item.Version + "   ·   " + (item.Channel == "stable" ? "稳定版" : item.Channel));
            if (item.Version == previous) _builds.SelectedIndex = _builds.Items.Count - 1;
        }
        _sync = false; _prefs.LoaderVersion = SelectedBuild; Persist();
        Note(list.Count == 0 ? "没有匹配的加载器版本" : $"找到 {list.Count} 个 {type} 版本，可在下拉框中指定。");
    });
    private FrameworkElement BuildInstances()
    {
        _creation = Txt("", 13, Muted);
        _newVersion.PlaceholderText = "读取版本中…";
        _newVersion.SelectionChanged += (_, _) =>
        {
            if (_syncNew) return;
            ResetNewBuilds();
            UpdateNewSummary();
        };
        _newLoader.SelectionChanged += (_, _) =>
        {
            if (_newLoaderLine == null) return;
            ResetNewBuilds();
            UpdateNewSummary();
        };
        _newBuild.SelectionChanged += (_, _) => { if (_newLoaderLine != null) UpdateNewSummary(); };
        var queryNew = Btn("查询版本", () => _ = QueryNewLoaderVersions(), false, "\uE721");
        _newLoaderLine = Pair(Field("加载器版本", Id(_newBuild, "NewLoaderVersion")), queryNew);
        var selectors = Split(
            Field("Minecraft 版本", Id(_newVersion, "NewVersion")),
            Field("模组加载器", Id(_newLoader, "NewLoader")));
        UpdateNewSummary();
        return Stack(16, Panel(Stack(14, WithArt("Instances", SectionText("新建独立实例（版本隔离）", "每个实例的存档、模组、资源包、光影包与配置互不影响；只有 assets、libraries、versions、Java 共享。"), 58),
            _creation, selectors, _newLoaderLine,
            Pair(Field("实例名称", Id(_newName, "NewName")), Btn("创建并安装", () => Launch(false, _newName.Text.Trim()), true, "\uE710")),
            Pair(Txt("已有整合包？可以直接导入为新实例。", 13, Muted), Btn("导入整合包", () => Navigate(PageId.Packs), false, "\uE896")))),
            Pair(Txt("我的实例（已开启版本隔离）", 18, Ink, true), Btn("重新扫描", () => { ReloadLocal(_prefs.Instance); _ = RefreshVersions(false); }, false, "\uE72C")), _instanceList);
    }

    private string NewVersionName => _newVersion.SelectedIndex >= 0 && _newVersion.SelectedIndex < _versionNames.Count
        ? _versionNames[_newVersion.SelectedIndex] : "";
    private string? NewSelectedBuild => _newBuild.SelectedIndex > 0
        ? _newBuild.SelectedItem?.ToString()?.Split(' ')[0] : null;

    private void ResetNewBuilds()
    {
        _newBuild.Items.Clear();
        _newBuild.Items.Add("自动选择");
        _newBuild.SelectedIndex = 0;
        if (_newLoaderLine != null)
            _newLoaderLine.Visibility = _newLoader.SelectedIndex > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateNewSummary()
    {
        if (_newLoaderLine == null) return;
        _newLoaderLine.Visibility = _newLoader.SelectedIndex > 0 ? Visibility.Visible : Visibility.Collapsed;
        string version = NewVersionName;
        string loader = LoaderText((MinecraftLoaderKind)Math.Max(0, _newLoader.SelectedIndex));
        string build = NewSelectedBuild is { Length: > 0 } b ? $" {b}" : "";
        _creation.Text = version.Length == 0
            ? "等待版本列表加载，然后在本页选择 Minecraft 版本、加载器和实例名称。"
            : $"当前选择：{version}  ·  {loader}{build}  ·  创建后自动开启版本隔离。";
    }

    private async Task QueryNewLoaderVersions()
    {
        if (Busy) return;
        var type = (MinecraftLoaderKind)Math.Max(0, _newLoader.SelectedIndex);
        string version = NewVersionName;
        if (version.Length == 0) { Note("请先选择新实例的 Minecraft 版本。", true); return; }
        if (type == MinecraftLoaderKind.Vanilla) { Note("原版不需要选择加载器版本。"); return; }
        await Work("正在查询加载器版本…", async ct =>
        {
            var list = await _service.GetLoaderVersionsAsync(type, version, ct);
            ct.ThrowIfCancellationRequested();
            if (_disposed || type != (MinecraftLoaderKind)_newLoader.SelectedIndex || version != NewVersionName) return;
            string previous = NewSelectedBuild ?? "";
            _newBuild.Items.Clear();
            _newBuild.Items.Add("自动选择");
            int restore = 0, index = 1;
            foreach (var item in list)
            {
                _newBuild.Items.Add(item.Version + "   ·   " + (item.Channel == "stable" ? "稳定版" : item.Channel));
                if (item.Version == previous) restore = index;
                index++;
            }
            _newBuild.SelectedIndex = restore;
            UpdateNewSummary();
            Note(list.Count == 0 ? "没有匹配的加载器版本" : $"找到 {list.Count} 个 {type} 版本，可在新实例页面指定。");
        });
    }
    private void Activate(MinecraftInstanceInfo? item)
    {
        if (Busy) return;
        SelectTarget(item); Persist(); Navigate(PageId.Home);
    }
    private void RenderInstances()
    {
        _instanceList.Children.Clear();
        var shared = WithArt("Content", Stack(4, Txt("共享目录（不启用版本隔离）", 16, Sky, true),
            Txt("各版本共用 mods、saves、resourcepacks、shaderpacks 与 config", 12, Muted), Txt(_prefs.GameDirectory, 12, Muted)));
        _instanceList.Children.Add(Panel(Pair(shared, Btn(_active == null ? "当前使用" : "使用共享目录", () => Activate(null), _active == null)), 16));
        foreach (var instance in _instances)
        {
            var select = Btn(instance == _active ? "当前实例" : "选用", () => Activate(instance), instance == _active);
            var delete = Btn("删除", async () => await Work("正在检查实例…", async ct =>
            {
                if (!await Confirm("永久删除实例？", $"将删除「{instance.Name}」及其中的存档、模组和配置。此操作不能撤销。\n\n{instance.Directory}", "永久删除")) return;
                ct.ThrowIfCancellationRequested();
                if (!File.Exists(Path.Combine(instance.Directory, "instance.json")) || new DirectoryInfo(instance.Directory).Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("目录已变化，请重新扫描。");
                if (!await Task.Run(() => MinecraftLauncherService.DeleteInstance(_prefs.GameDirectory, instance.Name), ct)) throw new IOException("删除失败，请检查占用或权限。 ");
                if (_disposed) return;
                ReloadLocal(_prefs.Instance); Persist(); _ = RefreshVersions(false); Note($"已删除实例：{instance.Name}");
            }));
            delete.Foreground = Brush(Danger);
            var meta = $"版本隔离已开启  ·  {instance.Version}  ·  {LoaderText(instance.Loader)} {instance.LoaderVersion}".TrimEnd(' ', '·');
            var info = WithArt("Instances", Stack(4, Txt(instance.Name, 16, Ink, true), Txt(meta, 13, Muted)));
            ToolTipService.SetToolTip(info, instance.Directory);
            _instanceList.Children.Add(Panel(Pair(info, Row(8, select, delete)), 16));
        }
    }
    private async void Launch(bool start, string? create = null) => await Work(start ? "准备启动…" : "正在准备安装…", async ct =>
    {
        string root = _prefs.GameDirectory;
        var instance = create == null ? _active : null;
        if (create != null) CheckNewName(root, create);
        var name = _service.MicrosoftAccountName ?? _prefs.Username;
        string version;
        MinecraftLoaderKind loader;
        string? build;
        if (create != null)
        {
            version = NewVersionName;
            if (version.Length == 0) throw new InvalidOperationException("请先在新建实例页面选择 Minecraft 版本。");
            loader = (MinecraftLoaderKind)Math.Max(0, _newLoader.SelectedIndex);
            build = NewSelectedBuild;
        }
        else if (instance != null)
        {
            version = instance.Version;
            loader = Enum.TryParse<MinecraftLoaderKind>(instance.Loader, true, out var il) ? il : MinecraftLoaderKind.Vanilla;
            build = null;
        }
        else
        {
            version = _prefs.Version;
            loader = (MinecraftLoaderKind)_prefs.LoaderIndex;
            build = SelectedBuild;
        }
        if (version.Length == 0) throw new InvalidOperationException("请先选择游戏版本。");
        if (Path.GetFileName(version) != version || version is "." or "..") throw new InvalidDataException("版本标识无效。");
        if (instance == null && loader != MinecraftLoaderKind.Vanilla && BaseVersion(root, version) is { } baseId && version != baseId)
            throw new InvalidOperationException("这是已安装的自定义版本。直接运行请选择“原版”，另装加载器请先选择基础版本 " + baseId + "。");
        Persist();
        var installed = await Task.Run(() => instance != null
            ? _service.LaunchInstanceAsync(root, instance.Name, name, _prefs.MemoryMb, ct, _prefs.Options)
            : _service.InstallAndLaunchAsync(root, version, name, _prefs.MemoryMb, ct, loader, start, create, build, _prefs.Options), ct);
        if (_disposed) return;
        if (create != null) { _newName.Text = ""; ReloadLocal(create); Persist(); Navigate(PageId.Home); }
        if (!start) Note("安装完成：" + installed);
        _ = RefreshVersions(false);
    });
}
