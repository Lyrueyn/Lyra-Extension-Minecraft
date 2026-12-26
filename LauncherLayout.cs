namespace LyraMinecraft;

// All measurements are in logical pixels, after the navigation column.
internal readonly record struct LauncherLayout(double Gutter, double ContentWidth, double HeroHeight)
{
    public bool StackCards => ContentWidth < 735;
    public static double RailWidth(double windowWidth) => windowWidth < 970 ? 78 : 196;
    public static LauncherLayout Measure(double viewport, double height)
    {
        double gutter = Math.Clamp(Math.Round(viewport * .024), 12, 42);
        double width = Math.Max(1, Math.Floor(viewport - 2 * gutter));
        // Avoid pushing both selectors below the fold on a short laptop screen.
        double maxHeight = Math.Clamp(height * .53, 248, 600);
        return new(gutter, width, Math.Clamp(width * .307, 238, maxHeight));
    }
}
