using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace LyraMinecraft;

internal sealed partial class MinecraftLauncherView
{
    // The button is the only hit target. Its decorative child can move but never
    // changes the bounds used for input, even while a previous animation settles.
    private sealed record ShortcutRow(Button Button, Border Face, Border Tile, Brush Fill, Brush Edge);
    private readonly List<ShortcutRow> _shortcutRows = [];
    private ShortcutRow? _hotShortcut;

    private Border BuildShortcuts()
    {
        var rows = Stack(12, SectionLabel("快捷操作", "\uE945"),
            Shortcut("新建独立实例", "隔离存档、模组和配置", "\uE710", "11876F", PageId.Instances),
            Shortcut("导入整合包", "本地文件、链接或项目", "\uE8B7", "7956B9", PageId.Packs),
            Shortcut("发现资源", "从 Modrinth 获取内容", "\uE721", Sky, PageId.Discover));
        rows.Background = Brush("00000000"); // receive moves through the gaps
        rows.AddHandler(PointerMovedEvent, new PointerEventHandler(TrackShortcut), true);
        rows.AddHandler(PointerPressedEvent, new PointerEventHandler(TrackShortcut), true);
        rows.AddHandler(PointerReleasedEvent, new PointerEventHandler(TrackShortcut), true);
        rows.PointerExited += (_, _) => ClearShortcutHover();
        rows.PointerCanceled += (_, _) => ClearShortcutHover();
        rows.Unloaded += (_, _) => ClearShortcutHover();
        var surface = Panel(rows);
        // Keep the whole input chain flat. Shadows are on decoration only.
        surface.Translation = Vector3.Zero;
        surface.Shadow = null;
        return surface;
    }

    private Button Shortcut(string text, string detail, string glyph, string color, PageId destination)
    {
        var tint = color == Sky ? "D3EFFF" : color == "11876F" ? "CFF6EC" : "E9E0FF";
        var icon = Icon(glyph, 19); icon.Foreground = Brush("FFFFFF");
        var tile = new Border { Width = 41, Height = 41, Background = Fade(color == Sky ? "48C3F3" : color == "11876F" ? "51DAB5" : "B299FF", color, true), BorderThickness = new(1), BorderBrush = Brush("AAFFFFFF"), CornerRadius = new(13), Child = icon };
        var arrow = Icon("\uE76C", 12); arrow.Foreground = Brush(color);
        var face = new Border
        {
            Background = Fade("ECFFFFFF", "BF" + tint), BorderBrush = Fade("FFFFFFFF", "50" + color, true),
            BorderThickness = new(1), CornerRadius = new(16), Padding = new(14, 11, 14, 11), IsHitTestVisible = false,
            Child = Pair(Row(12, tile, Stack(2, Txt(text, 15, Ink, true), Txt(detail, 12, Muted))), arrow)
        };
        var clear = Brush("00000000");
        // Deliberately do not use Btn/WireFeedback: they scale the input control.
        var button = Id(new Button
        {
            Content = face, Background = clear, BorderBrush = clear, BorderThickness = new(0), Padding = new(0),
            CornerRadius = new(16), HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
            UseSystemFocusVisuals = true
        }, "Shortcut" + destination, text);
        foreach (string state in new[] { "PointerOver", "Pressed" })
        {
            button.Resources["ButtonBackground" + state] = clear;
            button.Resources["ButtonBorderBrush" + state] = clear;
        }
        var row = new ShortcutRow(button, face, tile, face.Background, face.BorderBrush);
        _shortcutRows.Add(row);
        button.Click += (_, _) => Navigate(destination);
        button.PointerEntered += TrackShortcut;
        button.PointerExited += (_, _) => { if (_hotShortcut == row) ClearShortcutHover(); };
        button.PointerCaptureLost += (_, _) => { if (_hotShortcut == row) ClearShortcutHover(); };
        button.IsEnabledChanged += (_, _) => { if (!button.IsEnabled && _hotShortcut == row) ClearShortcutHover(); };
        button.RegisterPropertyChangedCallback(ButtonBase.IsPressedProperty, (_, _) => PaintShortcut(row));
        return button;
    }

    private void TrackShortcut(object sender, PointerRoutedEventArgs e) =>
        UpdateShortcutHover(e.GetCurrentPoint(this).Position);

    private static bool ContainsPoint(FrameworkElement element, FrameworkElement root, Point point)
    {
        var local = root.TransformToVisual(element).TransformPoint(point);
        return local.X >= 0 && local.Y >= 0 && local.X < element.ActualWidth && local.Y < element.ActualHeight;
    }

    private void UpdateShortcutHover(Point point)
    {
        ShortcutRow? next = null;
        if (_page == PageId.Home && !_disposed && IsLoaded && ContainsPoint(_scroll, this, point))
        {
            foreach (var row in _shortcutRows)
                if (row.Button.IsEnabled && row.Button.IsLoaded && ContainsPoint(row.Button, this, point))
                {
                    next = row;
                    break;
                }
        }
        if (next == _hotShortcut) return;
        ClearShortcutHover();
        _hotShortcut = next;
        if (next != null) PaintShortcut(next);
    }

    private void ClearShortcutHover()
    {
        if (_hotShortcut is not { } old) return;
        _hotShortcut = null;
        PaintShortcut(old);
    }

    private void PaintShortcut(ShortcutRow row)
    {
        bool active = row == _hotShortcut && row.Button.IsEnabled;
        bool down = row.Button.IsPressed && row.Button.IsEnabled && (active || row.Button.FocusState == FocusState.Keyboard);
        row.Face.Background = down ? Brush("CDEBFF") : active ? Brush("F5FFFFFF") : row.Fill;
        row.Face.BorderBrush = active || down ? Brush("50B8EA") : row.Edge;
        if (!row.Tile.IsLoaded) return;
        var v = ElementCompositionPreview.GetElementVisual(row.Tile);
        v.StopAnimation("Scale");
        if ((!active && !down) || !MotionAllowed) { v.Scale = Vector3.One; return; }
        v.CenterPoint = new((float)row.Tile.ActualWidth / 2, (float)row.Tile.ActualHeight / 2, 0);
        var spring = v.Compositor.CreateSpringVector3Animation();
        spring.DampingRatio = .8f; spring.Period = TimeSpan.FromMilliseconds(118);
        float scale = down ? .94f : 1.09f;
        spring.FinalValue = new(scale, scale, 1);
        v.StartAnimation("Scale", spring);
    }
}
