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

/// <summary>
/// The progress bar: cut corners, a pink fill that glides along, and a light that runs from left to right while the app is busy.
/// It makes room for itself when it appears and closes again when it is done.
/// </summary>
public sealed class BusyBar : Grid
{
    /// <summary>False in the self-test, so a picture never shows something halfway.</summary>
    public static bool Moving { get; set; } = true;
    static bool Animate => Moving && (SystemParameters.ClientAreaAnimation || SystemParameters.IsRemoteSession && WantsAnimation);
    /// <summary>Remote Desktop turns animations off for the session. The user's own choice in Windows is still in the registry.</summary>
    static bool WantsAnimation => Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "UserPreferencesMask", null) is byte[] { Length: > 4 } mask && (mask[4] & 2) != 0;
    const double Tall = 48, Under = 24;

    readonly Shape _shape = new();
    readonly TextBlock _words = Line(), _count = Line();
    bool _shown;

    static TextBlock Line() => new TextBlock { Style = (Style)Application.Current.FindResource("Heading"), FontSize = 18, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }.Colour(TextBlock.ForegroundProperty, "OnBar");

    public BusyBar()
    {
        Height = 0; Opacity = 0; Visibility = Visibility.Collapsed; ClipToBounds = true; IsHitTestVisible = false;
        var text = new DockPanel { Margin = new(20, 0, 20, 0) };
        DockPanel.SetDock(_count, Dock.Right);
        _count.Margin = new(16, 0, 0, 0);
        // Keeps the white words readable while the light passes behind them.
        text.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 5, ShadowDepth = 1, Direction = 270, Opacity = .45, Color = Colors.Black };
        text.Children.Add(_count);
        text.Children.Add(_words);
        Children.Add(new Grid { Height = Tall, VerticalAlignment = VerticalAlignment.Top, Children = { _shape, text } });
    }

    public void Show(double part, string words, string count, bool atOnce)
    {
        (_words.Text, _count.Text) = (words, count);
        // Going back means a new run: start there, don't slide back.
        Move(_shape, Shape.PartProperty, part, 450, atOnce || !_shown || part < _shape.Part);
        if (_shown) return;
        _shown = true;
        Visibility = Visibility.Visible;
        Move(this, HeightProperty, Tall + Under, 220, atOnce);
        Move(this, OpacityProperty, 1, 220, atOnce);
        var light = new DoubleAnimation(0, 1, TimeSpan.FromSeconds(1.7)) { RepeatBehavior = RepeatBehavior.Forever };
        Timeline.SetDesiredFrameRate(light, 30); // smooth enough, and light work without a graphics card
        _shape.BeginAnimation(Shape.LightProperty, Animate ? light : null);
    }

    public void Hide(bool atOnce)
    {
        if (!_shown) return;
        _shown = false;
        Move(this, HeightProperty, 0, 300, atOnce, () => { if (!_shown) Visibility = Visibility.Collapsed; }); // gone for screen readers too
        Move(this, OpacityProperty, 0, 220, atOnce);
        _shape.BeginAnimation(Shape.LightProperty, null); // nothing keeps running when there is nothing to see
    }

    static void Move(FrameworkElement on, DependencyProperty what, double to, int milliseconds, bool atOnce, Action? after = null)
    {
        var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(atOnce || !Animate ? 0 : milliseconds)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        if (after is not null) a.Completed += (_, _) => after();
        on.BeginAnimation(what, a);
    }

    sealed class Shape : FrameworkElement
    {
        public static readonly DependencyProperty PartProperty = Prop(nameof(Part), 0), LightProperty = Prop("Light", .3);
        static DependencyProperty Prop(string name, double value) => DependencyProperty.Register(name, typeof(double), typeof(Shape), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));
        public double Part => (double)GetValue(PartProperty);

        static Brush Fade(byte middle) => Frozen(new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, 0), GradientStops = { new(Color.FromArgb(0, 255, 255, 255), 0), new(Color.FromArgb(middle, 255, 255, 255), .5), new(Color.FromArgb(0, 255, 255, 255), 1) } });
        static Brush Frozen(Brush b) { b.Freeze(); return b; }
        static readonly Brush Strong = Fade(105), Weak = Fade(28);
        static readonly Brush Gloss = Frozen(new LinearGradientBrush(Color.FromArgb(46, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90));

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight, c = 10, fill = w * Math.Clamp(Part, 0, 1);
            if (w < 2 * c || h < 2 * c) return;
            var g = new StreamGeometry();
            using (var x = g.Open())
            {
                x.BeginFigure(new(c, 0), true, true);
                x.PolyLineTo(new Point[] { new(w - c, 0), new(w, c), new(w, h - c), new(w - c, h), new(c, h), new(0, h - c), new(0, c) }, false, false);
            }
            g.Freeze();
            Color Named(string name) => ((SolidColorBrush)FindResource(name)).Color;
            double band = Math.Max(160, w * .28), at = (double)GetValue(LightProperty) * (w + band) - band;
            dc.PushClip(g);
            dc.DrawRectangle((Brush)FindResource("Bar"), null, new(0, 0, w, h));
            dc.DrawRectangle(Weak, null, new(at, 0, band, h));
            if (fill > 0)
            {
                dc.PushClip(new RectangleGeometry(new(0, 0, fill, h)));
                dc.DrawRectangle(new LinearGradientBrush(Named("Accent"), Named("AccentHover"), 0), null, new(0, 0, fill, h));
                dc.DrawRectangle(Gloss, null, new(0, 0, fill, h * .55));
                dc.DrawRectangle(Strong, null, new(at, 0, band, h));
                dc.Pop();
            }
            dc.Pop();
        }
    }
}
