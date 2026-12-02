using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace IISRivet;

public sealed class Hero : Viewbox
{
    public static readonly DependencyProperty NameOfIconProperty = DependencyProperty.Register(
        nameof(NameOfIcon), typeof(string), typeof(Hero), new PropertyMetadata("", Update));
    public static readonly DependencyProperty InkProperty = DependencyProperty.Register(
        nameof(Ink), typeof(Brush), typeof(Hero), new PropertyMetadata(Brushes.Gray, Update));

    public string NameOfIcon { get => (string)GetValue(NameOfIconProperty); set => SetValue(NameOfIconProperty, value); }
    public Brush Ink { get => (Brush)GetValue(InkProperty); set => SetValue(InkProperty, value); }

    static Hero()
    {
        WidthProperty.OverrideMetadata(typeof(Hero), new FrameworkPropertyMetadata(16d));
        HeightProperty.OverrideMetadata(typeof(Hero), new FrameworkPropertyMetadata(16d));
        VerticalAlignmentProperty.OverrideMetadata(typeof(Hero), new FrameworkPropertyMetadata(VerticalAlignment.Center));
        HorizontalAlignmentProperty.OverrideMetadata(typeof(Hero), new FrameworkPropertyMetadata(HorizontalAlignment.Center));
        IsHitTestVisibleProperty.OverrideMetadata(typeof(Hero), new FrameworkPropertyMetadata(false));
    }

    private static void Update(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        var icon = (Hero)target;
        icon.Child = HeroIcon.Draw(icon.NameOfIcon, icon.Ink);
    }
}

internal static partial class HeroIcon
{
    private static readonly Dictionary<string, Geometry[]> Cache = new(StringComparer.Ordinal);

    internal static Canvas Draw(string icon, Brush ink)
    {
        var canvas = new Canvas { Width = 24, Height = 24, UseLayoutRounding = false };
        if (!Paths.TryGetValue(icon, out var paths)) return canvas;
        if (!Cache.TryGetValue(icon, out var geometries))
            Cache[icon] = geometries = paths.Select(path =>
            {
                var geometry = Geometry.Parse(path);
                geometry.Freeze();
                return geometry;
            }).ToArray();
        foreach (var geometry in geometries)
            canvas.Children.Add(new Path { Data = geometry, Stroke = ink, StrokeThickness = icon == "rivet-mark" ? 2 : 1.65,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round });
        return canvas;
    }
}
