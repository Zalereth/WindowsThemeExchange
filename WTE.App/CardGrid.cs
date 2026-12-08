using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WTE.App;

/// <summary>
/// Cards in columns that fill the page: as many columns of at least <see cref="MinItemWidth"/> as fit, each stretched so the
/// row ends at the page's edge, with <see cref="Gap"/> between them. Each row is as tall as its tallest card.
/// </summary>
public sealed class CardGrid : Panel
{
    public double MinItemWidth { get; set; } = 290;
    public double Gap { get; set; } = 16;

    int Columns(double width) =>
        double.IsInfinity(width) ? Math.Max(1, InternalChildren.Count) : Math.Max(1, (int)((width + Gap) / (MinItemWidth + Gap)));

    double ItemWidth(double width, int cols) =>
        double.IsInfinity(width) ? MinItemWidth : Math.Max(0, (width + Gap) / cols - Gap);

    protected override Size MeasureOverride(Size available)
    {
        var cols = Columns(available.Width);
        var w = ItemWidth(available.Width, cols);
        double height = 0, row = 0;
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            var c = InternalChildren[i];
            c.Measure(new Size(w, double.PositiveInfinity));
            row = Math.Max(row, c.DesiredSize.Height);
            if (i % cols == cols - 1 || i == InternalChildren.Count - 1) { height += row + Gap; row = 0; }
        }
        var width = double.IsInfinity(available.Width) ? cols * (w + Gap) - Gap : available.Width;
        return new Size(Math.Max(0, width), Math.Max(0, height));
    }

    protected override Size ArrangeOverride(Size final)
    {
        var cols = Columns(final.Width);
        var w = ItemWidth(final.Width, cols);
        double y = 0;
        for (int start = 0; start < InternalChildren.Count; start += cols)
        {
            double row = 0;
            for (int i = start; i < Math.Min(start + cols, InternalChildren.Count); i++) row = Math.Max(row, InternalChildren[i].DesiredSize.Height);
            for (int i = start; i < Math.Min(start + cols, InternalChildren.Count); i++)
                InternalChildren[i].Arrange(new Rect((i - start) * (w + Gap), y, w, row));
            y += row + Gap;
        }
        return final;
    }
}

/// <summary>Rounds an element's top corners at any size ("local:Round.Top=11"): a card's picture under its rounded border.</summary>
public static class Round
{
    public static readonly DependencyProperty TopProperty = DependencyProperty.RegisterAttached("Top", typeof(double), typeof(Round),
        new PropertyMetadata(0.0, (d, _) =>
        {
            if (d is not FrameworkElement f) return;
            f.SizeChanged -= Clip;
            f.SizeChanged += Clip;
        }));

    public static double GetTop(DependencyObject d) => (double)d.GetValue(TopProperty);
    public static void SetTop(DependencyObject d, double v) => d.SetValue(TopProperty, v);

    static void Clip(object sender, SizeChangedEventArgs e)
    {
        var f = (FrameworkElement)sender;
        var r = GetTop(f);
        // Taller than the element, so only the top corners are rounded.
        f.Clip = new RectangleGeometry(new Rect(0, 0, f.ActualWidth, f.ActualHeight + r), r, r);
    }

    /// <summary>Rounds all four corners ("local:Round.All=13"), for a picture filling a rounded border.</summary>
    public static readonly DependencyProperty AllProperty = DependencyProperty.RegisterAttached("All", typeof(double), typeof(Round),
        new PropertyMetadata(0.0, (d, _) =>
        {
            if (d is not FrameworkElement f) return;
            f.SizeChanged -= ClipAll;
            f.SizeChanged += ClipAll;
        }));

    public static double GetAll(DependencyObject d) => (double)d.GetValue(AllProperty);
    public static void SetAll(DependencyObject d, double v) => d.SetValue(AllProperty, v);

    static void ClipAll(object sender, SizeChangedEventArgs e)
    {
        var f = (FrameworkElement)sender;
        var r = GetAll(f);
        f.Clip = new RectangleGeometry(new Rect(0, 0, f.ActualWidth, f.ActualHeight), r, r);
    }
}
