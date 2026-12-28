using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI.ViewManagement;
using static Microsoft.UI.Xaml.Hosting.ElementCompositionPreview;

namespace LyraMinecraft;

internal sealed partial class MinecraftLauncherView
{
    // All coordinates within the panorama are in the 2400 × 780 illustration's
    // space. A single uniform scale keeps the waterfall attached at any DPI.
    private readonly Canvas _world = new() { Width = 2400, Height = 780, IsHitTestVisible = false };
    private readonly Canvas _island = new() { Width = 2400, Height = 780 };
    private readonly Grid _depth = new() { IsHitTestVisible = false };
    private readonly Border _veil = new() { IsHitTestVisible = false };
    private readonly List<Border> _markers = [];
    private readonly List<Action> _cycles = [];
    private readonly List<FrameworkElement> _particles = [];
    private readonly List<(Visual visual, string property)> _activeCycles = [];
    private readonly UISettings _system = new();
    private readonly TextBlock _motionLabel = Txt("", 13, Sky, true);
    private AppWindow? _window;
    private Button _motion = null!;
    private FontIcon _motionGlyph = null!;
    private bool _moving, _motionUnavailable, _sceneMounted;
    private bool MotionAllowed => !_disposed && _prefs.MotionEnabled && !_motionUnavailable && _system.AnimationsEnabled;

    private Button MotionSwitch()
    {
        _motion = Id(Btn("界面动效", () =>
        {
            _prefs.MotionEnabled = !_prefs.MotionEnabled;
            UpdateMotion();
            Persist();
        }), "MotionSwitch");
        _motionGlyph = Icon("\uE769");
        _motion.Content = Row(7, _motionGlyph, _motionLabel);
        _motion.MinHeight = 38;
        return _motion;
    }

    private void ConnectMotion()
    {
        _window = AppWindow.GetFromWindowId(XamlRoot.ContentIslandEnvironment.AppWindowId);
        if (_window != null) _window.Changed += WindowChanged;
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            _system.AnimationsEnabledChanged += AnimationSettingChanged;
        _scroll.ViewChanged += Scrolled;
        _hero.Loaded += ReloadScene;
        _hero.Unloaded += UnloadScene;
        if (_hero.IsLoaded) QueueScene();
    }
    private void WindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (args.DidPositionChange || args.DidVisibilityChange || args.DidSizeChange || args.DidPresenterChange) ClearShortcutHover();
        if (args.DidPresenterChange || args.DidVisibilityChange || args.DidSizeChange) UpdateMotion();
    }
    private void Scrolled(object? sender, ScrollViewerViewChangedEventArgs args)
    {
        ClearShortcutHover();
        UpdateMotion();
    }
    private void AnimationSettingChanged(UISettings sender, object args) => Ui(UpdateMotion);
    private void UnloadScene(object sender, RoutedEventArgs args)
    {
        _sceneMounted = false;
        StopCycles();
    }
    private void ReloadScene(object sender, RoutedEventArgs args) => QueueScene();
    private void QueueScene()
    {
        // Wait until the panorama and the launch button have been laid out.
        _ui.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (_disposed || !_hero.IsLoaded) return;
            _sceneMounted = true;
            UpdateMotion();
        });
    }
    private void DisconnectMotion()
    {
        if (_window != null) _window.Changed -= WindowChanged;
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            _system.AnimationsEnabledChanged -= AnimationSettingChanged;
        _scroll.ViewChanged -= Scrolled;
        _hero.Unloaded -= UnloadScene;
        _hero.Loaded -= ReloadScene;
        StopCycles();
        _window = null;
    }
    private void UpdateMotion()
    {
        if (_disposed || !_loaded) return;
        bool enabled = MotionAllowed;
        bool visible = _window?.IsVisible != false && _window?.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Minimized };
        bool play = enabled && visible && _sceneMounted && _page == PageId.Home && !_running && _scroll.VerticalOffset < _hero.Height + 6;
        if (play != _moving)
        {
            if (!play) StopCycles();
            else
            {
                try
                {
                    _moving = true;
                    foreach (var run in _cycles) run();
                }
                catch (Exception ex)
                {
                    _motionUnavailable = true; enabled = false;
                    StopCycles(); Append("场景已切换为静态：" + ex.Message);
                }
            }
        }
        string label = enabled ? "动效开启" : "动效关闭";
        if (_motionLabel.Text != label || _motion.IsEnabled != (!_motionUnavailable && _system.AnimationsEnabled))
        {
            _motionLabel.Text = label;
            _motionGlyph.Glyph = enabled ? "\uE769" : "\uE768";
            string action = _motionUnavailable ? "当前设备使用静态模式" : !_system.AnimationsEnabled ? "系统已关闭动画" : enabled ? "关闭动效" : "开启动效";
            _motion.IsEnabled = !_motionUnavailable && _system.AnimationsEnabled;
            ToolTipService.SetToolTip(_motion, action);
            AutomationProperties.SetName(_motion, action);
        }
    }
    private void StopCycles()
    {
        _moving = false;
        foreach (var (visual, property) in _activeCycles) visual.StopAnimation(property);
        _activeCycles.Clear();
        foreach (var element in _particles) element.Visibility = Visibility.Collapsed;
        if (_sceneReady && _depth.IsLoaded) SetDepth(0, 0, true);
    }
    private void Loop(Visual v, string prop, KeyFrameAnimation anim, double seconds, double phase = 0)
    {
        anim.Duration = TimeSpan.FromSeconds(seconds);
        anim.IterationBehavior = AnimationIterationBehavior.Forever;
        anim.StopBehavior = AnimationStopBehavior.SetToInitialValue;
        v.StartAnimation(prop, anim);
        _activeCycles.Add((v, prop));
        if (phase > 0 && v.TryGetAnimationController(prop) is { } controller) controller.Progress = (float)phase;
    }
    private static Visual Movable(FrameworkElement element)
    {
        SetIsTranslationEnabled(element, true);
        return GetElementVisual(element);
    }
    private void Drift(FrameworkElement element, float x, float y, double seconds)
    {
        _cycles.Add(() =>
        {
            var v = Movable(element); var c = v.Compositor;
            var ease = c.CreateCubicBezierEasingFunction(new(.43f, 0), new(.57f, 1));
            var path = c.CreateVector3KeyFrameAnimation();
            path.InsertKeyFrame(0, new(0, 0, 0));
            path.InsertKeyFrame(.5f, new(x, y, 0), ease);
            path.InsertKeyFrame(1, Vector3.Zero, ease);
            Loop(v, "Translation", path, seconds);
        });
    }
    private void Trail(FrameworkElement element, float x, float y, double seconds, double phase, float opacity, bool petal)
    {
        // Do not set XAML Opacity to zero: the first layout pass can overwrite
        // the independent visual animation. Static mode uses Visibility instead.
        element.Visibility = Visibility.Collapsed;
        _particles.Add(element);
        _cycles.Add(() =>
        {
            element.Visibility = Visibility.Visible;
            var v = Movable(element); var c = v.Compositor;
            var linear = c.CreateLinearEasingFunction();
            var path = c.CreateVector3KeyFrameAnimation();
            path.InsertKeyFrame(0, Vector3.Zero);
            if (petal)
            {
                path.InsertKeyFrame(.32f, new(x * .52f, y * .3f, 0), linear);
                path.InsertKeyFrame(.62f, new(x * .60f, y * .66f, 0), linear);
                v.CenterPoint = new((float)element.Width / 2, (float)element.Height / 2, 0);
                var spin = c.CreateScalarKeyFrameAnimation();
                spin.InsertKeyFrame(0, 0); spin.InsertKeyFrame(1, 360, linear);
                Loop(v, "RotationAngleInDegrees", spin, seconds, phase);
            }
            path.InsertKeyFrame(1, new(x, y, 0), linear);
            Loop(v, "Translation", path, seconds, phase);
            var glow = c.CreateScalarKeyFrameAnimation();
            glow.InsertKeyFrame(0, 0); glow.InsertKeyFrame(.14f, opacity);
            glow.InsertKeyFrame(.62f, opacity * .85f); glow.InsertKeyFrame(1, 0);
            Loop(v, "Opacity", glow, seconds, phase);
        });
    }
    private static void Put(Canvas parent, FrameworkElement child, double x, double y)
    {
        Canvas.SetLeft(child, x); Canvas.SetTop(child, y); parent.Children.Add(child);
    }
    private void BuildScene()
    {
        string dir = Path.GetDirectoryName(_art)!;
        Image Bitmap(string name, double w, double h) => new() { Source = new BitmapImage(new Uri(Path.Combine(dir, name))), Width = w, Height = h, Stretch = Stretch.Fill };
        if (new[] { "Sky.png", "Island.png", "Cloud.png" }.All(n => File.Exists(Path.Combine(dir, n))))
        {
            Put(_world, Bitmap("Sky.png", 2400, 780), 0, 0);
            var far = Bitmap("Cloud.png", 880, 230); far.Opacity = .82;
            Put(_world, far, 450, 160); Drift(far, 380, -38, 29);
            var high = Bitmap("Cloud.png", 640, 175);
            Put(_world, high, 1720, -35); Drift(high, -310, 32, 23);
            Put(_island, Bitmap("Island.png", 2400, 780), 0, 0);
            var random = new Random(3942);
            for (int i = 0; i < 16; ++i)
            {
                int dx = random.Next(3, 48);
                var stream = new Border { Width = random.Next(2, 5), Height = random.Next(13, 51), CornerRadius = new(2), Background = Fade("00FFFFFF", "F5FFFFFF", true) };
                Put(_island, stream, 1500 + dx, 471 + dx * .29);
                Trail(stream, 0, 243, .81 + random.NextDouble() * .52, i / 16d, .88f, false);
            }
            _depth.Children.Add(_island);
            _depth.Width = 2400; _depth.Height = 780;
            Put(_world, _depth, 0, 0);
            Drift(_island, 8, -23, 7.6);
            var low = Bitmap("Cloud.png", 1120, 310); low.Opacity = .68;
            Put(_world, low, 1570, 554); Drift(low, -300, -24, 19);
            const int count = 32;
            for (int i = 0; i < count; i++)
            {
                int w = random.Next(12, 26);
                var petal = new Border { Width = w, Height = w * .56, CornerRadius = new(w, 1, w, 2),
                    Background = Fade(i % 3 == 0 ? "FFAACB" : "FFBDD2", i % 2 == 0 ? "F46596" : "FF92AA", true), BorderThickness = new(1), BorderBrush = Brush("AAFFF8FB") };
                Put(_world, petal, random.Next(1160, 2430), random.Next(-46, 263));
                Trail(petal, -random.Next(210, 536), random.Next(360, 670), 6.1 + random.NextDouble() * 5, i / (double)count, .91f, true);
            }
            _sceneReady = true;
            _hero.PointerMoved += ScenePointer;
            _hero.PointerExited += (_, _) => { if (_moving) SetDepth(0, 0, false); };
        }
        else if (File.Exists(_art)) Put(_world, Bitmap("Morning.png", 2400, 780), 0, 0);
        // A Viewbox transforms the entire panorama, not the controls above it.
        var picture = new Viewbox { Stretch = Stretch.UniformToFill, Child = _world, IsHitTestVisible = false };
        var frame = new Grid { CornerRadius = new(24), IsHitTestVisible = false, Children = { picture } };
        frame.SizeChanged += (_, e) => frame.Clip = new RectangleGeometry { Rect = new(0,0,e.NewSize.Width,e.NewSize.Height) };
        _hero.Children.Add(frame);
        _veil.Background = new LinearGradientBrush { StartPoint = new(0,0), EndPoint = new(1,0), GradientStops = {
            new GradientStop { Color = ColorOf("CCF8FFFF") }, new GradientStop { Color = ColorOf("93F5FFFF"), Offset = .32 }, new GradientStop { Color = ColorOf("00FFFFFF"), Offset = .61 } } };
        _hero.Children.Add(_veil);
    }
    private bool _sceneReady;
    private long _pointerTick;
    private void ScenePointer(object sender, PointerRoutedEventArgs args)
    {
        if (!_moving || _hero.ActualWidth <= 0 || _hero.ActualHeight <= 0) return;
        long now = Environment.TickCount64;
        if (now - _pointerTick < 45) return;
        _pointerTick = now;
        var p = args.GetCurrentPoint(_hero).Position;
        SetDepth((float)(p.X / _hero.ActualWidth - .5) * 34, (float)(p.Y / _hero.ActualHeight - .5) * 18, false);
    }
    private void SetDepth(float x, float y, bool instant)
    {
        var v = Movable(_depth);
        if (instant) { v.StopAnimation("Translation"); _depth.Translation = Vector3.Zero; return; }
        var move = v.Compositor.CreateVector3KeyFrameAnimation();
        move.InsertKeyFrame(1, new(x, y, 0)); move.Duration = TimeSpan.FromMilliseconds(240);
        v.StartAnimation("Translation", move);
    }
    private Grid LaunchFace()
    {
        var face = new Grid { Height = 50, CornerRadius = new(15) };
        var shine = new Border { Width = 52, Height = 50, HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false,
            Background = new LinearGradientBrush { StartPoint = new(0,0), EndPoint = new(1,.35), GradientStops = {
                new GradientStop { Color = ColorOf("00FFFFFF") }, new GradientStop { Color = ColorOf("6FFFFFFF"), Offset = .53 }, new GradientStop { Color = ColorOf("00FFFFFF"), Offset = 1 } } } };
        face.Children.Add(shine);
        Trail(shine, 193, 0, 5.4, 0, .48f, false);
        var play = Icon("\uE768", 14); play.Foreground = Brush("FFFFFF");
        var chip = new Border { Width = 27, Height = 27, CornerRadius = new(14), Background = Brush("40FFFFFF"), BorderThickness = new(1), BorderBrush = Brush("70FFFFFF"), Child = play };
        var title = Row(10, chip, Txt("启动游戏", 17, "FFFFFF", true)); title.HorizontalAlignment = HorizontalAlignment.Center;
        face.Children.Add(title); _launch.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        return face;
    }
    private static Border CubeMark()
    {
        var tile = new Canvas { Width = 40, Height = 40 };
        void Face(string color, params Windows.Foundation.Point[] corners)
        {
            var shape = new Microsoft.UI.Xaml.Shapes.Polygon { Fill = Brush(color) };
            foreach (var p in corners) shape.Points.Add(p);
            tile.Children.Add(shape);
        }
        Face("DAFFFE", new(20,5), new(34,12), new(20,19), new(6,12));
        Face("A6EFFA", new(6,14), new(19,21), new(19,35), new(6,28));
        Face("66CCFF", new(21,21), new(34,14), new(34,28), new(21,35));
        return Lift(new Border { Background = Fade("20BDCC", "365BD5", true), Width = 42, Height = 42, CornerRadius = new(14), BorderThickness = new(1), BorderBrush = Brush("EDFFFFFF"), Child = tile }, 10);
    }
    private void RevealPage(PageId previous, PageId current)
    {
        if (!MotionAllowed) return;
        var page = Movable((FrameworkElement)_pages.Children[(int)current]);
        var c = page.Compositor;
        var ease = c.CreateCubicBezierEasingFunction(new(.17f,.8f), new(.23f,1));
        var enter = c.CreateVector3KeyFrameAnimation();
        enter.InsertKeyFrame(0, new(0, current > previous ? 14 : -14, 0));
        enter.InsertKeyFrame(1, Vector3.Zero, ease); enter.Duration = TimeSpan.FromMilliseconds(275);
        page.StartAnimation("Translation", enter);
        var opacity = c.CreateScalarKeyFrameAnimation(); opacity.InsertKeyFrame(0, .35f); opacity.InsertKeyFrame(1, 1);
        opacity.Duration = TimeSpan.FromMilliseconds(190); page.StartAnimation("Opacity", opacity);
        var marker = Movable(_markers[(int)current]);
        var slide = c.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(0, new(0, current > previous ? -14 : 14, 0)); slide.InsertKeyFrame(1, Vector3.Zero, ease);
        slide.Duration = enter.Duration; marker.StartAnimation("Translation", slide);
    }
    private void WireFeedback(Button button, bool primary)
    {
        bool inside = false;
        void Scale(float target)
        {
            if (!button.IsLoaded) return;
            var v = GetElementVisual(button);
            if (!MotionAllowed || !button.IsEnabled) { v.StopAnimation("Scale"); v.Scale = Vector3.One; return; }
            v.CenterPoint = new((float)button.ActualWidth / 2, (float)button.ActualHeight / 2, 0);
            var spring = v.Compositor.CreateSpringVector3Animation();
            spring.DampingRatio = .79f; spring.Period = TimeSpan.FromMilliseconds(118);
            spring.FinalValue = new(target, target, 1);
            v.StartAnimation("Scale", spring);
        }
        void Rest() => Scale(inside ? (primary ? 1.042f : 1.014f) : 1);
        button.PointerEntered += (_, _) => { inside = true; Rest(); };
        button.PointerExited += (_, _) => { inside = false; Rest(); };
        button.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => Scale(primary ? .954f : .984f)), true);
        button.AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) => Rest()), true);
        button.PointerCanceled += (_, _) => { inside = false; Rest(); };
        button.PointerCaptureLost += (_, _) => Rest();
        button.IsEnabledChanged += (_, _) => { inside = false; Rest(); };
        button.Unloaded += (_, _) => { inside = false; var v = GetElementVisual(button); v.StopAnimation("Scale"); v.Scale = Vector3.One; };
    }
}
