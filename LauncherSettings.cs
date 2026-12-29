using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static LyraMinecraft.LauncherStorage;
using Windows.Storage.Pickers;

namespace LyraMinecraft;

internal sealed partial class MinecraftLauncherView
{
    private readonly TextBox _dir = Entry(), _player = Entry("Player"), _ram = Entry(), _width = Entry(), _height = Entry(),
        _java = Entry("自动选择游戏自带的运行环境"), _server = Entry("留空则进入主菜单"), _port = Entry("25565"), _extra = Entry("每行一个参数，例如 -XX:+UseG1GC");
    private readonly CheckBox _full = new() { Content = "全屏启动" };
    private readonly TextBlock _accountLabel = Txt("", 17, Ink, true);
    private Button _auth = null!;
    private readonly ComboBox _packType = Choice("本地文件", "下载链接", "Modrinth 项目", "CurseForge 项目");
    private readonly TextBox _packSource = Entry(), _packName = Entry("新实例名称");
    private readonly CheckBox _matchPack = new() { Content = "只选择与当前游戏版本和加载器匹配的整合包" };
    private bool Persist()
    {
        if (_disposed) return false;
        try { LauncherStorage.Save(_settingsPath, _prefs); return true; }
        catch (Exception ex) { Note("未能保存配置：" + ex.Message, true); return false; }
    }
    private FrameworkElement BuildSettings()
    {
        var opts = _prefs.Options;
        _dir.Text = _prefs.GameDirectory; _player.Text = _prefs.Username; _ram.Text = _prefs.MemoryMb.ToString();
        _width.Text = opts.Width.ToString(); _height.Text = opts.Height.ToString(); _full.IsChecked = opts.FullScreen;
        _server.Text = opts.ServerIp ?? ""; _port.Text = opts.ServerPort.ToString(); _java.Text = opts.JavaPath ?? "";
        _extra.AcceptsReturn = true; _extra.MinHeight = 84; _extra.TextWrapping = TextWrapping.Wrap;
        _extra.Text = string.Join(Environment.NewLine, opts.ExtraJvmArgs);
        _auth = Id(Btn("微软账号登录", Login, true), "AccountAction");
        var save = Id(Btn("保存设置", SaveForm, true, "\uE74E"), "SaveSettings");
        var memoryPresets = Row(6);
        var memoryChoices = new List<(Button Button, int Mb)>();
        foreach (int gb in new[] { 2, 4, 6, 8 })
        {
            var preset = Id(Btn($"{gb} GB", () => _ram.Text = (gb * 1024).ToString()), "Ram" + gb);
            preset.Padding = new(10, 6, 10, 6); preset.MinHeight = 32;
            memoryPresets.Children.Add(preset);
            memoryChoices.Add((preset, gb * 1024));
        }
        void ShowMemory()
        {
            int.TryParse(_ram.Text, out int mb);
            foreach (var (button, value) in memoryChoices)
            {
                button.Background = value == mb ? Fade("C3F5FF", "ADDCFF") : Glass();
                button.BorderBrush = Brush(value == mb ? "54B2E2" : "4876A8C6");
            }
        }
        _ram.TextChanged += (_, _) => ShowMemory();
        ShowMemory();
        var player = Panel(Stack(15, Pair(WithArt("Account", _accountLabel), _auth),
            Field("离线玩家名", Id(_player, "PlayerName")), Field("最大内存（MB）", Id(_ram, "MaxMemory")), memoryPresets));
        var sizes = Id(Choice("自定义", "1280 × 720", "1600 × 900", "1920 × 1080", "2560 × 1440"), "WindowPreset", "窗口尺寸预设");
        void MatchSize()
        {
            int index = sizes.Items.IndexOf(_width.Text + " × " + _height.Text);
            sizes.SelectedIndex = Math.Max(index, 0);
        }
        MatchSize();
        bool selecting = false;
        sizes.SelectionChanged += (_, _) =>
        {
            if (sizes.SelectedIndex <= 0) return;
            selecting = true;
            string[] pair = sizes.SelectedItem.ToString()!.Split(" × ");
            _width.Text = pair[0]; _height.Text = pair[1];
            selecting = false;
        };
        _width.TextChanged += (_, _) => { if (!selecting) MatchSize(); };
        _height.TextChanged += (_, _) => { if (!selecting) MatchSize(); };
        var screen = Panel(Stack(15, WithArt("Settings", SectionText("游戏窗口", "选择预设尺寸，或直接填写宽度与高度。")),
            Field("常用分辨率", sizes), Split(Field("窗口宽度", _width), Field("窗口高度", _height)), _full));
        var folder = Panel(Stack(12, WithArt("Content", SectionText("游戏目录", "切换后重新扫描版本和实例，不会搬动原有存档。")),
            Pair(Id(_dir, "RootDirectory", "共享游戏目录"), Btn("浏览", () => Pick(_dir, ""), false, "\uE8B7"))));
        var advanced = new Expander { Header = SectionLabel("高级启动参数", "\uE9E9"), HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, CornerRadius = new(16), Background = Glass(),
            Content = Stack(14, Pair(Field("Java 可执行文件（可选）", _java), Btn("浏览", () => Pick(_java, ".exe"), false, "\uE8B7")),
                Split(Field("自动加入服务器（可选）", _server), Field("端口", _port)), Field("额外虚拟机参数（可选）", _extra)) };
        return Stack(16, Pair(Txt("修改后保存，下次启动游戏时生效。", 13, Muted), save),
            AdaptiveForm(player, screen), folder, Id(advanced, "AdvancedLaunch"));
    }
    private async void Pick(TextBox destination, string extension)
    {
        if (Busy) return;
        try
        {
            var handle = Microsoft.UI.Win32Interop.GetWindowFromWindowId(XamlRoot.ContentIslandEnvironment.AppWindowId);
            if (extension.Length == 0)
            {
                var picker = new FolderPicker(); picker.FileTypeFilter.Add("*");
                WinRT.Interop.InitializeWithWindow.Initialize(picker, handle);
                var folder = await picker.PickSingleFolderAsync();
                if (!_disposed && folder != null) destination.Text = folder.Path;
            }
            else
            {
                var picker = new FileOpenPicker(); picker.FileTypeFilter.Add(extension);
                WinRT.Interop.InitializeWithWindow.Initialize(picker, handle);
                var file = await picker.PickSingleFileAsync();
                if (!_disposed && file != null)
                {
                    destination.Text = file.Path;
                    if (extension == ".mrpack" && _packName.Text.Length == 0) _packName.Text = MinecraftLauncherService.SanitizeInstanceName(file.DisplayName);
                }
            }
        }
        catch (Exception ex) { Note("无法打开选择器，可直接粘贴路径：" + ex.Message, true); }
    }
    private static int Number(TextBox field, int min, int max, string label)
    {
        if (!int.TryParse(field.Text.Trim(), out int n) || n < min || n > max) throw new ArgumentException($"{label}应为 {min} 到 {max} 的整数。");
        return n;
    }
    private void SaveForm()
    {
        if (Busy) return;
        try
        {
            var path = _dir.Text.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(path) || File.Exists(path)) throw new ArgumentException("请输入完整的游戏目录路径。");
            path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            var name = _player.Text.Trim();
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("请填写离线玩家名。");
            var ram = Number(_ram, 512, 1048576, "内存");
            var opts = new MinecraftLaunchOptions
            {
                Width = Number(_width, 320, 32768, "宽度"), Height = Number(_height, 240, 32768, "高度"),
                FullScreen = _full.IsChecked == true, ServerIp = _server.Text.Trim(), ServerPort = Number(_port, 1, 65535, "端口"),
                JavaPath = _java.Text.Trim().Trim('"'), ExtraJvmArgs = _extra.Text.Split(['\r','\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList()
            };
            if (opts.JavaPath.Length > 0 && !File.Exists(opts.JavaPath)) throw new ArgumentException("找不到指定的 Java 文件，留空即可自动选择。");
            bool changed = !string.Equals(path, _prefs.GameDirectory, StringComparison.OrdinalIgnoreCase);
            if (changed)
            {
                Directory.CreateDirectory(path);
                _prefs.GameDirectory = path; _prefs.Instance = null; _prefs.Version = "";
                ResetBuilds(); ReloadLocal(null); _ = RefreshVersions(false);
            }
            _prefs.Options = opts; _prefs.MemoryMb = ram; _prefs.Username = name;
            UpdateAccount();
            if (Persist()) Note("已保存启动设置");
        }
        catch (Exception ex) { Note(ex.Message, true); }
    }
    private void UpdateAccount()
    {
        bool signed = _service.HasMicrosoftAccount;
        _identity.Text = signed ? "微软账号" : "离线玩家";
        _user.Text = _service.MicrosoftAccountName ?? _prefs.Username;
        _accountLabel.Text = signed ? $"已登录 · {_user.Text}" : "离线模式";
        _auth.Content = signed ? "退出账号" : "微软账号登录";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_auth, (string)_auth.Content);
    }
    private async void Login() => await Work("正在处理账号…", async ct =>
    {
        if (_service.HasMicrosoftAccount) await _service.SignOutMicrosoftAsync(ct);
        else await _service.LoginMicrosoftAsync(ct);
        if (_disposed) return;
        _prefs.RestoreMicrosoft = _service.HasMicrosoftAccount; UpdateAccount(); Persist();
    });
    private FrameworkElement BuildImport()
    {
        var browse = Btn("选择文件", () => Pick(_packSource, ".mrpack"), false, "\uE8B7");
        var hint = Txt("", 13, Muted);
        void Mode()
        {
            _packSource.Text = "";
            int mode = _packType.SelectedIndex;
            browse.Visibility = mode == 0 ? Visibility.Visible : Visibility.Collapsed;
            _matchPack.Visibility = mode >= 2 ? Visibility.Visible : Visibility.Collapsed;
            _packSource.PlaceholderText = mode switch { 0 => "选择本地 .mrpack 文件", 1 => "https://…/pack.mrpack", 2 => "输入 Modrinth 项目 ID、短名称或网页地址", _ => "输入 CurseForge 项目 ID、短名称或网页地址" };
            hint.Text = mode switch
            {
                2 => "自动选取最新的兼容 Modrinth 版本，安装到一个新实例。",
                3 => "自动选取最新的兼容 CurseForge 版本，按 manifest 下载文件并解压 overrides。",
                _ => "支持 Modrinth 格式的 .mrpack 整合包，会自动安装所需版本和加载器。",
            };
        }
        _packType.SelectionChanged += (_, _) => Mode(); Mode();
        return Stack(14, Panel(Stack(18, WithArt("Packs", SectionText("创建整合包实例", "将模组和配置安装到单独的游戏目录。"), 64),
            Field("导入方式", Id(_packType, "PackMode")), Pair(Id(_packSource, "PackSource", "整合包来源"), browse), hint, _matchPack,
            Field("实例名称", Id(_packName, "PackName")),
            Pair(Txt("仅导入可信来源的内容，不会覆盖同名实例。", 13, Muted), Id(Btn("开始导入", ImportPack, true, "\uE896"), "ImportPack")))));
    }
    private void PreparePack(string projectId, ModSource source = ModSource.Modrinth)
    {
        _packType.SelectedIndex = source == ModSource.CurseForge ? 3 : 2; _matchPack.IsChecked = true;
        _packSource.Text = projectId; _packName.Text = ""; Navigate(PageId.Packs);
    }
    private async void ImportPack() => await Work("正在准备整合包…", async ct =>
    {
        string name = _packName.Text.Trim(), source = _packSource.Text.Trim().Trim('"'), root = _prefs.GameDirectory;
        if (source.Length == 0) throw new ArgumentException("请选择整合包文件或填写来源。");
        CheckNewName(root, name);
        int mode = _packType.SelectedIndex;
        bool filter = _matchPack.IsChecked == true;
        string version = GameVersion; var loader = LoaderKind;
        if (mode >= 2 && filter && version.Length == 0) throw new ArgumentException("请先在启动页选择游戏版本，或取消按版本匹配。");
        var packs = new MinecraftModpackService();
        var progress = new Progress<ModpackProgress>(p => { if (!ct.IsCancellationRequested) OnProgress(p.Ratio, p.Stage + " · " + p.Detail); });
        var result = await Task.Run(() => mode switch
        {
            0 => packs.ImportAsync(_service, root, source, name, progress, ct),
            1 => packs.ImportFromUrlAsync(_service, root, source, name, progress, ct),
            2 => packs.ImportFromModrinthAsync(_service, root, source, filter ? version : null, filter ? loader : null, name, progress, ct),
            _ => packs.ImportFromCurseForgeAsync(_service, root, source, filter ? version : null, filter ? loader : null, name, progress, ct)
        }, ct);
        if (_disposed) return;
        ReloadLocal(result.InstanceName); Persist(); _ = RefreshVersions(false); Navigate(PageId.Home);
        Note($"已导入 {result.InstanceName}，下载 {result.DownloadedFiles} 个文件，解压 {result.ExtractedOverrides} 项。");
    });
}
