using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ShareManager;

/// <summary>A box with corners cut at 45 degrees, as in the Roos Works style book.</summary>
public sealed class CutBorder : Decorator
{
    public static readonly DependencyProperty FillProperty = Prop(nameof(Fill), typeof(Brush), null);
    public static readonly DependencyProperty StrokeProperty = Prop(nameof(Stroke), typeof(Brush), null);
    public static readonly DependencyProperty StrokeThicknessProperty = Prop(nameof(StrokeThickness), typeof(double), 1.0);
    public static readonly DependencyProperty CutProperty = Prop(nameof(Cut), typeof(double), 6.0);
    static DependencyProperty Prop(string name, Type type, object? value) => DependencyProperty.Register(name, type, typeof(CutBorder),
        new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush? Stroke { get => (Brush?)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public double StrokeThickness { get => (double)GetValue(StrokeThicknessProperty); set => SetValue(StrokeThicknessProperty, value); }
    public double Cut { get => (double)GetValue(CutProperty); set => SetValue(CutProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        double i = Stroke is null ? 0 : StrokeThickness / 2, w = ActualWidth - i, h = ActualHeight - i, c = Math.Min(Cut, Math.Min(w, h) / 2);
        if (w <= i || h <= i) return;
        var g = new StreamGeometry();
        using (var x = g.Open())
        {
            x.BeginFigure(new(i + c, i), true, true);
            x.PolyLineTo(new Point[] { new(w - c, i), new(w, i + c), new(w, h - c), new(w - c, h), new(i + c, h), new(i, h - c), new(i, i + c) }, true, false);
        }
        g.Freeze();
        dc.DrawGeometry(Fill, Stroke is null ? null : new Pen(Stroke, StrokeThickness) { LineJoin = PenLineJoin.Round }, g);
    }
}

