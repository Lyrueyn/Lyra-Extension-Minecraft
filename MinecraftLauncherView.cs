using Lyra.NativeExtensions;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Collections.Concurrent;
using static LyraMinecraft.LauncherStorage;
using Windows.UI;

namespace LyraMinecraft;

/// <summary>独立的原生视图；服务和设置随当前扩展窗口生存。</summary>
internal sealed partial class MinecraftLauncherView : UserControl, IDisposable
{
    private const string Ink = "143353", Muted = "49647B", Sky = "086698", Mint = "087A60", Danger = "AC364B";
    private readonly MinecraftLauncherService _service = new();
    private readonly DispatcherQueue _ui;
    private readonly string _settingsPath, _art;
    private readonly Preferences _prefs;
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _operation;
    private bool _disposed, _loaded, _sync, _running;
    private bool Busy => _operation != null || _running;
    private readonly ConcurrentQueue<string> _lines = new();
    private readonly DispatcherQueueTimer _flush;
    private readonly TextBox _console = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 340, FontFamily = new FontFamily("Consolas"), FontSize = 13, Foreground = Brush(Ink), Background = Brush("91F6FCFF"), Padding = new Thickness(16), PlaceholderText = "安装和游戏运行时的输出会显示在这里。" };
    private readonly TextBlock _status = Txt("准备就绪", 13, Ink), _detail = Txt("", 12, Muted), _heading = Txt("", 24, Ink, true), _headingDetail = Txt("", 12, Muted), _badge = Txt("", 13, Sky), _user = Txt("", 14, Ink, true), _identity = Txt("", 12, Muted), _indicator = Txt("●", 11, Mint);
    private readonly ProgressBar _bar = new() { Minimum = 0, Maximum = 100, Foreground = Brush(Sky), Visibility = Visibility.Collapsed };
    private readonly ScrollViewer _scroll = new() { HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalContentAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Top, ZoomMode = ZoomMode.Disabled };
    private readonly Grid _pages = new() { HorizontalAlignment = HorizontalAlignment.Left };
    private Grid _header = null!;
    private readonly List<Button> _nav = new();
    private readonly List<FrameworkElement> _wideOnly = new();
    private readonly ColumnDefinition _rail = new();
    private Button _cancel = null!, _targetButton = null!;
    private enum PageId { Home, Instances, Discover, Content, Packs, Settings, Logs }
    private PageId _page;
    private static readonly (string title, string glyph)[] Sections =
    [ ("启动游戏", "\uE768"), ("实例与版本隔离", "\uE8B7"), ("下载资源", "\uE721"), ("已安装内容", "\uE8F1"), ("导入整合包", "\uE896"), ("启动设置", "\uE713"), ("运行日志", "\uE9D5") ];
    private static readonly string[] PageDescriptions =
    [
        "选择当前实例、游戏版本与加载器，然后启动游戏或仅安装。",
        "独立实例就是版本隔离：存档、模组、资源包和配置互不影响，游戏资源与 Java 共享。",
        "从 Modrinth 或 CurseForge 搜索并下载模组、资源包、光影包与整合包。",
        "管理当前实例已安装的模组、资源包和光影包：启用/禁用、删除、查看详情、检查更新。",
        "把 .mrpack 文件、下载链接或 Modrinth / CurseForge 项目安装为新的独立实例。",
        "保存账号、内存、分辨率、Java 路径与高级启动参数，下次启动生效。",
        "查看安装进度、启动参数、游戏输出与退出信息。",
    ];

    public MinecraftLauncherView(NativeExtensionContext context)
    {
        _ui = DispatcherQueue;
        _art = Path.Combine(context.ExtensionDirectory, "Assets", "Morning.png");
        _settingsPath = Path.Combine(context.DataDirectory, "settings.json");
        _prefs = ReadPreferences(context.DataDirectory, Append);
        RequestedTheme = ElementTheme.Light;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        _sync = true;
        Content = BuildShell();
        _sync = false;
        _service.StatusChanged += OnStatus;
        _service.ProgressChanged += OnProgress;
        _service.LogReceived += Append;
        _service.GameExited += OnExit;
        _flush = _ui.CreateTimer();
        _flush.Interval = TimeSpan.FromMilliseconds(250);
        _flush.Tick += Flush;
        SizeChanged += (_, e) => LayoutFor(e.NewSize.Width, e.NewSize.Height);
        Loaded += Initialize;
    }

    private async void Initialize(object sender, RoutedEventArgs args)
    {
        if (_loaded || _disposed) return;
        _loaded = true;
        ConnectMotion();
        _flush.Start();
        LayoutFor(ActualWidth, ActualHeight);
        Navigate(PageId.Home);
        ReloadLocal(_prefs.Instance);
        UpdateAccount();
        // 先展示本地版本和实例，网络慢或不可用时仍能浏览。
        _ = RefreshVersions(false);
        if (_prefs.RestoreMicrosoft)
            await Work("正在恢复微软账号…", async ct =>
            {
                var name = await _service.TryRestoreMicrosoftAsync(ct);
                ct.ThrowIfCancellationRequested();
                UpdateAccount();
                Note(name == null ? "未恢复登录，当前使用离线账号" : $"已登录：{name}");
            });
    }

    private static Color ColorOf(string hex)
    {
        uint n = Convert.ToUInt32(hex, 16);
        return Color.FromArgb(hex.Length == 6 ? (byte)255 : (byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n);
    }
    private static SolidColorBrush Brush(string hex) => new(ColorOf(hex));
    private static LinearGradientBrush Fade(string a, string b, bool vertical = false) => new()
    {
        StartPoint = new(0, 0), EndPoint = vertical ? new(0, 1) : new(1, 0),
        GradientStops = { new GradientStop { Color = ColorOf(a) }, new GradientStop { Offset = 1, Color = ColorOf(b) } }
    };
    private static TextBlock Txt(string text, double size = 14, string hex = Ink, bool bold = false) => new()
    {
        Text = text, Foreground = Brush(hex), FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
    };
    private static T Id<T>(T c, string id, string? name = null) where T : FrameworkElement
    {
        AutomationProperties.SetAutomationId(c, id);
        if (name != null) AutomationProperties.SetName(c, name);
        return c;
    }
    private static TextBlock One(TextBlock label)
    {
        label.TextWrapping = TextWrapping.NoWrap;
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        return label;
    }
    private static FontIcon Icon(string glyph, double size = 16) => new() { Glyph = glyph, FontSize = size, FontFamily = new FontFamily("Segoe Fluent Icons") };
    private static StackPanel Stack(double gap, params UIElement[] children)
    {
        var panel = new StackPanel { Spacing = gap };
        foreach (var c in children) panel.Children.Add(c);
        return panel;
    }
    private static StackPanel Row(double gap, params UIElement[] children)
    {
        var p = Stack(gap, children); p.Orientation = Orientation.Horizontal; p.VerticalAlignment = VerticalAlignment.Center; return p;
    }
    private static Grid Pair(FrameworkElement left, FrameworkElement right)
    {
        var g = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } } };
        Grid.SetColumn(right, 1); g.Children.Add(left); g.Children.Add(right); return g;
    }
    private static Grid Split(params FrameworkElement[] parts)
    {
        var g = new Grid { ColumnSpacing = 14 };
        foreach (var child in parts) { Grid.SetColumn(child, g.ColumnDefinitions.Count); g.ColumnDefinitions.Add(new ColumnDefinition()); g.Children.Add(child); }
        return g;
    }
    private static T Lift<T>(T element, float height) where T : UIElement
    {
        element.Shadow = new ThemeShadow();
        element.Translation = new System.Numerics.Vector3(0, 0, height);
        return element;
    }
    private static Border Panel(UIElement child, double padding = 20) => Lift(new Border
    {
        Background = Glass(), BorderBrush = Fade("FFFFFFFF", "847AB9D8", true), BorderThickness = new Thickness(1.4, 1.6, 1.4, 1.2),
        CornerRadius = new CornerRadius(22), Padding = new Thickness(padding), Child = child
    }, 15);
    private Button Btn(string text, Action click, bool primary = false, string? icon = null)
    {
        var normal = primary ? (Microsoft.UI.Xaml.Media.Brush)Fade("087CB4", "345FCE") : Fade("FFFFFFFF", "BDEAF6FF", true);
        var button = new Button
        {
            Content = icon == null ? text : Row(8, Icon(icon, 15), new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center }),
            Foreground = Brush(primary ? "FFFFFF" : Ink), Background = normal, BorderBrush = Brush(primary ? "660F6EB4" : "4076A8C6"),
            CornerRadius = new CornerRadius(13), Padding = new Thickness(14, 8, 14, 8), MinHeight = 37, BorderThickness = new Thickness(1,1,1,1.5),
            FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center
        };
        button.Resources["ButtonBackgroundPointerOver"] = Brush(primary ? "0B6BB7" : "F5FFFFFF");
        button.Resources["ButtonForegroundPointerOver"] = button.Foreground;
        button.Resources["ButtonBackgroundPressed"] = Brush(primary ? "145493" : "CDEBFF");
        button.Resources["ButtonBorderBrushPointerOver"] = Brush(primary ? "1073CC" : "6CBDE6");
        button.Resources["ButtonForegroundPressed"] = button.Foreground;
        AutomationProperties.SetName(button, text);
        button.Click += (_, _) => click();
        WireFeedback(button, primary);
        return primary ? Lift(button, 9) : button;
    }
    private static StackPanel Field(string title, Control control)
    {
        AutomationProperties.SetName(control, title);
        return Stack(7, Txt(title, 13, Muted, true), control);
    }
    private static TextBox Entry(string hint = "") => StyleField(new TextBox { PlaceholderText = hint });
    private static ComboBox Choice(params string[] values)
    {
        var c = StyleField(new ComboBox());
        foreach (var value in values) c.Items.Add(value);
        if (values.Length > 0) c.SelectedIndex = 0;
        return c;
    }
    private FrameworkElement BuildShell()
    {
        // The player sets the plugin UserControl to Dark after construction. Scope
        // the light theme to the inner root so native menus and fields stay light.
        var root = new Grid { RequestedTheme = ElementTheme.Light, Background = Fade("E5F7FF", "D9E7FF", true), ColumnDefinitions = { _rail, new ColumnDefinition() } };
        string mist = Path.Combine(Path.GetDirectoryName(_art)!, "Mist.jpg");
        if (File.Exists(mist)) root.Background = new ImageBrush { ImageSource = new BitmapImage(new Uri(mist)), Stretch = Stretch.Fill };
        var menu = Stack(6); menu.Padding = new Thickness(10, 17, 10, 16);
        var mark = Prism("Home", 51);
        var name = Stack(1, Txt("璃鸢镜", 19, Ink, true), Txt("LYRA  /  MC", 10, Sky, true));
        _wideOnly.Add(name);
        var brand = Row(8, mark, name); brand.Margin = new Thickness(3, 0, 0, 19); menu.Children.Add(brand);
        for (int i = 0; i < Sections.Length; i++)
        {
            var page = (PageId)i; var (title, _) = Sections[i];
            if (i is 0 or 2 or 5)
            {
                var caption = Txt(i == 0 ? "启动与实例" : i == 2 ? "下载与管理" : "设置与诊断", 12, Muted, true);
                caption.Margin = new(14, i == 0 ? 0 : 17, 0, 3); _wideOnly.Add(caption); menu.Children.Add(caption);
            }
            var nav = Id(Btn(title, () => Navigate(page)), "Nav" + page, title);
            var label = new TextBlock { Text = title, FontSize = 14, VerticalAlignment = VerticalAlignment.Center }; _wideOnly.Add(label);
            var marker = new Border { Width = 4, Height = 22, CornerRadius = new(2), Background = Fade("5DD4F7", "2460DC", true), Opacity = 0 };
            _markers.Add(marker);
            nav.Content = Row(8, marker, Prism(page.ToString(), 32), label);
            nav.Padding = new Thickness(1, 7, 4, 7); nav.HorizontalAlignment = HorizontalAlignment.Stretch;
            nav.HorizontalContentAlignment = HorizontalAlignment.Left;
            ToolTipService.SetToolTip(nav, title); _nav.Add(nav); menu.Children.Add(nav);
        }
        var rail = new Border { Background = Fade("C7FFFFFF", "63FAFFFF", true), BorderThickness = new Thickness(0, 0, 1, 0), BorderBrush = Brush("ECFFFFFF"), Child = new ScrollViewer { Content = menu, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } };
        root.Children.Add(rail);
        var body = new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition(), new RowDefinition { Height = GridLength.Auto } } };
        Grid.SetColumn(body, 1); root.Children.Add(body);
        var account = Id(Btn("账号与启动设置", () => Navigate(PageId.Settings)), "Account");
        _user.MaxWidth = 125; account.Content = Row(8, Prism("Account", 37), Stack(0, One(_user), _identity));
        account.Padding = new(8, 5, 15, 5); account.Background = Glass(); account.CornerRadius = new(18);
        _targetButton = Id(Btn("切换实例", () => Navigate(PageId.Instances)), "ActiveInstance");
        _badge.MaxWidth = 185; _targetButton.Content = Row(8, Icon("\uE8B7"), One(_badge), Icon("\uE76C", 11));
        _heading.FontWeight = FontWeights.Bold;
        _headingDetail.MaxLines = 1; _headingDetail.TextTrimming = TextTrimming.CharacterEllipsis;
        _header = Pair(Stack(1, One(_heading), One(_headingDetail)), Row(10, MotionSwitch(), _targetButton, account));
        body.Children.Add(_header);
        FrameworkElement[] pages = [ BuildHome(), BuildInstances(), BuildDiscoverPage(), BuildContentPage(), BuildImport(), BuildSettings(), BuildLogs() ];
        foreach (var page in pages) _pages.Children.Add(new ContentControl { Content = page, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed, IsTabStop = false });
        _scroll.Content = _pages; Grid.SetRow(_scroll, 1); body.Children.Add(_scroll);
        _scroll.SizeChanged += (_, e) => FitViewport(e.NewSize.Width);
        _cancel = Id(Btn("取消任务", StopOrCancel), "CancelOrStop");
        _cancel.Foreground = Brush(Danger); _cancel.Visibility = Visibility.Collapsed;
        var logs = Id(Btn("日志", () => Navigate(PageId.Logs), false, "\uE9D5"), "ShowLog");
        _status.MaxLines = 2; _status.TextTrimming = TextTrimming.CharacterEllipsis;
        _detail.Visibility = Visibility.Collapsed;
        _indicator.Margin = new(0, 0, 10, 0);
        var statusLine = Stack(3, Id(_status, "LauncherStatus"), One(_detail)); statusLine.VerticalAlignment = VerticalAlignment.Center;
        var area = Pair(statusLine, Row(8, _cancel, logs));
        var line = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() } };
        Grid.SetColumn(area, 1); line.Children.Add(_indicator); line.Children.Add(area);
        var footer = new Border { Child = Stack(5, _bar, line), Background = Brush("B5FFFFFF"), BorderBrush = Brush("E6FFFFFF"), BorderThickness = new(0, 1, 0, 0), Padding = new(22, 10, 20, 10) };
        Grid.SetRow(footer, 2); body.Children.Add(footer);
        return root;
    }
    private void LayoutFor(double width, double height)
    {
        double rail = LauncherLayout.RailWidth(width);
        bool small = rail < 100;
        _rail.Width = new GridLength(rail);
        foreach (var item in _wideOnly) item.Visibility = small ? Visibility.Collapsed : Visibility.Visible;
        _targetButton.Visibility = width < 835 ? Visibility.Collapsed : Visibility.Visible;
        _motionLabel.Visibility = width < 730 ? Visibility.Collapsed : Visibility.Visible;
        _console.Height = Math.Max(340, height - 250);
        FitViewport(_scroll.ActualWidth);
    }
    private void FitViewport(double viewport)
    {
        if (viewport <= 0) return;
        // One width source in logical pixels; never mix a centered MaxWidth
        // element with ScrollViewer's own horizontal alignment/translation.
        var sizing = LauncherLayout.Measure(viewport, _scroll.ActualHeight);
        double gutter = sizing.Gutter;
        _header.Margin = new(gutter, 16, gutter, 12);
        _pages.Margin = new(gutter, 6, gutter, 24);
        _pages.Width = sizing.ContentWidth;
        LayoutHome(sizing);
        FitForms(sizing.ContentWidth);
    }
    private void Navigate(PageId page)
    {
        ClearShortcutHover();
        var previous = _page;
        _page = page;
        _heading.Text = Sections[(int)page].title;
        _headingDetail.Text = PageDescriptions[(int)page];
        for (int i = 0; i < _nav.Count; i++)
        {
            bool selected = i == (int)page;
            _pages.Children[i].Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
            _nav[i].Background = selected ? Fade("FCFFFFFF", "CD9EDDFF") : Brush("00000000");
            _nav[i].BorderBrush = selected ? Fade("FFFFFFFF", "895DA7DD", true) : Brush("00000000");
            _markers[i].Opacity = selected ? 1 : 0;
            _nav[i].Foreground = Brush(selected ? Sky : "3A566F");
            _nav[i].FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
            _nav[i].Translation = new(0, 0, selected ? 6 : 0);
            _nav[i].Shadow = selected ? new ThemeShadow() : null;
        }
        _scroll.ChangeView(null, 0, null, true);
        UpdateMotion();
        if (previous != page) RevealPage(previous, page);
        if (page == PageId.Content) RefreshContent();
        if (page == PageId.Logs) Flush(_flush, EventArgs.Empty);
        UpdateActions();
    }
    private FrameworkElement BuildLogs()
    {
        var clear = Btn("清空显示", () => { _lines.Clear(); _console.Text = ""; }, false, "\uE74D");
        _console.CornerRadius = new(13);
        _console.BorderBrush = Brush("4D82ACCF");
        var title = WithArt("Logs", SectionText("本次会话", "安装进度、启动输出和退出信息"));
        return Panel(Stack(15, Pair(title, clear), Id(_console, "Console")));
    }
    private void Ui(Action run)
    {
        if (_disposed) return;
        if (_ui.HasThreadAccess) run(); else _ui.TryEnqueue(() => { if (!_disposed) run(); });
    }
    private void Append(string line)
    {
        if (_disposed) return;
        _lines.Enqueue(line.Length > 6000 ? line[..6000] : line);
        while (_lines.Count > 1200) _lines.TryDequeue(out _);
    }
    private void Flush(DispatcherQueueTimer timer, object args)
    {
        if (_disposed || _page != PageId.Logs || _lines.IsEmpty) return;
        var lines = new System.Text.StringBuilder(_console.Text);
        while (_lines.TryDequeue(out string? line)) lines.AppendLine(line);
        _console.Text = lines.Length > 120000 ? lines.ToString(lines.Length - 100000, 100000) : lines.ToString();
        _console.SelectionStart = _console.Text.Length;
    }
    private void Note(string message, bool error = false)
    {
        if (_disposed) return;
        _status.Text = message; _status.Foreground = Brush(error ? Danger : Ink);
        _indicator.Foreground = Brush(error ? Danger : _operation != null ? Sky : Mint);
        ToolTipService.SetToolTip(_status, message);
        Append($"[{DateTime.Now:HH:mm:ss}] {message}");
    }
    private void OnStatus(string message) => Ui(() => Note(message));
    private void OnProgress(double value, string text) => Ui(() =>
    {
        if (_operation == null) return;
        _bar.IsIndeterminate = false;
        _bar.Value = double.IsFinite(value) ? Math.Clamp(value * 100, 0, 100) : 0;
        _detail.Text = $"{_bar.Value:0}%    {text}"; _detail.Visibility = Visibility.Visible;
    });
    private void OnExit(int? code) => Ui(() => { _running = false; UpdateActions(); });
    private void UpdateActions()
    {
        if (_disposed) return;
        bool working = _operation != null;
        _cancel.Visibility = Busy ? Visibility.Visible : Visibility.Collapsed;
        _cancel.Content = working ? "取消任务" : "结束游戏";
        AutomationProperties.SetName(_cancel, (string)_cancel.Content);
        _cancel.IsEnabled = _operation?.IsCancellationRequested != true;
        for (int i = 0; i < _pages.Children.Count; i++)
            ((Control)_pages.Children[i]).IsEnabled = !Busy || i == (int)PageId.Logs;
        _bar.Visibility = working ? Visibility.Visible : Visibility.Collapsed;
        bool ready = !Busy && !string.IsNullOrWhiteSpace(_active?.Version ?? _prefs.Version);
        _launch.IsEnabled = ready;
        _install.IsEnabled = ready && _active == null;
        UpdateMotion();
    }
    private async Task Work(string caption, Func<CancellationToken, Task> job)
    {
        if (Busy || _disposed) return;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _operation = cts;
        _bar.IsIndeterminate = true; _bar.Value = 0;
        Note(caption); UpdateActions();
        try
        {
            await job(cts.Token);
            if (!_disposed && _status.Text == caption) Note(cts.IsCancellationRequested ? "任务已取消" : "准备就绪");
        }
        catch (OperationCanceledException) { Note(cts.IsCancellationRequested ? "已取消任务" : "请求超时，请重试。", true); }
        catch (Exception ex) { Note(ex.Message, true); }
        finally
        {
            _operation = null;
            if (!_disposed)
            {
                _running = _service.IsGameRunning;
                if (_indicator.Foreground is SolidColorBrush light && light.Color == ColorOf(Sky)) _indicator.Foreground = Brush(Mint);
                _bar.IsIndeterminate = false; _detail.Visibility = Visibility.Collapsed; UpdateActions();
            }
        }
    }
    private async void StopOrCancel()
    {
        if (_operation is { } op)
        {
            _cancel.IsEnabled = false; Note("正在取消，等待当前步骤结束…"); op.Cancel(); _service.CancelInstall(); return;
        }
        try
        {
            if (_running && await Confirm("结束游戏？", "强制关闭可能丢失未保存的进度。建议先在游戏中保存并退出。", "结束游戏")) _service.StopGame();
        }
        catch (Exception ex) { Note(ex.Message, true); }
    }
    private async Task<bool> Confirm(string title, string body, string yes)
    {
        var dialog = new ContentDialog { XamlRoot = XamlRoot, RequestedTheme = ElementTheme.Light, Title = title, Content = Txt(body), PrimaryButtonText = yes, CloseButtonText = "取消", DefaultButton = ContentDialogButton.Close };
        return await dialog.ShowAsync() == ContentDialogResult.Primary && !_disposed;
    }
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true; ++_contentRevision; ++_discoverRevision;
        DisconnectMotion();
        _flush.Stop(); _flush.Tick -= Flush;
        _service.StatusChanged -= OnStatus; _service.ProgressChanged -= OnProgress;
        _service.LogReceived -= Append; _service.GameExited -= OnExit;
        _lifetime.Cancel(); _lifetime.Dispose(); _service.Dispose();
    }
}
