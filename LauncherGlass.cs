using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace LyraMinecraft;

internal sealed partial class MinecraftLauncherView
{
    // Assets travel with the extension DLL, not the player executable.
    private static FrameworkElement Prism(string name, double size)
    {
        var directory = Path.GetDirectoryName(typeof(MinecraftLauncherView).Assembly.Location);
        string path = Path.Combine(directory ?? AppContext.BaseDirectory, "Assets", "Prisms", name + ".png");
        if (!File.Exists(path))
        {
            string fallback = name == "Account" ? "\uE77B" : Enum.TryParse<PageId>(name, out var id) ? Sections[(int)id].glyph : "\uE8B7";
            return Icon(fallback, size * .66);
        }
        return new Image { Source = new BitmapImage(new Uri(path)), Width = size, Height = size, Stretch = Stretch.Uniform,
            IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };
    }

    private static LinearGradientBrush Glass() => new()
    {
        StartPoint = new(0, 0), EndPoint = new(.42, 1),
        GradientStops = {
            new GradientStop { Color = ColorOf("EDFFFFFF") },
            new GradientStop { Color = ColorOf("B9FFFFFF"), Offset = .34 },
            new GradientStop { Color = ColorOf("83F2FBFF"), Offset = 1 }
        }
    };

    private static T StyleField<T>(T c) where T : Control
    {
        c.MinWidth = 0; c.MinHeight = 42; c.CornerRadius = new(12);
        c.HorizontalAlignment = HorizontalAlignment.Stretch;
        c.Foreground = Brush(Ink); c.Background = Fade("DDECF6FD", "F7FFFFFF", true);
        c.BorderBrush = Fade("6F8DB6D6", "609ABFE2", true); c.BorderThickness = new(1.1);
        c.Padding = new(13, 9, 12, 9);
        var key = c is ComboBox ? "ComboBox" : "TextControl";
        c.Resources[key + "BorderBrushPointerOver"] = Brush("62B5E7");
        c.Resources[key + "BackgroundPointerOver"] = Brush("F2FDFF");
        c.Resources[key + "BorderBrushFocused"] = Brush("2588C9");
        return c;
    }

    private static Border Pill(TextBlock label, string tint, string glyph)
    {
        var icon = Icon(glyph, 13); icon.Foreground = Brush(tint);
        return new Border { Padding = new(10,5,10,5), CornerRadius = new(12), Background = Brush("BFFFFFFF"),
            BorderBrush = Brush("35" + tint), BorderThickness = new(1), Child = Row(6, icon, One(label)) };
    }

    private static Grid WithArt(string symbol, FrameworkElement text, double size = 48)
    {
        var grid = new Grid { ColumnSpacing = 13, ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() } };
        grid.Children.Add(Prism(symbol, size)); Grid.SetColumn(text, 1); grid.Children.Add(text);
        text.VerticalAlignment = VerticalAlignment.Center;
        return grid;
    }

    private static StackPanel SectionText(string title, string detail) => Stack(3, Txt(title, 18, Ink, true), Txt(detail, 13, Muted));

    // Form pages use two balanced columns on wide screens and preserve reading
    // order in a single column on smaller screens. Never reparent a live field.
    private readonly List<Grid> _responsiveForms = [];
    private Grid AdaptiveForm(FrameworkElement first, FrameworkElement second)
    {
        var grid = Split(first, second);
        grid.RowSpacing = 15;
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _responsiveForms.Add(grid);
        return grid;
    }
    private void FitForms(double width)
    {
        bool vertical = width < 965;
        foreach (var form in _responsiveForms)
        {
            form.RowSpacing = vertical ? 15 : 0;
            var first = (FrameworkElement)form.Children[0];
            var second = (FrameworkElement)form.Children[1];
            Grid.SetColumnSpan(first, vertical ? 2 : 1);
            Grid.SetRow(second, vertical ? 1 : 0);
            Grid.SetColumn(second, vertical ? 0 : 1);
            Grid.SetColumnSpan(second, vertical ? 2 : 1);
        }
    }
}
