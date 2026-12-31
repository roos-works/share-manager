using System.Net.NetworkInformation;
using System.Security.Principal;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ShareManager;

/// <summary>Starts the app and connects the parts: settings, watcher, window and tray icon.</summary>
public partial class App : Application
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "Roos Works Share Manager";
    Mutex? _single;
    MainWindow? _main;
    Tray? _tray;
    DispatcherTimer? _clock;
    DateTime _next;

    public Settings Settings { get; internal set; } = new();
    public INetwork Network { get; internal set; } = new WindowsNetwork();
    public Watcher Watcher { get; internal set; } = null!;
    public bool IsExiting { get; internal set; }
    public static string Version { get; } = typeof(App).Assembly.GetName().Version!.ToString(3);
    /// <summary>Drives connected as administrator do not show up in the normal Explorer.</summary>
    public static bool IsElevated { get; } = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Length == 2 && e.Args[0] is "--selftest" or "--render" or "--check" or "--live")
        {
            _ = TestAsync(e.Args[0], e.Args[1]);
            return;
        }

        if (e.Args.Length == 3 && e.Args[0] == Updater.ApplyArgument && int.TryParse(e.Args[2], out int oldProcess))
        {
            L.Set(Store.Load().Language);
            Updater.Apply(e.Args[1], oldProcess);
            Shutdown();
            return;
        }
        if (Store.TestServer is { } server)
        {
            Updater.BaseUrl = server + "updates/";
            RoosWorksReporting.Address = server;
        }

        // Only one copy at a time: a second start brings the first window to the front.
        var id = "RoosWorksShareManager" + (Store.IsTestRun ? ".Test." + Path.GetFileName(Store.Folder) : "");
        var show = new EventWaitHandle(false, EventResetMode.AutoReset, id + ".Show");
        _single = new Mutex(true, id, out bool first);
        if (!first) { show.Set(); Shutdown(); return; }
        ThreadPool.RegisterWaitForSingleObject(show, (_, _) => Dispatcher.BeginInvoke(() => ShowMain(null)), null, -1, false);

        Settings = Store.Load();
        L.Set(Settings.Language);
        Theme.Start();
        if (StartsWithWindows) StartsWithWindows = true; // the exe may have been moved
        Watcher = new Watcher(Network, Settings, () => DateTime.UtcNow);
        _tray = new Tray(this);
        Watcher.Changed += _tray.Refresh;

        bool quiet = e.Args.Contains("--tray") && Settings.Welcomed;
        if (!quiet) { ShowMain(null); CheckAll(); }
        // After signing in to Windows the network needs a moment.
        _next = DateTime.UtcNow.AddSeconds(quiet ? 10 : Settings.CheckSeconds);
        _online = DateTime.UtcNow.AddSeconds(quiet ? 60 : 0);
        Updater.CleanUp();
        _clock = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) => OnClock(), Dispatcher);
        NetworkChange.NetworkAddressChanged += (_, _) => Dispatcher.BeginInvoke(() => Soon(5));
        SystemEvents.PowerModeChanged += (_, p) => { if (p.Mode == PowerModes.Resume) Dispatcher.BeginInvoke(() => Soon(8)); };
        SessionEnding += (_, _) => IsExiting = true;
    }

    async Task TestAsync(string kind, string target)
    {
        int code = 1;
        try { code = kind switch { "--render" => await SelfTest.RenderAsync(this, target), "--check" => SelfTest.CheckShare(target), "--live" => await LiveTest.RunAsync(target), _ => await SelfTest.RunAsync(this, target) }; }
        catch (Exception e) { File.WriteAllText(kind == "--render" ? Path.Combine(target, "error.txt") : target, e.ToString()); }
        IsExiting = true;
        Shutdown(code);
    }

    /// <summary>The next round comes sooner, for example after a change in the network.</summary>
    void Soon(int seconds)
    {
        var at = DateTime.UtcNow.AddSeconds(seconds);
        if (at < _next) _next = at;
    }

    async void OnClock()
    {
        foreach (var m in Watcher.Due()) _tray?.Notify(m);
        if (DateTime.UtcNow >= _online && Settings.Welcomed) GoOnline();
        if (DateTime.UtcNow < _next) return;
        _next = DateTime.UtcNow.AddSeconds(Settings.CheckSeconds);
        await Watcher.RoundAsync();
    }

    // ---- Updates and usage reports ----

    DateTime _online;
    internal UpdateInfo? Update { get; set; }
    public bool Updating { get; private set; }
    /// <summary>Why the last update did not work.</summary>
    public string UpdateProblem { get; private set; } = "";
    public event Action? UpdateChanged;

    /// <summary>At the start and then every 24 hours. Without internet nothing is shown.</summary>
    async void GoOnline()
    {
        _online = DateTime.UtcNow.AddHours(24);
        UsageReporting.Start(); // has its own clock; only the first call counts
        if (Store.IsTestRun && Store.TestServer is null) return;
        if (await CheckForUpdateAsync() != null) { _online = DateTime.UtcNow.AddHours(1); return; }
        if (Update is not { } u || _main != null || Settings.ToldUpdate == u.Version.ToString(3)) return;
        Settings.ToldUpdate = u.Version.ToString(3);
        Store.Save(Settings);
        _tray?.Notify(new(L.F("Share Manager {0} is available", u.Version.ToString(3)), L.T("Click here to open Share Manager and update."), null));
    }

    /// <summary>Returns an error text, or null when the check worked. The result is in Update.</summary>
    public async Task<string?> CheckForUpdateAsync()
    {
        try { Update = await Updater.FindAsync(); }
        catch (UpdateException e) { return e.Message; }
        UpdateChanged?.Invoke();
        return null;
    }

    public async Task InstallUpdateAsync()
    {
        if (Update is not { } update || Updating) return;
        (Updating, UpdateProblem) = (true, "");
        UpdateChanged?.Invoke();
        try { await Updater.DownloadAndLaunchAsync(update); Quit(); return; }
        catch (UpdateException e) { UpdateProblem = e.Message; }
        finally { Updating = false; }
        UpdateChanged?.Invoke();
    }

    public async void CheckAll() => await Watcher.CheckAsync(Watcher.States, Settings.Reconnect);

    public void ShowMain(string? letter)
    {
        if (_main is null)
        {
            _main = new MainWindow(this);
            _main.Closed += (_, _) => _main = null;
        }
        _main.Show();
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        _main.Activate();
        if (letter != null && Settings.Welcomed) _main.OpenDrive(letter);
    }

    public bool IsWatching => Settings.Welcomed && Settings.Drives.Any(d => d.Mode == Mode.Watch);

    /// <summary>The window was closed. With watched drives the app stays in the tray, otherwise it stops.</summary>
    public void OnWindowClosed()
    {
        if (IsExiting) return;
        if (!IsWatching) { Quit(); return; }
        if (Settings.ToldAboutTray) return;
        Settings.ToldAboutTray = true;
        Store.Save(Settings);
        _tray?.Notify(new(L.T("Still watching your drives"), L.T("Share Manager stays here, next to the clock. Click the icon to open it."), null));
    }

    public bool StartsWithWindows
    {
        get { if (Store.IsTestRun) return _testStart; using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue(RunName) != null; }
        set
        {
            if (Store.IsTestRun) { _testStart = value; return; }
            try
            {
                using var k = Registry.CurrentUser.CreateSubKey(RunKey);
                if (value) k.SetValue(RunName, $"\"{Environment.ProcessPath}\" --tray"); else k.DeleteValue(RunName, false);
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException) { }
        }
    }
    bool _testStart;

    public void Quit()
    {
        IsExiting = true;
        Store.Save(Settings);
        UsageReporting.Stop();
        _clock?.Stop();
        _tray?.Dispose();
        Shutdown();
    }
}
