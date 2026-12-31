using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ShareManager;

/// <summary>Small building blocks, so every page looks the same.</summary>
static class Ui
{
    static object Res(string name) => Application.Current.FindResource(name);

    public static T Colour<T>(this T e, DependencyProperty p, string name) where T : FrameworkElement { e.SetResourceReference(p, name); return e; }
    public static T Gap<T>(this T e, double left = 0, double top = 0, double right = 0, double bottom = 0) where T : FrameworkElement { e.Margin = new(left, top, right, bottom); return e; }

    public static TextBlock Text(string text, string style = "Body", string? colour = null, bool bold = false, double size = 0)
    {
        var t = new TextBlock { Text = text, Style = (Style)Res(style), TextWrapping = TextWrapping.Wrap };
        if (colour != null) t.Colour(TextBlock.ForegroundProperty, colour);
        if (bold) t.FontWeight = FontWeights.SemiBold;
        if (size > 0) { t.FontSize = size; t.LineHeight = double.NaN; }
        return t;
    }
    public static TextBlock Quiet(string text) => Text(text, "Quiet");
    public static TextBlock Heading(string text) => Text(text, "Heading", size: 16).Gap(bottom: 8);

    public static Button Button(string text, Action run, bool main = false)
    {
        var b = new Button { Content = text, Style = (Style)Res(main ? "MainButton" : "PlainButton"), Height = 44, FontSize = 15 };
        b.Click += (_, _) => run();
        return b;
    }

    public static StackPanel Stack(params UIElement?[] items) { var p = new StackPanel(); foreach (var i in items) if (i != null) p.Children.Add(i); return p; }

    /// <summary>Items next to each other that move to a new line when there is no room.</summary>
    public static WrapPanel Wrap(double gap, params UIElement?[] items)
    {
        var p = new WrapPanel { Margin = new(0, 0, -gap, -gap) };
        foreach (var i in items.OfType<FrameworkElement>()) { i.Margin = new(0, 0, gap, gap); p.Children.Add(i); }
        return p;
    }

    /// <summary>Columns; a width of 0 means "as wide as the content", otherwise a share of the room.</summary>
    public static Grid Columns(double gap, params (double Share, UIElement Item)[] items)
    {
        var g = new Grid();
        for (int i = 0; i < items.Length; i++)
        {
            if (i > 0) g.ColumnDefinitions.Add(new() { Width = new(gap) });
            g.ColumnDefinitions.Add(new() { Width = items[i].Share == 0 ? GridLength.Auto : new(items[i].Share, GridUnitType.Star) });
            Grid.SetColumn(items[i].Item, i * 2);
            g.Children.Add(items[i].Item);
        }
        return g;
    }

    public static CutBorder Card(UIElement content, string line = "Line", Thickness? padding = null)
    {
        var c = new CutBorder { Cut = 9, Child = new Border { Child = content, Padding = padding ?? new(18, 14, 18, 16) } };
        return c.Colour(CutBorder.FillProperty, "Field").Colour(CutBorder.StrokeProperty, line);
    }

    public static System.Windows.Shapes.Path Icon(string name, string colour, double size = 16) => new System.Windows.Shapes.Path
    {
        Data = (Geometry)Res(name), Width = size, Height = size, StrokeThickness = 1.6, VerticalAlignment = VerticalAlignment.Center,
        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
    }.Colour(Shape.StrokeProperty, colour);

    public static Border Line() => new Border { Height = 1 }.Colour(Border.BackgroundProperty, "Line");

    public static RadioButton Choice(string group, object content, bool on, Action pick)
    {
        var r = new RadioButton { GroupName = group, Content = content is string s ? Text(s) : content, IsChecked = on, Style = (Style)Res("Choice"), HorizontalContentAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center };
        if (content is string name) AutomationProperties.SetName(r, name);
        r.Checked += (_, _) => pick();
        return r;
    }

    /// <summary>A choice with a line of explanation under it.</summary>
    public static RadioButton BigChoice(string group, string title, string text, bool on, Action pick)
    {
        var r = Choice(group, Stack(Text(title, bold: true), Quiet(text)), on, pick);
        r.VerticalContentAlignment = VerticalAlignment.Top;
        AutomationProperties.SetName(r, title + ". " + text);
        return r;
    }

    public static CheckBox Switch(string text, bool on, Action<bool> change)
    {
        var c = new CheckBox { Content = Text(text), IsChecked = on, Style = (Style)Res("Switch"), HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(c, text);
        c.Checked += (_, _) => change(true);
        c.Unchecked += (_, _) => change(false);
        return c;
    }

    public static ComboBox List<T>(string name, IEnumerable<(T Value, string Text)> items, T now, Action<T> change)
    {
        var all = items.ToList();
        var c = new ComboBox { MinWidth = 180, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var i in all) c.Items.Add(i.Text);
        c.SelectedIndex = Math.Max(0, all.FindIndex(i => Equals(i.Value, now)));
        AutomationProperties.SetName(c, name);
        c.SelectionChanged += (_, _) => { if (c.SelectedIndex >= 0) change(all[c.SelectedIndex].Value); };
        return c;
    }
}

/// <summary>A text or password field with a hint in it.</summary>
sealed class Field : Grid
{
    readonly TextBox? _text;
    readonly PasswordBox? _password;
    readonly TextBlock _hint;
    public event Action? Enter;
    public event Action? Edited;

    public string Value
    {
        get => _text?.Text ?? _password!.Password;
        set { if (_text != null) _text.Text = value; else _password!.Password = value; }
    }

    public Field(string hint, string value = "", bool secret = false, int max = 256, string fill = "Field", double height = 0)
    {
        var frame = new CutBorder { Cut = 8 }.Colour(CutBorder.FillProperty, fill).Colour(CutBorder.StrokeProperty, "Line");
        Control box = secret ? _password = new PasswordBox { MaxLength = max } : _text = new TextBox { MaxLength = max };
        AutomationProperties.SetName(box, hint);
        _hint = Ui.Text(hint, colour: "Muted").Gap(14, 0, 14);
        _hint.TextWrapping = TextWrapping.NoWrap;
        _hint.TextTrimming = TextTrimming.CharacterEllipsis;
        _hint.VerticalAlignment = VerticalAlignment.Center;
        _hint.IsHitTestVisible = false;
        Children.Add(frame);
        Children.Add(_hint);
        Children.Add(box);
        void Changed() { _hint.Visibility = Value.Length == 0 ? Visibility.Visible : Visibility.Collapsed; Edited?.Invoke(); }
        if (_text != null) _text.TextChanged += (_, _) => Changed(); else _password!.PasswordChanged += (_, _) => Changed();
        box.GotKeyboardFocus += (_, _) => { frame.Colour(CutBorder.StrokeProperty, "Text"); frame.StrokeThickness = 1.5; };
        box.LostKeyboardFocus += (_, _) => { frame.Colour(CutBorder.StrokeProperty, "Line"); frame.StrokeThickness = 1; };
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter && height == 0) { e.Handled = true; Enter?.Invoke(); } };
        if (height > 0 && _text != null)
        {
            _text.Style = (Style)Application.Current.FindResource("LongText");
            _text.Height = height;
            _hint.VerticalAlignment = VerticalAlignment.Top;
            _hint.Margin = new(14, 12, 14, 0);
        }
        Value = value;
        MinWidth = 150;
    }

    public void Focus2() => (_text as Control ?? _password)!.Focus();
}
