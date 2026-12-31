using System.Diagnostics;
using System.Net;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using Microsoft.Win32;
using static ShareManager.Ui;

namespace ShareManager;

/// <summary>The window. Every page is a method that builds it; changing the language simply builds it again.</summary>
public sealed class MainWindow : Window
{
    public enum Page { Welcome, Drives, Find, Connect, Drive, Settings, Guide, Import, Report, Existing, Setup }

    readonly App _app;
    readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    readonly StackPanel _nav = new() { Margin = new(10, 0, 10, 0) };
    readonly Border _side = new();
    readonly StackPanel _update = new() { Margin = new(10, 0, 10, 14) };
    string _report = "";
    Page _page;
    bool _going;
    string _letter = "", _shown = "";
    /// <summary>Goes up with every page, so an answer that comes late does not land on another page.</summary>
    int _visit;

    Settings S => _app.Settings;
    INetwork Net => _app.Network;
    Watcher W => _app.Watcher;

    public MainWindow(App app)
    {
        _app = app;
        Title = "Roos Works Share Manager";
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/app.ico"));
        Width = 1080; Height = 740; MinWidth = 860; MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;
        FontSize = 14;
        this.Colour(FontFamilyProperty, "BodyFont").Colour(BackgroundProperty, "Bg").Colour(ForegroundProperty, "Text");
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 36, GlassFrameThickness = new(0, 0, 0, 1), ResizeBorderThickness = new(6), CornerRadius = new(0), UseAeroCaptionButtons = false });
        SourceInitialized += (_, _) => Theme.StyleFrame(this);
        W.Changed += OnStates;
        W.Changed += ShowProgress;
        _scroll.ScrollChanged += (_, _) => ShowToTop();
        _app.UpdateChanged += ShowUpdate;
        Closed += (_, _) => { W.Changed -= OnStates; W.Changed -= ShowProgress; _app.UpdateChanged -= ShowUpdate; _scan?.Cancel(); _app.OnWindowClosed(); };
        // A maximised window sticks out over the edge of the screen a little.
        StateChanged += (_, _) => { if (Content is Grid g) g.Margin = WindowState == WindowState.Maximized ? new(7) : new(0); };
        Build();
        Go(!S.Welcomed ? Page.Welcome : S.Setup == Setup.Ask ? Page.Setup : Page.Drives);
    }

    void Build()
    {
        Button Caption(string icon, string name, Action run)
        {
            var b = new Button { Style = (Style)FindResource("CaptionButton"), Tag = FindResource(icon), ToolTip = name };
            AutomationProperties.SetName(b, name);
            b.Click += (_, _) => run();
            return b;
        }
        _nav.Children.Clear();
        foreach (var (page, icon, text) in new[] { (Page.Drives, "IconDrive", L.T("My drives")), (Page.Find, "IconFind", L.T("Find shares")), (Page.Settings, "IconSettings", L.T("Settings")), (Page.Guide, "IconGuide", L.T("Guide")) })
        {
            var r = new RadioButton { Style = (Style)FindResource("Nav"), Tag = FindResource(icon), Content = text, GroupName = "Nav", Margin = new(0, 0, 0, 4), DataContext = page };
            // Checked also fires for screen readers; Click is for going back from a page inside this part.
            r.Checked += (_, _) => { if (!_going) Go(page); };
            r.Click += (_, _) => { if (_page != page) Go(page); };
            _nav.Children.Add(r);
        }
        var name = Text("Share Manager", "Heading", size: 16).Gap(24, 18, 0, 22);
        var traces = Traces();
        DockPanel.SetDock(name, Dock.Top);
        DockPanel.SetDock(traces, Dock.Bottom);
        DockPanel.SetDock(_update, Dock.Bottom);
        ShowUpdate();
        if (_side.Child is Panel old) old.Children.Clear();
        var side = new DockPanel();
        side.Children.Add(name); side.Children.Add(traces); side.Children.Add(_update); side.Children.Add(_nav);
        _side.Child = side;
        _side.Width = 230;
        _side.Colour(Border.BackgroundProperty, "Panel");

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        buttons.Children.Add(Caption("IconMinimise", L.T("Minimise"), () => WindowState = WindowState.Minimized));
        buttons.Children.Add(Caption("IconClose", L.T("Close"), Close));

        if (Content is Grid before) before.Children.Clear();
        var g = new Grid().Colour(Panel.BackgroundProperty, "Bg");
        g.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new());
        g.Children.Add(_side);
        _scroll.Margin = new(0, 36, 0, 0);
        Grid.SetColumn(_scroll, 1); g.Children.Add(_scroll);
        _toTop = ToTop();
        Grid.SetColumn(_toTop, 1); g.Children.Add(_toTop);
        ShowToTop();
        Grid.SetColumn(buttons, 1); g.Children.Add(buttons);
        Content = g;
        Language = System.Windows.Markup.XmlLanguage.GetLanguage(L.Culture.IetfLanguageTag);
    }

    /// <summary>Floats over the guide, because that is the only long page to read.</summary>
    Button? _toTop;

    Button ToTop()
    {
        var arrow = new System.Windows.Shapes.Path { Data = Geometry.Parse("M1,7 L7,1 L13,7 M7,1 V14"), StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 10, 0) }.Colour(System.Windows.Shapes.Shape.StrokeProperty, "OnAccent");
        var b = new Button
        {
            Style = (Style)FindResource("MainButton"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(0, 0, 32, 24), Visibility = Visibility.Collapsed,
            Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { arrow, new TextBlock { Text = L.T("Back to top"), VerticalAlignment = VerticalAlignment.Center } } },
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Direction = 270, Opacity = .45, Color = Colors.Black },
        };
        AutomationProperties.SetName(b, L.T("Back to top"));
        b.Click += (_, _) =>
        {
            // The button disappears, so who uses the keyboard goes on at the first chapter button.
            (_scroll.Content as FrameworkElement)?.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.First));
            _scroll.ScrollToTop();
        };
        return b;
    }

    void ShowToTop()
    {
        if (_toTop is not null) _toTop.Visibility = _page == Page.Guide && _scroll.VerticalOffset > 200 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Stands wherever a password is typed. The app itself only remembers for which servers Windows has an account.</summary>
    static TextBlock SafeNote() => Quiet(L.T("Your user name and password are not stored in this app. Windows keeps them in its own safe place, Credential Manager."));

    /// <summary>One bar for all pages, so it keeps gliding when a page is built again.</summary>
    readonly BusyBar _busy = new();

    /// <summary>Puts the bar in a new page.</summary>
    BusyBar Busy()
    {
        (_busy.Parent as Panel)?.Children.Remove(_busy);
        return _busy;
    }

    void ShowProgress() => ShowProgress(false);
    void ShowProgress(bool atOnce)
    {
        if (_page == Page.Find && _scanPart is { } p) _busy.Show(p, L.T("Scanning your network…"), (int)(p * 100) + "%", atOnce);
        else if (_page == Page.Drives && W.Progress is { } c) _busy.Show(c.Done / (double)c.Total, L.T("Checking your drives…"), L.F("{0} of {1}", c.Done, c.Total), atOnce);
        else _busy.Hide(atOnce);
    }

    /// <summary>The trace pattern from the style book.</summary>
    static FrameworkElement Traces()
    {
        System.Windows.Shapes.Path P(string data, string colour) => new System.Windows.Shapes.Path { Data = Geometry.Parse(data), StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round }.Colour(System.Windows.Shapes.Shape.StrokeProperty, colour);
        var c = new Canvas { Height = 70, IsHitTestVisible = false, ClipToBounds = true };
        c.Children.Add(P("M0,26 H36 L56,46 H92 M0,38 H31 L51,58 H76 M230,14 H190 L170,34 H148 M100,46 A4,4 0 1 1 92,46 A4,4 0 1 1 100,46 M84,58 A4,4 0 1 1 76,58 A4,4 0 1 1 84,58 M148,34 A4,4 0 1 1 140,34 A4,4 0 1 1 148,34", "Track"));
        c.Children.Add(P("M230,26 H195 L175,46 H162 M162,46 A4,4 0 1 1 154,46 A4,4 0 1 1 162,46", "Leaf"));
        return c;
    }

    // ---- Going from page to page ----

    public void OpenDrive(string letter) { if (W.Find(letter) is null) return; _letter = letter; Go(Page.Drive); }

    public void Go(Page page)
    {
        _page = page;
        _visit++;
        if (page != Page.Find) _scan?.Cancel();
        _side.Visibility = page == Page.Welcome || page == Page.Setup && S.Setup == Setup.Ask ? Visibility.Collapsed : Visibility.Visible;
        var section = page switch { Page.Drive or Page.Import or Page.Existing => Page.Drives, Page.Connect => Page.Find, Page.Report or Page.Setup => Page.Settings, _ => page };
        _going = true;
        foreach (RadioButton r in _nav.Children) r.IsChecked = r.DataContext is Page p && p == section;
        _going = false;
        Show(page switch
        {
            Page.Welcome => WelcomePage(), Page.Find => FindPage(), Page.Connect => ConnectPage(), Page.Drive => DrivePage(),
            Page.Settings => SettingsPage(), Page.Guide => GuidePage(), Page.Import => ImportPage(), Page.Report => ReportPage(), Page.Existing => ExistingPage(), Page.Setup => SetupPage(), _ => DrivesPage(),
        });
        ShowProgress(true);
        _scroll.ScrollToTop();
        if (_checked.Text.Length > 0) { _checked = ("", false); ShowUpdate(); }
    }

    void Show(FrameworkElement content)
    {
        content.Margin = new(32, 8, 32, 28);
        content.MaxWidth = 860;
        content.HorizontalAlignment = HorizontalAlignment.Stretch;
        _scroll.Content = content;
        _shown = Signature();
    }

    /// <summary>What this page shows of the drives. The page is only built again when that changes, so typing is not disturbed.</summary>
    string Signature() => _page switch
    {
        Page.Drives => string.Join("|", W.States.Select(s => $"{s.Drive.Letter}{s.Drive.Name}{s.Drive.Mode}{s.Problem}{s.Finding is null}{s.Checking && s.Finding is null}")),
        Page.Drive => W.Find(_letter) is { } s ? $"{s.Problem}{s.Finding is null}{s.Finding?.Code}" : "",
        _ => "",
    };

    void OnStates()
    {
        if (_page is not (Page.Drives or Page.Drive) || Signature() == _shown) return;
        double at = _scroll.VerticalOffset;
        Show(_page == Page.Drives ? DrivesPage() : DrivePage());
        _scroll.ScrollToVerticalOffset(at);
    }

    static FrameworkElement Title2(string title, string sub, params UIElement[] buttons)
    {
        var words = Stack(Text(title, "Heading", size: 26), Quiet(sub));
        if (buttons.Length == 0) return words.Gap(bottom: 20);
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (FrameworkElement b in buttons) { b.Margin = new(8, 0, 0, 0); right.Children.Add(b); }
        return Columns(12, (1, words), (0, right)).Gap(bottom: 20);
    }

    // ---- First start ----

    FrameworkElement WelcomePage()
    {
        // An installed copy without settings has nothing left to ask.
        var go = Button(L.T("Next"), () =>
        {
            if (S.Setup == Setup.Ask) { Go(Page.Setup); return; }
            S.Welcomed = true;
            Store.Save(S);
            _app.ShowTray();
            AfterSetup();
        }, true);
        go.HorizontalAlignment = HorizontalAlignment.Left;
        go.MinWidth = 180;
        return Stack(
            Title2(L.T("Welcome to Share Manager"), L.T("Connects shared folders on your network as drives, and tells you what is wrong when one stops working.")),
            Heading(L.T("Language")), LanguageList(Page.Welcome).Gap(bottom: 24),
            Heading(L.T("How do you want to use it?")), ModeChoice(() => { }).Gap(bottom: 8),
            Quiet(L.T("You can change this later under Settings.")).Gap(bottom: 24),
            Quiet(L.T("Share Manager sends a small usage report to Roos Works when it starts and then every 24 hours: the version of the app, the version of Windows and a random number for this installation. No names, files or settings. This can't be turned off; the full text is under Settings.")).Gap(bottom: 24),
            go);
    }

    /// <summary>Installed or portable. Comes after the welcome page, once after an update from 0.9, and from Settings when portable.</summary>
    FrameworkElement SetupPage()
    {
        bool install = true, background = true, start = !S.Welcomed || S.Setup == Setup.Portable || _app.StartsWithWindows;
        var below = new StackPanel();
        var error = Text("", colour: "Warn").Gap(top: 12);
        error.Visibility = Visibility.Collapsed;
        void Below()
        {
            below.Children.Clear();
            Button go;
            if (install)
            {
                var auto = Switch(L.T("Start with Windows"), start, v => start = v);
                auto.IsEnabled = background;
                below.Children.Add(Switch(L.T("Run in the background"), background, v => { background = v; auto.IsEnabled = v; }));
                below.Children.Add(Quiet(L.T("The app stays next to the clock when you close the window, and keeps watching your drives.")).Gap(48, 2, 0, 12));
                below.Children.Add(auto);
                below.Children.Add(Quiet(L.T("Needed to watch your drives after a restart.")).Gap(48, 2, 0, 20));
                below.Children.Add(Quiet(L.T("The app is copied to your own user folder and gets a place in the Start menu. After that you can delete the file you downloaded.")).Gap(bottom: 20));
                go = Button(L.T("Install"), () =>
                {
                    if (_app.Install(background, start) is not { } problem) return;
                    error.Text = L.F("Installing didn't work: {0}", problem);
                    error.Visibility = Visibility.Visible;
                }, true);
            }
            else
            {
                below.Children.Add(Quiet(L.T("Drives you connect stay in Windows when you close the app. Your settings are kept in your user folder on this PC, not next to the app.")).Gap(bottom: 20));
                go = Button(L.T("Start"), () => { _app.UsePortable(); AfterSetup(); }, true);
            }
            go.MinWidth = 180;
            below.Children.Add(Wrap(8, go, S.Setup == Setup.Portable ? Button(L.T("Back"), () => Go(Page.Settings)) : !S.Welcomed ? Button(L.T("Back"), () => Go(Page.Welcome)) : null));
        }
        void Pick(bool v) { install = v; error.Visibility = Visibility.Collapsed; Below(); }
        Below();
        return Stack(
            Title2(L.T("Install or use portable?"), S.Welcomed ? L.T("Share Manager can now be installed. Your drives and settings stay as they are.") : L.T("You can change this later under Settings.")),
            App.IsElevated ? Card(Text(L.T("The app runs as administrator. Drives you connect now may not show up in Explorer. Close the app and start it normally."), colour: "Warn"), "Warn").Gap(bottom: 16) : null,
            Columns(10,
                (1, BigChoice("Setup", L.T("Install on this PC"), L.T("Can watch your drives in the background and start with Windows. You don't need to be an administrator."), true, () => Pick(true))),
                (1, BigChoice("Setup", L.T("Portable"), L.T("Nothing is installed. The app only runs while its window is open."), false, () => Pick(false)))).Gap(bottom: 24),
            below, error);
    }

    FrameworkElement LanguageList(Page page)
    {
        var c = new ComboBox { Width = 330, HorizontalAlignment = HorizontalAlignment.Left, ItemTemplate = Flags.Template() };
        AutomationProperties.SetName(c, L.T("Language"));
        c.Items.Add(new LanguageChoice(Flags.Windows, L.F("Same as Windows ({0})", L.Languages.First(l => l.Code == L.Resolve(L.FollowWindows)).Name)));
        foreach (var l in L.Languages) c.Items.Add(new LanguageChoice(Flags.Get(l.Code), l.Name));
        c.SelectedIndex = 1 + Array.FindIndex(L.Languages, l => l.Code == S.Language);
        c.SelectionChanged += (_, _) =>
        {
            S.Language = c.SelectedIndex <= 0 ? L.FollowWindows : L.Languages[c.SelectedIndex - 1].Code;
            Store.Save(S);
            L.Set(S.Language);
            Dispatcher.BeginInvoke(() => { Build(); Go(page); });
        };
        return c;
    }

    FrameworkElement ModeChoice(Action changed)
    {
        void Set(bool advanced) { S.Advanced = advanced; Store.Save(S); changed(); }
        return Columns(10,
            (1, BigChoice("Level", L.T("Simple"), L.T("Only what you need, in plain words. The app chooses the rest."), !S.Advanced, () => Set(false))),
            (1, BigChoice("Level", L.T("Advanced"), L.T("Also IP addresses, scan range, hidden shares, each check and error numbers."), S.Advanced, () => Set(true))));
    }

    // ---- My drives ----

    FrameworkElement DrivesPage()
    {
        var states = W.States;
        var others = Others();
        int need = states.Count(s => Doctor.NeedsUser(s.Problem)), bad = states.Count(s => s.Problem != Problem.None);
        var sub = states.Count == 0 ? (others.Count == 0 ? L.T("Nothing connected yet") : L.T("No drives in this list yet")) : states.Any(s => s.Finding is null) ? L.T("Checking…")
            : need > 0 ? L.F(need == 1 ? "{0} drive needs you" : "{0} drives need you", need)
            : bad > 0 ? L.F(bad == 1 ? "{0} drive isn't working" : "{0} drives aren't working", bad) : L.T("Everything is connected");
        var buttons = new List<UIElement> { Button(L.T("Import"), OnImport) };
        if (states.Count > 0) { buttons.Add(Button(L.T("Export"), OnExport)); buttons.Add(Button(L.T("Add a drive"), () => Go(Page.Find), true)); }
        var page = Stack(Title2(L.T("My drives"), sub, buttons.ToArray()), Busy());
        if (App.IsElevated) page.Children.Add(Card(Text(L.T("The app runs as administrator. Drives you connect now may not show up in Explorer. Close the app and start it normally."), colour: "Warn"), "Warn").Gap(bottom: 10));
        if (states.Count == 0)
        {
            var find = Button(L.T("Find shares"), () => Go(Page.Find), true);
            find.HorizontalAlignment = HorizontalAlignment.Left;
            page.Children.Add(Card(Stack(Text(L.T("Add your first drive"), "Heading"), Text(L.T("Look for shared folders on your network, or type the address if you know it.")).Gap(0, 8, 0, 18), find), padding: new(32, 36, 32, 36)));
        }
        foreach (var s in states) page.Children.Add(DriveRow(s).Gap(bottom: 10));

        if (others.Count > 0)
            page.Children.Add(Columns(12, (1, Text(L.F("Windows already has these network drives: {0}", string.Join(", ", others.Select(d => d.Letter + ":"))))), (0, Button(L.T("Look at them"), () => Go(Page.Existing)))).Gap(top: 14));
        return page;
    }

    // ---- Drives that were there before this app ----

    /// <summary>What is connected on this PC but not in the list. Tests replace it.</summary>
    internal Func<List<Drive>> Existing { get; set; } = WindowsNetwork.Existing;

    List<Drive> Others() => Existing().Where(d => S.Drives.All(x => x.Letter != d.Letter)).ToList();

    /// <summary>The first page after the questions of the first start.</summary>
    public void AfterSetup() => Go(Others().Count > 0 ? Page.Existing : Page.Drives);

    FrameworkElement ExistingPage()
    {
        var found = Others();
        var chosen = new HashSet<Drive>(found);
        var mode = Mode.Watch;
        var rows = new StackPanel();
        foreach (var d in found)
        {
            var tick = Switch($"{d.Letter}:  {d.Name}", true, on => { if (on) chosen.Add(d); else chosen.Remove(d); });
            rows.Children.Add(Card(Stack(Columns(12, (1, tick), (1, Quiet(d.Path))),
                d.External ? Quiet(L.T("Connected by your organisation or a script")).Gap(48, 2, 0, 0) : null)).Gap(bottom: 8));
        }
        var add = Button(L.T("Add to this list"), () =>
        {
            var list = found.Where(chosen.Contains).ToList();
            foreach (var d in list) d.Mode = mode;
            S.Drives.AddRange(list);
            Store.Save(S);
            W.Sync();
            Go(Page.Drives);
            _ = W.CheckVisiblyAsync(W.States.Where(s => s.Finding is null), false);
        }, true);
        return Stack(Title2(L.T("You already have these network drives"), L.T("Choose which ones to show in Share Manager. The drives themselves don't change.")), rows,
            found.Any(d => d.External) ? Quiet(L.T("If your organisation or a script connects a drive, the app can watch it and tell you what is wrong. It doesn't reconnect or remove it.")).Gap(0, 4, 0, 0) : null,
            Heading(L.T("What should the app do with them?")).Gap(0, 20, 0, 8), AfterChoice("Existing", mode, m => mode = m),
            Wrap(8, add, Button(L.T("Not now"), () => Go(Page.Drives))).Gap(0, 24, -8, -8));
    }

    FrameworkElement DriveRow(DriveState s)
    {
        bool ok = s.Problem == Problem.None, unknown = s.Finding is null;
        var colour = unknown ? "Muted" : ok ? "Leaf" : "Warn";
        var state = new StackPanel { Orientation = Orientation.Horizontal };
        if (!unknown) state.Children.Add(Icon(ok ? "IconOk" : "IconWarn", colour).Gap(right: 8));
        state.Children.Add(Text(unknown ? L.T("Checking…") : Doctor.Title(s.Problem), colour: colour, bold: true));
        bool watch = s.Drive.Mode == Mode.Watch;
        var watching = _app.RunsInBackground ? L.T("Monitoring on") : L.T("Checked while the app is open");
        var sub = ok ? (watch ? watching : L.T("Monitoring off")) : Doctor.NeedsUser(s.Problem) ? L.T("Needs you") : watch ? (s.Drive.External ? watching : L.T("Tries again by itself")) : L.T("Monitoring off");
        var letter = Text(s.Drive.Letter + ":", "Heading", size: 24);
        letter.Width = 40; letter.VerticalAlignment = VerticalAlignment.Center;
        var path = Quiet(s.Drive.Path); path.TextTrimming = TextTrimming.CharacterEllipsis; path.TextWrapping = TextWrapping.NoWrap;
        var name = Text(s.Drive.Name, bold: true); name.TextTrimming = TextTrimming.CharacterEllipsis; name.TextWrapping = TextWrapping.NoWrap;
        var right = Stack(state, Quiet(sub).Gap(left: unknown ? 0 : 24)); right.Width = 230;
        var arrow = Icon("IconNext", "Muted", 14); arrow.Width = 8;
        var b = new Button { Style = (Style)FindResource("Row"), Padding = new(18, 13, 18, 13), Content = Columns(14, (0, letter), (1, Stack(name, path)), (0, right), (0, arrow)) };
        AutomationProperties.SetName(b, $"{s.Drive.Letter}: {s.Drive.Name}, {(unknown ? L.T("Checking…") : Doctor.Title(s.Problem))}");
        b.Click += (_, _) => OpenDrive(s.Drive.Letter);
        return b;
    }

    // ---- One drive ----

    FrameworkElement DrivePage()
    {
        if (W.Find(_letter) is not { } s) return DrivesPage();
        var d = s.Drive;
        var letter = Text(d.Letter + ":", "Heading", size: 40).Gap(right: 4);
        letter.VerticalAlignment = VerticalAlignment.Center;
        var open = Button(L.T("Open folder"), () => Start("explorer.exe", d.Letter + @":\"), s.Finding?.Problem == Problem.None);
        open.VerticalAlignment = VerticalAlignment.Center;
        open.IsEnabled = s.Finding is { Problem: Problem.None or Problem.Full };
        var page = Stack(Columns(14, (0, letter), (1, Stack(Text(d.Name, "Heading", size: 26), Quiet(d.Path))), (0, open)).Gap(bottom: 18));

        if (s.Finding is null) page.Children.Add(Quiet(L.T("Checking…")).Gap(bottom: 18));
        else if (s.Problem != Problem.None) page.Children.Add(ProblemCard(s).Gap(bottom: 20));

        if (S.Advanced && s.Finding is { } f) page.Children.Add(Checks(s, f).Gap(bottom: 20));

        // Name, letter and mode
        var name = new Field(L.T("Name"), d.Name, max: 60);
        var note = Quiet("");
        note.Visibility = Visibility.Collapsed;
        var save = Button(L.T("Save name"), () => { });
        async void Rename()
        {
            d.Name = Store.CleanName(name.Value, d.Path);
            Store.Save(S);
            if (!d.External) await Task.Run(() => Net.SetLabel(d.Letter, d.Path, d.Name));
            if (_page == Page.Drive && _letter == d.Letter) Go(Page.Drive);
        }
        save.Click += (_, _) => Rename();
        name.Enter += Rename;
        page.Children.Add(Heading(L.T("Name")));
        page.Children.Add(Columns(10, (1, name), (0, save)).Gap(bottom: 20));

        if (!d.External)
        {
            var list = List(L.T("Drive letter"), FreeLetters(d.Letter).Select(l => (l, l + ":")), d.Letter, async l =>
            {
                if (l == d.Letter) return;
                IsEnabled = false;
                var moved = new Drive { Letter = l, Path = d.Path, Name = d.Name, Mode = d.Mode };
                var f = await Task.Run(() =>
                {
                    if (!Watcher.Disconnect(Net, d, false)) return new Finding(Problem.Unknown, 2404);
                    return Doctor.Check(moved, Net, true);
                });
                IsEnabled = true;
                if (f.Code == 2404) { note.Text = L.T("Files on this drive are still open. Close them first."); note.Visibility = Visibility.Visible; return; }
                d.Letter = l;
                _letter = l;
                Store.Save(S);
                W.Sync();
                W.Take(s, f);
                Go(Page.Drive);
            });
            page.Children.Add(Heading(L.T("Drive letter")));
            page.Children.Add(list.Gap(bottom: 20));
            page.Children.Add(note.Gap(0, -12, 0, 16));
        }

        Action<Mode> setMode = m => { d.Mode = m; Store.Save(S); W.Sync(); OnStates(); };
        page.Children.Add(Heading(L.T("Monitoring")));
        if (_app.RunsInBackground)
        {
            page.Children.Add(Switch(L.T("Monitor this drive"), d.Mode == Mode.Watch, on => setMode(on ? Mode.Watch : Mode.Once)));
            page.Children.Add(Quiet(d.External ? L.T("If your organisation or a script connects a drive, the app can watch it and tell you what is wrong. It doesn't reconnect or remove it.")
                : L.T("Reconnects by itself and tells you what is wrong when it can't. When this is off, the app only checks the drive when you open it.")).Gap(48, 2, 0, 24));
        }
        else page.Children.Add(Quiet(OnlyOpen).Gap(bottom: 24));

        var row = new StackPanel();
        void Buttons() { row.Children.Clear(); row.Children.Add(Wrap(8, Button(L.T("Back"), () => Go(Page.Drives)), Button(L.T("Check now"), () => _ = CheckOne(s)), d.External ? Button(L.T("Remove from this list"), () => Remove(false)) : Button(L.T("Disconnect drive"), () => Ask(false)))); }
        void Ask(bool openFiles)
        {
            row.Children.Clear();
            row.Children.Add(Text(openFiles ? L.T("Files on this drive are still open. Changes you didn't save will be lost if you go on.") : L.F("Disconnect {0}: from this PC? The files stay on the server.", d.Letter), colour: openFiles ? "Warn" : null).Gap(bottom: 10));
            row.Children.Add(Wrap(8, Button(openFiles ? L.T("Disconnect anyway") : L.T("Disconnect"), () => Remove(openFiles), true), Button(L.T("Keep it"), Buttons)));
        }
        async void Remove(bool force)
        {
            IsEnabled = false;
            bool last = S.Drives.Count(x => x.Host.Equals(d.Host, StringComparison.OrdinalIgnoreCase)) == 1 && S.SavedAccounts.Contains(d.Host, StringComparer.OrdinalIgnoreCase);
            bool gone = await Task.Run(() => { bool g = Watcher.Disconnect(Net, d, force); if (g && last) Net.ForgetAccount(d.Host); return g; });
            IsEnabled = true;
            if (!gone) { Ask(true); return; }
            if (last) S.SavedAccounts.RemoveAll(h => h.Equals(d.Host, StringComparison.OrdinalIgnoreCase));
            S.Drives.Remove(d);
            Store.Save(S);
            W.Sync();
            Go(Page.Drives);
        }
        Buttons();
        page.Children.Add(row);
        return page;
    }

    async Task CheckOne(DriveState s)
    {
        s.Finding = null;
        OnStates();
        await W.CheckAsync(new[] { s }, true);
        OnStates();
    }

    FrameworkElement ProblemCard(DriveState s)
    {
        var f = s.Finding!;
        var d = s.Drive;
        var content = Stack(Text(Doctor.Title(f.Problem), "Heading", "Warn"), Text(Doctor.Why(f, d)).Gap(top: 8), Text(Doctor.Advice(f, d, d.Mode == Mode.Watch), bold: true).Gap(top: 8));
        if (S.Advanced) content.Children.Add(Quiet(Technical(s, f)).Gap(top: 8));
        if (!d.External && Doctor.AsksPassword(f.Problem))
        {
            var user = new Field(L.T("User name"), Net.AccountName(d.Host), fill: "Bg");
            var password = new Field(L.T("Password"), secret: true, fill: "Bg");
            var error = Text("", colour: "Warn").Gap(top: 10);
            error.Visibility = Visibility.Collapsed;
            Button go = null!;
            async void SignIn()
            {
                if (user.Value.Trim().Length == 0 || password.Value.Length == 0) { error.Text = L.T("Type the user name and the password."); error.Visibility = Visibility.Visible; return; }
                go.IsEnabled = false;
                go.Content = L.T("Connecting…");
                string u = user.Value.Trim(), p = password.Value;
                var same = W.States.Where(x => x.Drive.Host.Equals(d.Host, StringComparison.OrdinalIgnoreCase)).ToList();
                var drop = same.Where(x => !x.Drive.External && (x == s || x.Problem != Problem.None && x.Problem != Problem.LetterTaken)).Select(x => x.Drive.Letter).ToList();
                var r = await Task.Run(() => Watcher.Connect(Net, S, d, u, p, drop));
                Store.Save(S);
                go.IsEnabled = true;
                go.Content = L.T("Sign in");
                if (r.Problem == f.Problem) { error.Text = L.T("Still rejected. Check the user name, capitals and Caps Lock."); error.Visibility = Visibility.Visible; }
                W.Take(s, r);
                // The new password probably helps the other drives on this server too.
                if (r.Problem == Problem.None) await W.CheckAsync(same.Where(x => x != s && x.Problem != Problem.None), true);
            }
            go = Button(L.T("Sign in"), SignIn, true);
            password.Enter += SignIn;
            content.Children.Add(Columns(10, (1, user), (1, password), (0, go)).Gap(top: 14));
            content.Children.Add(SafeNote().Gap(top: 8));
            content.Children.Add(error);
        }
        else
        {
            var again = Button(L.T("Try again"), () => _ = CheckOne(s), true);
            again.HorizontalAlignment = HorizontalAlignment.Left;
            content.Children.Add(again.Gap(top: 14));
        }
        return Card(content, "Warn", new(20, 16, 20, 18));
    }

    static string Technical(DriveState s, Finding f)
    {
        var parts = new List<string> { L.T("Technical:") + " " + f.Problem };
        if (f.Code != 0) parts.Add(L.F("Windows error {0}: {1}", unchecked((uint)f.Code) > 0x80000000 ? "0x" + f.Code.ToString("X") : f.Code, WindowsNetwork.Message(f.Code)));
        if (f.Detail.Length > 0) parts.Add(f.Detail);
        if (s.Since is { } since) parts.Add(L.F("since {0}", since.ToLocalTime().ToString("g", L.Culture)));
        if (s.LastOk is { } ok) parts.Add(L.F("last worked {0}", ok.ToLocalTime().ToString("g", L.Culture)));
        return string.Join("  ·  ", parts);
    }

    static FrameworkElement Checks(DriveState s, Finding f)
    {
        var p = Stack(Heading(L.T("Checks")));
        var names = new[] { L.T("This PC has a network connection"), L.T("Server name is found"), L.T("Server answers on port 445 (SMB)"), L.T("Share opens with this account"), L.T("Drive letter is connected") };
        // The letter is looked at first, so with that problem the other steps were not done.
        bool letterOnly = f.Problem == Problem.LetterTaken;
        for (int i = 0; i < names.Length; i++)
        {
            bool failed = i == f.Step, skipped = i > f.Step || letterOnly && i < f.Step;
            var result = Text(failed ? Doctor.Title(f.Problem) : skipped ? L.T("Not checked") : "OK", colour: failed ? "Warn" : skipped ? "Muted" : "Leaf", bold: !skipped);
            p.Children.Add(Columns(12, (1, Text(names[i])), (0, result)).Gap(0, 8, 0, 8));
            p.Children.Add(Line());
        }
        return p;
    }

    FrameworkElement AfterChoice(string group, Mode now, Action<Mode> pick) => !_app.RunsInBackground ? Quiet(OnlyOpen) : Columns(10,
        (1, BigChoice(group, L.T("Keep watching"), L.T("Reconnects by itself and tells you what is wrong when it can't."), now == Mode.Watch, () => pick(Mode.Watch))),
        (1, BigChoice(group, L.T("Set up once"), L.T("Windows remembers the drive. This app doesn't have to run."), now == Mode.Once, () => pick(Mode.Once))));

    string OnlyOpen => S.Setup == Setup.Portable
        ? L.T("The app only checks this while it is open. To keep watching all the time, install the app under Settings.")
        : L.T("The app only checks this while it is open. To keep watching all the time, turn on Run in the background under Settings.");

    /// <summary>Letters that are free, plus the one this drive has. Z first, because low letters are for USB sticks and card readers. A to C are left alone.</summary>
    List<string> FreeLetters(string own = "")
    {
        var taken = S.Drives.Select(d => d.Letter).ToHashSet();
        try { foreach (var l in Environment.GetLogicalDrives()) taken.Add(l[..1]); } catch (IOException) { }
        foreach (var d in Existing()) taken.Add(d.Letter);
        taken.Remove(own);
        return "ZYXWVUTSRQPONMLKJIHGFED".Select(c => c.ToString()).Where(l => !taken.Contains(l)).ToList();
    }

    // ---- Find shares ----

    sealed class Device
    {
        public string Host = "", Note = "", User = "", Password = "";
        /// <summary>Other names this PC uses for the same device.</summary>
        public List<string> Also = new();
        public List<string>? Shares;
        public Finding? Trouble;
        public readonly StackPanel Panel = new();
    }

    readonly List<Device> _devices = new();
    CancellationTokenSource? _scan;
    string _range = "", _typed = "";
    bool _scanned, _hidden;
    /// <summary>How far the scan is, from 0 to 1.</summary>
    double? _scanPart;

    /// <summary>Servers this PC already uses, by address. Drives that work come first.</summary>
    internal Task<ILookup<string, string>> KnownServers()
    {
        var hosts = W.States.OrderBy(s => s.Problem == Problem.None ? 0 : 1).Select(s => s.Drive.Host).Concat(Others().Select(d => d.Host)).Concat(S.SavedAccounts)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var net = Net;
        return Task.Run(async () =>
        {
            var found = await Task.WhenAll(hosts.Select(h => Task.Run(() => net.Resolve(h).Select(ip => (Ip: ip.ToString(), Host: h)).ToList())));
            return found.SelectMany(x => x).ToLookup(x => x.Ip, x => x.Host);
        });
    }

    FrameworkElement FindPage()
    {
        if (_range.Length == 0) _range = OwnRange();
        var list = new StackPanel();
        var hint = Quiet(_scanned ? "" : L.T("A scan looks for devices on your own network that share files. On a company network, ask the administrator first: security software can notice it.")).Gap(top: 14);
        var error = Text("", colour: "Warn").Gap(top: 10);
        error.Visibility = Visibility.Collapsed;
        var typed = new Field(L.T(@"or type the address, like \\server\share"), _typed);
        typed.Edited += () => { _typed = typed.Value; error.Visibility = Visibility.Collapsed; };
        Button scan = null!;
        void Say(string t) { hint.Text = t; hint.Visibility = t.Length == 0 ? Visibility.Collapsed : Visibility.Visible; }
        Say(hint.Text);

        void Add(Device v) { _devices.Add(v); list.Children.Add(Card(v.Panel).Gap(bottom: 10)); }

        Field? range = null;
        async void Scan()
        {
            if (_scan != null) { _scan.Cancel(); return; }
            if (Scanner.Addresses(_range).Count == 0)
            {
                error.Text = _range.Length == 0 ? L.T("This PC has no network connection, so none of your shares can be reached.") : L.T("Type a range like 192.168.1.0/24. The number at the end can be 22 to 30.");
                error.Visibility = Visibility.Visible;
                return;
            }
            error.Visibility = Visibility.Collapsed;
            _range = Scanner.Network(_range);
            if (range != null) range.Value = _range;
            var stop = _scan = new CancellationTokenSource();
            scan.Content = L.T("Stop");
            _devices.Clear(); list.Children.Clear();
            _scanned = true;
            Say("");
            void Bar(double? p) { _scanPart = p; ShowProgress(); }
            Bar(0);
            var known = KnownServers();
            try
            {
                await Scanner.RunAsync(_range, p => Dispatcher.BeginInvoke(() => { if (_scan == stop) Bar(p); }),
                    (name, ip) => Dispatcher.BeginInvoke(async () =>
                    {
                        var also = (await known)[ip.ToString()].ToList();
                        var host = Scanner.BestName(name, also);
                        if (stop.IsCancellationRequested || _devices.Any(x => x.Host.Equals(host, StringComparison.OrdinalIgnoreCase))) return;
                        var v = new Device { Host = host, Note = ip.ToString(), Also = also };
                        Add(v);
                        LoadShares(v);
                    }), stop.Token);
                await known.WaitAsync(stop.Token); // the last devices are only shown after this
            }
            catch (OperationCanceledException) { }
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            _scan = null;
            Bar(null);
            scan.Content = L.T("Scan again");
            Say(_devices.Count == 0 ? L.T("No devices found that share files. If you know the address, type it above.") : "");
        }

        async void Open()
        {
            if (!Address.TryParse(typed.Value, out var host, out var share))
            {
                error.Text = L.T(@"Type an address like \\server\share, or only the name of the server.");
                error.Visibility = Visibility.Visible;
                return;
            }
            var also = new List<string>();
            if (System.Net.IPAddress.TryParse(host, out var ip))
            {
                int visit = _visit;
                also = (await KnownServers())[ip.ToString()].ToList();
                if (visit != _visit) return;
                host = Scanner.BestName(host, also);
            }
            if (share.Length > 0) Fill(host, share, null);
            else if (_devices.All(v => !v.Host.Equals(host, StringComparison.OrdinalIgnoreCase)))
            {
                Say("");
                var v = new Device { Host = host, Note = ip?.ToString() ?? "", Also = also };
                Add(v);
                LoadShares(v);
            }
        }

        scan = Button(_scanned ? L.T("Scan again") : L.T("Scan my network"), Scan, true);
        typed.Enter += Open;
        foreach (var v in _devices) { if (v.Panel.Parent is Border b) b.Child = null; list.Children.Add(Card(v.Panel).Gap(bottom: 10)); }
        FrameworkElement? extra = null;
        if (S.Advanced)
        {
            range = new Field(L.T("Scan range"), _range) { Width = 200 };
            range.Edited += () => _range = range.Value.Trim();
            extra = Wrap(12, Quiet(L.T("Scan range")), range, Switch(L.T("Also show hidden shares (ending in $)"), _hidden, v => { _hidden = v; foreach (var x in _devices.Where(x => x.Shares != null)) LoadShares(x); })).Gap(top: 10);
            foreach (FrameworkElement c in ((WrapPanel)extra).Children) c.VerticalAlignment = VerticalAlignment.Center;
        }
        return Stack(Title2(L.T("Find shares"), L.T("A share is a folder on another computer or NAS that you can open from this PC.")),
            Columns(10, (0, scan), (1, typed), (0, Button(L.T("Open"), Open))), extra, error, hint, new Border { Height = 16 }, Busy(), list);
    }

    internal Func<string> OwnRange { get; set; } = Scanner.OwnRange;

    async void LoadShares(Device v)
    {
        v.Shares = null; v.Trouble = null;
        v.Panel.Children.Clear();
        v.Panel.Children.Add(DeviceTitle(v));
        v.Panel.Children.Add(Quiet(L.T("Asking for the shares…")).Gap(top: 6));
        bool hidden = _hidden && S.Advanced;
        var names = new List<string>();
        v.Trouble = await Task.Run(() =>
        {
            if (Doctor.Reach(v.Host, Net) is { } unreachable) return unreachable;
            if (v.Password.Length > 0 && Net.SignIn(v.Host, v.User, v.Password) is var r and not 0) return Doctor.FromCode(r);
            int code = Net.ListShares(v.Host, hidden, names);
            if (code == 0) return null;
            var f = Doctor.FromCode(code);
            return v.Password.Length == 0 && f.Problem is (Problem.NoPermission or Problem.WrongPassword) ? f with { Problem = Problem.SignInNeeded } : f;
        });
        if (v.Trouble is null) v.Shares = names;
        Fill(v);
    }

    FrameworkElement DeviceTitle(Device v)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        // Names in pink, addresses in white. Without a name the address is all there is, so then simple mode shows it too.
        p.Children.Add(Text(v.Host, "Heading", System.Net.IPAddress.TryParse(v.Host, out _) ? "Text" : "Accent", size: 17));
        if (S.Advanced && v.Note.Length > 0 && v.Note != v.Host) { var ip = Text(v.Note).Gap(left: 12); ip.VerticalAlignment = VerticalAlignment.Center; p.Children.Add(ip); }
        return p;
    }

    void Fill(Device v)
    {
        var p = v.Panel;
        p.Children.Clear();
        p.Children.Add(DeviceTitle(v));
        if (v.Shares is { } shares)
        {
            if (shares.Count == 0) p.Children.Add(Quiet(L.T("This device shares no folders.")).Gap(top: 6));
            var others = Others();
            p.Children.Add(Wrap(8, shares.Select(name =>
            {
                var has = S.Drives.Concat(others).FirstOrDefault(d => v.Also.Append(v.Host).Any(h => d.Path.Equals(Address.Join(h, name), StringComparison.OrdinalIgnoreCase)));
                var b = new Button { Style = (Style)FindResource("Row"), Padding = new(14, 11, 14, 11), IsEnabled = has is null, Content = Text(has is null ? name : $"{name} ({has.Letter}:)") }.Colour(BackgroundProperty, "Bg");
                AutomationProperties.SetName(b, name);
                b.Click += (_, _) => Fill(v.Host, name, v);
                return (UIElement)b;
            }).ToArray()).Gap(0, 10, -8, -8));
            return;
        }
        var f = v.Trouble!;
        var about = new Drive { Path = Address.Join(v.Host, "x") };
        if (Doctor.AsksPassword(f.Problem))
        {
            bool guest = f.Problem == Problem.GuestBlocked;
            if (guest) p.Children.Add(Text(Doctor.Title(f.Problem), colour: "Warn", bold: true).Gap(top: 6));
            p.Children.Add(Quiet(guest ? Doctor.Why(f, about) + " " + Doctor.Advice(f, about, false) : v.Password.Length > 0 ? L.T("Still rejected. Check the user name, capitals and Caps Lock.") : L.T("Sign in to see which shares you can use.")).Gap(0, 6, 0, 10));
            var user = new Field(L.T("User name"), v.User, fill: "Bg");
            var password = new Field(L.T("Password"), secret: true, fill: "Bg");
            void Go2() { if (user.Value.Trim().Length == 0 || password.Value.Length == 0) return; v.User = user.Value.Trim(); v.Password = password.Value; LoadShares(v); }
            password.Enter += Go2;
            p.Children.Add(Columns(10, (1, user), (1, password), (0, Button(L.T("Show shares"), Go2))));
            p.Children.Add(SafeNote().Gap(top: 8));
            return;
        }
        p.Children.Add(Text(Doctor.Title(f.Problem), colour: "Warn", bold: true).Gap(top: 6));
        p.Children.Add(Quiet(Doctor.Why(f, about) + " " + Doctor.Advice(f, about, false)));
        if (S.Advanced && f.Code != 0) p.Children.Add(Quiet(L.F("Windows error {0}: {1}", f.Code, WindowsNetwork.Message(f.Code))));
    }

    // ---- Connect a share ----

    Drive _new = new();
    string _user = "", _password = "";
    bool _other;
    Finding? _failed;

    void Fill(string host, string share, Device? from)
    {
        _new = new Drive { Path = Address.Join(host, share), Name = Store.CleanName("", share), Letter = FreeLetters().FirstOrDefault() ?? "" };
        _user = from?.User ?? ""; _password = from?.Password ?? "";
        _other = _password.Length > 0;
        _failed = null;
        Go(Page.Connect);
    }

    FrameworkElement ConnectPage()
    {
        var d = _new;
        var page = Stack(Title2(L.T("Connect a share"), d.Path));
        if (d.Letter.Length == 0) { page.Children.Add(Text(L.T("All drive letters are in use. Disconnect a drive first."), colour: "Warn")); return page; }

        if (S.Drives.Concat(Others()).FirstOrDefault(x => x.Path.Equals(d.Path, StringComparison.OrdinalIgnoreCase)) is { } already)
            page.Children.Add(Text(L.F("This share is already connected as {0}:.", already.Letter), colour: "Warn").Gap(bottom: 16));
        var name = new Field(L.T("Name"), d.Name, max: 60);
        name.Edited += () => d.Name = name.Value;
        page.Children.Add(Heading(L.T("Name")));
        page.Children.Add(name);
        page.Children.Add(Quiet(L.T("This is how the drive is called in Explorer.")).Gap(0, 6, 0, 20));

        Button go = null!;
        {
            var free = FreeLetters();
            page.Children.Add(Heading(L.T("Drive letter")));
            page.Children.Add(Wrap(6, "DEFGHIJKLMNOPQRSTUVWXYZ".Select(c =>
            {
                var l = c.ToString();
                var r = Choice("Letter", l + ":", l == d.Letter, () => { d.Letter = l; go.Content = L.F("Connect as {0}:", l); });
                r.Width = 46; r.Height = 44; r.Padding = new(0); r.HorizontalContentAlignment = HorizontalAlignment.Center;
                r.IsEnabled = free.Contains(l);
                return (UIElement)r;
            }).ToArray()));
            page.Children.Add(new Border { Height = 20 });
        }

        page.Children.Add(Heading(L.T("Sign in")));
        bool known = S.Drives.Any(x => x.Host.Equals(d.Host, StringComparison.OrdinalIgnoreCase) && W.Find(x.Letter)?.Problem == Problem.None) && !_other;
        var user = new Field(L.T("User name"), _user);
        var password = new Field(L.T("Password"), _password, true);
        user.Edited += () => _user = user.Value;
        password.Edited += () => _password = password.Value;
        password.Enter += Connect;
        var account = Stack(Columns(10, (1, user), (1, password)), SafeNote().Gap(top: 6)).Gap(top: 10);
        account.Visibility = _other ? Visibility.Visible : Visibility.Collapsed;
        if (known) page.Children.Add(Quiet(L.F("Uses the account you already have on {0}. Windows allows only one account per server at a time.", d.Host)));
        else
            page.Children.Add(Stack(Wrap(10,
                Choice("Account", L.T("My Windows account"), !_other, () => { _other = false; account.Visibility = Visibility.Collapsed; }),
                Choice("Account", L.T("Another account"), _other, () => { _other = true; account.Visibility = Visibility.Visible; user.Focus2(); })), account));

        page.Children.Add(Heading(L.T("After connecting")).Gap(0, 22, 0, 8));
        page.Children.Add(AfterChoice("After", d.Mode, m => d.Mode = m));

        if (_failed is { } bad)
        {
            var words = Stack(Text(Doctor.Title(bad.Problem), "Heading", "Warn", size: 16), Text(Doctor.Why(bad, d)).Gap(top: 6), Text(Doctor.AsksPassword(bad.Problem) && bad.Problem != Problem.GuestBlocked ? L.T("Fill in the user name and password above.") : Doctor.Advice(bad, d, false), bold: true).Gap(top: 6));
            if (S.Advanced && bad.Code != 0) words.Children.Add(Quiet(L.F("Windows error {0}: {1}", bad.Code, WindowsNetwork.Message(bad.Code))).Gap(top: 6));
            page.Children.Add(Card(words, "Warn").Gap(top: 20));
        }

        async void Connect()
        {
            d.Name = Store.CleanName(d.Name, d.Path);
            bool other = _other && !known;
            if (other && (_user.Trim().Length == 0 || _password.Length == 0)) { _failed = new(Problem.SignInNeeded); Go(Page.Connect); return; }
            page.IsEnabled = false;
            go.Content = L.T("Connecting…");
            int visit = _visit;
            string? u = other ? _user.Trim() : null, p = other ? _password : null;
            var f = await Task.Run(() => Watcher.Connect(Net, S, d, u, p, Array.Empty<string>()));
            page.IsEnabled = true;
            if (f.Problem == Problem.None)
            {
                _password = "";
                S.Drives.Add(d);
                Store.Save(S);
                W.Sync();
                W.Take(W.Find(d.Letter)!, f);
                if (visit == _visit) Go(Page.Drives);
                return;
            }
            if (visit != _visit) return;
            _failed = f;
            if (Doctor.AsksPassword(f.Problem)) _other = true;
            Go(Page.Connect);
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            _scroll.ScrollToEnd();
        }
        go = Button(L.F("Connect as {0}:", d.Letter), Connect, true);
        page.Children.Add(Columns(10, (1, go), (0, Button(L.T("Back"), () => Go(Page.Find)))).Gap(top: 24));
        return page;
    }

    // ---- Import and export ----

    List<Drive> _incoming = new();

    void OnExport()
    {
        var ask = new SaveFileDialog { FileName = "My shares.rwshares", Filter = "Share Manager|*.rwshares", Title = L.T("Export") };
        if (ask.ShowDialog(this) != true) return;
        try
        {
            Transfer.Export(ask.FileName, S.Drives);
            Tell(L.T("Export finished"), L.T("The file holds the names, letters and addresses of your drives. It holds no user names or passwords."));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Tell(L.T("Export failed"), e.Message); }
    }

    void OnImport()
    {
        var ask = new OpenFileDialog { Filter = "Share Manager|*.rwshares|*.*|*.*", Title = L.T("Import") };
        if (ask.ShowDialog(this) == true) Import(ask.FileName);
    }

    public void Import(string file)
    {
        if (Transfer.Import(file) is not { Count: > 0 } list) { Tell(L.T("Import failed"), L.T("This file holds no shares from Share Manager.")); return; }
        _incoming = list;
        Go(Page.Import);
    }

    void Tell(string title, string text)
    {
        var ok = Button("OK", () => Go(Page.Drives), true);
        ok.HorizontalAlignment = HorizontalAlignment.Left;
        ok.MinWidth = 120;
        _page = Page.Import;
        Show(Stack(Title2(title, ""), Text(text).Gap(bottom: 20), ok));
    }

    FrameworkElement ImportPage()
    {
        var free = FreeLetters();
        var chosen = new HashSet<Drive>();
        var rows = new StackPanel();
        foreach (var d in _incoming)
        {
            bool have = S.Drives.Any(x => x.Path.Equals(d.Path, StringComparison.OrdinalIgnoreCase));
            var wanted = d.Letter;
            if (!have)
            {
                // Keep the letter from the file when it is free on this PC.
                if (!free.Remove(d.Letter)) { d.Letter = free.FirstOrDefault(l => _incoming.All(x => x.Letter != l)) ?? free.FirstOrDefault() ?? ""; free.Remove(d.Letter); }
                if (d.Letter.Length > 0) chosen.Add(d);
            }
            var tick = Switch($"{d.Letter}:  {d.Name}", !have && d.Letter.Length > 0, on => { if (on) chosen.Add(d); else chosen.Remove(d); });
            tick.IsEnabled = !have && d.Letter.Length > 0;
            var note = have ? L.T("already in your list") : d.Letter.Length == 0 ? L.T("no free drive letter") : wanted != d.Letter ? L.F("{0}: is in use here", wanted) : "";
            rows.Children.Add(Card(Columns(12, (1, tick), (1, Quiet(d.Path)), (0, Quiet(note)))).Gap(bottom: 8));
        }
        var go = Button(L.T("Connect these drives"), async () =>
        {
            var add = _incoming.Where(chosen.Contains).ToList();
            S.Drives.AddRange(add);
            Store.Save(S);
            W.Sync();
            Go(Page.Drives);
            // One server at a time; when it wants a password, the other drives on it wait for that too.
            await Task.WhenAll(add.GroupBy(d => d.Host.ToLowerInvariant()).Select(async g =>
            {
                Finding? stop = null;
                foreach (var d in g)
                {
                    var f = stop ?? await Task.Run(() => Watcher.Connect(Net, S, d, null, null, Array.Empty<string>()));
                    if (Doctor.IsSignIn(f.Problem)) stop = f;
                    if (W.Find(d.Letter) is { } s && s.Drive == d) W.Take(s, f);
                }
            }));
        }, true);
        return Stack(Title2(L.T("Import"), L.T("Choose which drives to connect. Only go on when you know these servers and trust the person who gave you the file.")), rows,
            Wrap(8, go, Button(L.T("Back"), () => Go(Page.Drives))).Gap(0, 12, -8, -8));
    }

    // ---- Settings ----

    FrameworkElement SettingsPage()
    {
        FrameworkElement Part(string title, params UIElement?[] items) => Stack(new UIElement?[] { Heading(title) }.Concat(items).Append(Line().Gap(0, 20, 0, 18)).ToArray());
        var page = Stack(Title2(L.T("Settings"), L.T("Changes are saved right away.")),
            Part(L.T("Language"), LanguageList(Page.Settings)),
            Part(L.T("Simple or advanced"), ModeChoice(() => Dispatcher.BeginInvoke(() => { double at = _scroll.VerticalOffset; Go(Page.Settings); _scroll.ScrollToVerticalOffset(at); }))));

        void Again() => Dispatcher.BeginInvoke(() => { double at = _scroll.VerticalOffset; Go(Page.Settings); _scroll.ScrollToVerticalOffset(at); });
        if (S.Setup == Setup.Portable)
        {
            var install = Button(L.T("Install on this PC"), () => Go(Page.Setup));
            install.HorizontalAlignment = HorizontalAlignment.Left;
            page.Children.Add(Part(L.T("Portable"), Quiet(L.T("The app only runs while this window is open. Install it to watch your drives in the background.")).Gap(bottom: 10), install));
        }
        var watch = new List<UIElement?>();
        if (S.Setup != Setup.Portable)
        {
            var auto = Switch(L.T("Start with Windows"), _app.StartsWithWindows, v => _app.StartsWithWindows = v);
            auto.IsEnabled = S.Background;
            watch.AddRange(new UIElement[]
            {
                Switch(L.T("Run in the background"), S.Background, v =>
                {
                    S.Background = v;
                    if (!v) _app.StartsWithWindows = false; // nothing to start for
                    Store.Save(S);
                    _app.ShowTray();
                    Again();
                }),
                Quiet(L.T("The app stays next to the clock when you close the window, and keeps watching your drives.")).Gap(48, 2, 0, 12),
                auto,
                Quiet(L.T("Needed to watch your drives after a restart.")).Gap(48, 2, 0, 12),
            });
        }
        watch.AddRange(new UIElement[]
        {
            Switch(L.T("Reconnect by itself"), S.Reconnect, v => { S.Reconnect = v; Store.Save(S); }),
            Quiet(L.T("After sleep, a VPN connection or a restart of the server.")).Gap(48, 2, 0, 0),
        });
        if (S.Advanced)
        {
            watch.Add(Columns(24,
                (1, Stack(Quiet(L.T("Check every")).Gap(0, 16, 0, 6), List(L.T("Check every"), new[] { (30, L.T("30 seconds")), (60, L.T("1 minute")), (300, L.T("5 minutes")) }, S.CheckSeconds, v => { S.CheckSeconds = v; Store.Save(S); }))),
                (1, Stack(Quiet(L.T("Tell me when a server is away for")).Gap(0, 16, 0, 6), List(L.T("Tell me when a server is away for"), new[] { (1, L.T("1 minute")), (5, L.T("5 minutes")), (15, L.T("15 minutes")) }, S.NotifyMinutes, v => { S.NotifyMinutes = v; Store.Save(S); })))));
            watch.Add(Quiet(L.T("Problems that need you, like a rejected password, are always told right away.")).Gap(top: 8));
        }
        page.Children.Add(Part(L.T("Watching"), watch.ToArray()));
        if (S.Advanced)
        {
            var log = Button(L.T("Open the log"), () => { if (File.Exists(Store.LogFile)) Start("notepad.exe", $"\"{Store.LogFile}\""); });
            log.HorizontalAlignment = HorizontalAlignment.Left;
            log.IsEnabled = File.Exists(Store.LogFile);
            page.Children.Add(Part(L.T("Log"), Quiet(L.T("Each time a drive stops or starts working, with the reason.")).Gap(bottom: 10), log));
        }
        page.Children.Add(Part(L.T("About"),
            Text($"Roos Works Share Manager {App.Version} beta"),
            Quiet(L.T("© 2026 Roos Works. Free software under the GNU GPL version 3, without any warranty.")).Gap(bottom: 12),
            Wrap(8, Button(L.T("Report a problem"), () => Go(Page.Report)), Button(L.T("Open the GitHub page"), () => Start(Updater.HomePage, "")))));
        page.Children.Add(Heading(L.T("Usage reporting")));
        foreach (var t in UsageReporting.Paragraphs) page.Children.Add(Quiet(t).Gap(bottom: 8));
        return page;
    }

    // ---- Updates ----

    bool _checking;
    /// <summary>What the last check for updates found, until the user goes to another page.</summary>
    (string Text, bool Wrong) _checked = ("", false);

    /// <summary>At the bottom of the menu, above the traces: look for a newer version, or install it when there is one.</summary>
    void ShowUpdate()
    {
        _update.Children.Clear();
        var (says, wrong) = _app.UpdateProblem.Length > 0 ? (_app.UpdateProblem, true) : _app.Update is null ? _checked : ("", false);
        // Above the button, so the button stays where it is.
        if (says.Length > 0) _update.Children.Add(Text(says, "Quiet", wrong ? "Warn" : null).Gap(4, 0, 4, 10));
        if (_app.Update is { } u)
        {
            var b = Button(_app.Updating ? L.T("Downloading…") : L.F("Update to {0}", u.Version.ToString(3)), async () => await _app.InstallUpdateAsync(), true);
            b.IsEnabled = !_app.Updating;
            b.ToolTip = u.Notes.Count > 0 ? string.Join("\n", u.Notes) : null;
            _update.Children.Add(b);
            return;
        }
        var check = Button(_checking ? L.T("Checking…") : L.T("Check for updates"), CheckForUpdate);
        check.IsEnabled = !_checking;
        _update.Children.Add(check);
    }

    async void CheckForUpdate()
    {
        (_checking, _checked) = (true, ("", false));
        ShowUpdate();
        var problem = await _app.CheckForUpdateAsync();
        (_checking, _checked) = (false, problem is null ? (L.T("You have the newest version."), false) : (problem, true));
        ShowUpdate();
    }

    // ---- Report a problem ----

    FrameworkElement ReportPage()
    {
        const int max = 4000;
        var text = new Field(L.T("What went wrong? What did you expect?"), _report, max: max, height: 220);
        var count = Quiet("");
        var answer = Text("").Gap(bottom: 16);
        answer.Visibility = Visibility.Collapsed;
        Button send = null!;
        void Edited() { _report = text.Value; count.Text = $"{text.Value.Length} / {max}"; if (send != null) send.IsEnabled = _report.Trim().Length > 0; }
        send = Button(L.T("Send"), async () =>
        {
            int visit = _visit;
            send.IsEnabled = text.IsEnabled = false; // one report is never sent twice
            var result = await UsageReporting.SendBugReportAsync(_report.Trim());
            if (result == SendResult.Sent) _report = "";
            if (visit != _visit) return;
            text.IsEnabled = true;
            if (result == SendResult.Sent) text.Value = "";
            Edited();
            answer.Visibility = Visibility.Visible;
            answer.Text = result switch
            {
                SendResult.Sent => L.T("Sent. Thank you!"),
                SendResult.TooMany => L.T("That was a lot of reports. Your text is still here; try again later."),
                _ => L.T("Sending didn't work. Your text is still here; try again later."),
            };
            answer.Colour(TextBlock.ForegroundProperty, result == SendResult.Sent ? "Leaf" : "Warn");
        }, true);
        send.MinWidth = 140;
        text.Edited += Edited;
        Edited();
        return Stack(Title2(L.T("Report a problem"), L.T("Your report goes to Roos Works, the maker of this app.")),
            text, count.Gap(0, 6, 0, 16),
            Quiet(L.F("This is sent along: {0}", $"{UsageReporting.AppName} {UsageReporting.Version}, {UsageReporting.Os}")).Gap(bottom: 6),
            Quiet(L.T("Don't put passwords or customer data in your report. We keep reports. We can't reply, unless you add your email address yourself.")).Gap(bottom: 20),
            answer, Wrap(8, send, Button(L.T("Back"), () => Go(Page.Settings))));
    }

    // ---- Guide ----

    /// <summary>Stands out in the guide, because this is what people want to be sure of.</summary>
    static FrameworkElement SafeCard()
    {
        var padlock = new System.Windows.Shapes.Path { Data = Geometry.Parse("M6,11 V6 L9,3 H15 L18,6 V11 M4,11 H20 V19 L18,21 H6 L4,19 Z M12,15 V17"), Width = 24, Height = 24, StrokeThickness = 1.8, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, VerticalAlignment = VerticalAlignment.Top, Margin = new(0, 1, 6, 0) }.Colour(System.Windows.Shapes.Shape.StrokeProperty, "Accent");
        return Card(Columns(10, (0, padlock), (1, Stack(Text(L.T("This app does not save your user names or passwords"), "Heading"),
            Text(L.T("Windows keeps them in its own safe place, Credential Manager. They are not in the settings, the log or an export of this app.")).Gap(top: 6)))), "Accent").Gap(0, 12, 0, 6);
    }

    FrameworkElement GuidePage()
    {
        const string Safe = "*safe*"; // the place of the card in the list below
        var topics = new List<(string Title, string[] Text)>
        {
            (L.T("What this app does"), new[] {
                L.T("Companies and homes often keep files on a server or NAS. A folder that is made available there is called a share. This app gives such a share its own drive letter and name, so you find it in Explorer like any other disk."),
                L.T("It can also keep an eye on your drives. If one stops working, it looks for the cause and tells you what you can do.") }),
            (L.T("Signing in and passwords"), new[] {
                Safe,
                L.T("To see them, open Credential Manager from the Start menu and choose Windows Credentials. When you disconnect the last drive of a server, the app removes the account it saved there."),
                L.T("My Windows account uses the name and password you use for this PC. Choose Another account when the server has its own."),
                L.T("Windows allows only one account per server at a time."),
                L.T("Windows sees a name and an IP address of the same server as two servers. That is why Find shares shows a server under the name you already use for it.") }),
            (L.T("Add a drive"), new[] {
                L.T("1. Go to Find shares and press Scan my network. Or type the address you were given."),
                L.T("2. Click the share you want. If the device asks for it, sign in first."),
                L.T("3. Give it a name and press Connect. The drive is now in Explorer.") }),
            (L.T("Installed or portable"), new[] {
                L.T("Installed: the app can stay next to the clock and start with Windows, so it can watch your drives all the time. Both can be turned off under Settings."),
                L.T("Portable: nothing is installed and the app never stays in the background. It checks your drives while its window is open. You can install it later under Settings.") }),
            (L.T("Keep watching or set up once"), new[] {
                L.T("Keep watching: the app stays next to the clock, checks the drive regularly and connects it again after sleep or a network problem."),
                L.T("Set up once: Windows remembers the drive. You can close the app; it only looks at the drive when you open it."),
                L.T("You can change this later: click the drive under My drives and use the switch Monitor this drive.") }),
            (L.T("When something is wrong"), new[] {
                L.T("Click the drive with the yellow mark. You see what is wrong, why, and what helps. If you are watching the drive you also get a message."),
                L.T("The app checks step by step: does this PC have a network, is the server known, does it answer, may you open the share, and is the drive letter free."),
                L.T("After a rejected password the app stops trying until you type a new one. Otherwise your account could get locked."),
                L.T("It recognises:") + " " + string.Join("; ", Enum.GetValues<Problem>().Where(p => p is not (Problem.None or Problem.Unknown)).Select(Doctor.Title)) + "." }),
            (L.T("Import and export"), new[] {
                L.T("Export saves your list of drives in a file, for a new PC or a colleague. Import reads such a file and lets you choose which drives to connect."),
                L.T("The file holds no user names or passwords, so you may have to sign in again. Only import files from people you trust.") }),
            (L.T("The icon next to the clock"), new[] {
                L.T("If the app is installed and runs in the background, it stays there when you close the window, as long as it watches a drive. A yellow dot means a drive isn't working. Right-click the icon to check all drives or to stop the app.") }),
            (L.T("Simple and advanced"), new[] {
                L.T("Simple shows only what you need. Advanced adds IP addresses, scan range, hidden shares, the result of each check, Windows error numbers and a log. Switch under Settings; your drives stay the same.") }),
            (L.T("Updates and problems"), new[] {
                L.T("The app looks on GitHub for a new version when it starts and then every 24 hours. It only updates when you press the update button at the bottom of the menu. Your drives and settings stay."),
                L.T("This is a beta, so something may still go wrong. Tell us with Report a problem under Settings. Nothing is sent until you press Send.") }),
        };
        if (S.Advanced) topics.Add((L.T("For administrators"), new[] {
            L.T("The scan only tries TCP port 445 in the range you choose, 22 to 30 bits, and then asks each device for its list of shares. It never tries passwords."),
            L.T("Drives are connected with the same Windows function as net use, permanently and for this user only. The settings are in %APPDATA%\\Roos Works Share Manager."),
            L.T("The app never turns on SMB 1 or guest access and never turns off SMB signing. It explains the problem instead.") }));
        topics.Add((L.T("Removing the app"), new[] {
            L.T("Installed: open Settings in Windows, choose Apps and then Installed apps, and uninstall Roos Works Share Manager. That also deletes its settings."),
            L.T("Portable: close the app and delete the file. The settings are in %APPDATA%\\Roos Works Share Manager; you can delete that folder too."),
            L.T("Drives you connected stay in Windows until you disconnect them.") }));

        var body = new StackPanel();
        var jump = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new(-4, -4, -4, 4) };
        for (int i = 0; i < topics.Count; i++)
        {
            var title = $"{i + 1}. {topics[i].Title}";
            var head = Text(title, "Heading", "Accent", size: 20).Gap(0, 30, 0, 2);
            body.Children.Add(head);
            foreach (var t in topics[i].Text) body.Children.Add(t == Safe ? SafeCard() : Text(t).Gap(top: 8));
            var tile = new Button { Style = (Style)FindResource("Row"), Padding = new(14, 11, 14, 11), Margin = new(4), MinHeight = 46, Content = Text(title, bold: true) };
            AutomationProperties.SetName(tile, title);
            tile.Click += (_, _) => _scroll.ScrollToVerticalOffset(head.TransformToAncestor((Visual)_scroll.Content).Transform(default).Y - 8);
            jump.Children.Add(tile);
        }
        body.Children.Add(new Border { Height = 56 }); // so the button never covers the last lines
        return Stack(Title2(L.T("Guide"), L.T("What the app does and how to use it.")), jump, body);
    }

    static void Start(string program, string argument)
    {
        try { Process.Start(new ProcessStartInfo(program, argument) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { }
    }

    // ---- For the pictures of --render ----

    internal void ShowConnect(string host, string share, bool other, Finding? failed) { Fill(host, share, null); _other = other; _failed = failed; Go(Page.Connect); }
    internal async Task ShowDevicesAsync(params (string Host, string Ip)[] devices)
    {
        _devices.Clear();
        _scanned = true;
        foreach (var (host, ip) in devices) { var v = new Device { Host = host, Note = ip }; _devices.Add(v); LoadShares(v); }
        await Task.Delay(400);
        Go(Page.Find);
    }
    internal void ChoosePortable() { RadioButton? Last(DependencyObject o) { RadioButton? r = null; for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); r = c is RadioButton b ? b : Last(c) ?? r; } return r; } Last(_scroll)!.IsChecked = true; }
    internal void ShowScan(double? part) { _scanPart = part; ShowProgress(); }
    internal void ShowImport(List<Drive> list) { _incoming = list; Go(Page.Import); }
    internal void ShowChecked(string text, bool wrong) { _checked = (text, wrong); ShowUpdate(); }
    internal void ScrollTo(double part) => _scroll.ScrollToVerticalOffset(Overflow * part);
    internal double Overflow => _scroll.ExtentHeight - _scroll.ViewportHeight;
    internal FrameworkElement Body => (FrameworkElement)_scroll.Content;
    internal void SwitchLanguage(string code) { L.Set(code); Build(); }
}
