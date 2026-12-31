using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace ShareManager;

/// <summary>One line in the language list: flag and name.</summary>
internal sealed record LanguageChoice(ImageSource Flag, string Name)
{
    public override string ToString() => Name; // for screen readers and typing to search
}

/// <summary>
/// Small flags, drawn in code because Windows shows flag emoji as letters ("DE").
/// New language? Add a flag here and a line in L.Languages.
/// </summary>
internal static class Flags
{
    const double W = 60, H = 40;

    static readonly Dictionary<string, ImageSource> Images = new()
    {
        ["nl"] = Stripes(false, ("#AE1C28", 1), ("#FFFFFF", 1), ("#21468B", 1)),
        ["en"] = UnionJack(),
        ["en-US"] = StarsAndStripes(),
        ["de"] = Stripes(false, ("#000000", 1), ("#DD0000", 1), ("#FFCE00", 1)),
        ["fr"] = Stripes(true, ("#0055A4", 1), ("#FFFFFF", 1), ("#EF4135", 1)),
        ["es"] = Stripes(false, ("#AA151B", 1), ("#F1BF00", 2), ("#AA151B", 1)),
    };

    /// <summary>Four squares, for "follow Windows".</summary>
    public static readonly ImageSource Windows = Finish(dc =>
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, W, H));
        foreach (double x in new[] { 11.0, 31.0 })
            foreach (double y in new[] { 1.0, 21.0 })
                dc.DrawRectangle(Fill("#0078D4"), null, new Rect(x, y, 18, 18));
    });

    public static bool Has(string code) => Images.ContainsKey(code);
    public static ImageSource Get(string code) => Images[code];

    /// <summary>Flag with the name next to it.</summary>
    public static DataTemplate Template()
    {
        var image = new FrameworkElementFactory(typeof(Image));
        image.SetValue(FrameworkElement.WidthProperty, 21.0);
        image.SetValue(FrameworkElement.HeightProperty, 14.0);
        image.SetBinding(Image.SourceProperty, new Binding(nameof(LanguageChoice.Flag)));
        var frame = new FrameworkElementFactory(typeof(Border));
        frame.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 9, 0));
        frame.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        frame.AppendChild(image);
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(LanguageChoice.Name)));
        var row = new FrameworkElementFactory(typeof(StackPanel));
        row.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        row.AppendChild(frame);
        row.AppendChild(text);
        return new DataTemplate { VisualTree = row };
    }

    // ---- Drawing ----

    static Brush Fill(string color)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        b.Freeze();
        return b;
    }

    static ImageSource Finish(System.Action<DrawingContext> draw)
    {
        var group = new DrawingGroup();
        using (var dc = group.Open())
        {
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, W, H)));
            draw(dc);
            dc.Pop();
        }
        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }

    /// <summary>Thin grey edge, so white shows on a light background.</summary>
    static void Edge(DrawingContext dc) => dc.DrawRectangle(null, new Pen(Fill("#66808080"), 2), new Rect(1, 1, W - 2, H - 2));

    static ImageSource Stripes(bool vertical, params (string Color, double Size)[] stripes) => Finish(dc =>
    {
        double total = 0, at = 0;
        foreach (var s in stripes) total += s.Size;
        foreach (var (color, part) in stripes)
        {
            double size = part / total * (vertical ? W : H);
            dc.DrawRectangle(Fill(color), null, vertical ? new Rect(at, 0, size, H) : new Rect(0, at, W, size));
            at += size;
        }
        Edge(dc);
    });

    /// <summary>Simplified: fifty stars cannot be seen at this size.</summary>
    static ImageSource StarsAndStripes() => Finish(dc =>
    {
        Brush white = Fill("#FFFFFF"), red = Fill("#B22234");
        const double stripe = H / 13;
        dc.DrawRectangle(white, null, new Rect(0, 0, W, H));
        for (int i = 0; i < 13; i += 2) dc.DrawRectangle(red, null, new Rect(0, i * stripe, W, stripe));
        dc.DrawRectangle(Fill("#3C3B6E"), null, new Rect(0, 0, 26, 7 * stripe));
        for (int y = 0; y < 3; y++)
            for (int x = 0; x < 4; x++)
                dc.DrawEllipse(white, null, new Point(4.5 + x * 5.7, 4 + y * 6.8), 1.6, 1.6);
        Edge(dc);
    });

    static ImageSource UnionJack() => Finish(dc =>
    {
        Brush white = Fill("#FFFFFF"), red = Fill("#C8102E");
        dc.DrawRectangle(Fill("#012169"), null, new Rect(0, 0, W, H));
        foreach (var (brush, width) in new[] { (white, 8.0), (red, 3.0) })
        {
            dc.DrawLine(new Pen(brush, width), new Point(0, 0), new Point(W, H));
            dc.DrawLine(new Pen(brush, width), new Point(0, H), new Point(W, 0));
        }
        foreach (var (brush, width) in new[] { (white, 13.0), (red, 8.0) })
        {
            dc.DrawRectangle(brush, null, new Rect((W - width) / 2, 0, width, H));
            dc.DrawRectangle(brush, null, new Rect(0, (H - width) / 2, W, width));
        }
        Edge(dc);
    });
}
