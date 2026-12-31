using System.Net.NetworkInformation;
using System.Security.Principal;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ShareManager;

/// <summary>Starts the app and connects the parts: settings, watcher, window and tray icon.</summary>
public partial class App : Application
{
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
        var id = "RoosWorksShareManager" + (Store.IsTestRun ? ".Test." + Path.GetFileName(Store.Folder) : "");
        if (e.Args.Contains(Installer.UninstallArgument))
        {
            L.Set(Store.Load().Language);
            Installer.Uninstall(id, e.Args.Contains("--quiet"));
            Shutdown();
            return;
        }
        Installer.WaitFor(e.Args);
        if (Store.TestServer is { } server)
        {
            Updater.BaseUrl = server + "updates/";
            RoosWorksReporting.Address = server;
        }

        // Only one copy at a time: a second start brings the first window to the front.
        var show = new EventWaitHandle(false, EventResetMode.AutoReset, id + ".Show");
        _single = new Mutex(true, id, out bool first);
        if (!first) { show.Set(); Shutdown(); return; }
        ThreadPool.RegisterWaitForSingleObject(show, (_, _) => Dispatcher.BeginInvoke(() => ShowMain(null)), null, -1, false);

        var quit = new EventWaitHandle(false, EventResetMode.AutoReset, id + ".Quit"); // set by the uninstaller
        ThreadPool.RegisterWaitForSingleObject(quit, (_, _) => Dispatcher.BeginInvoke(Quit), null, -1, true);

        Settings = Store.Load();
        if (Installer.IsInstalledCopy) { Settings.Setup = Setup.Installed; Installer.Register(); }
        else if (Settings.Setup == Setup.Installed)
        {
            // Someone opened the downloaded file again: the installed copy takes over.
            if (File.Exists(Installer.InstalledExe) && Installer.StartInstalled()) { Shutdown(); return; }
            Settings.Setup = Setup.Ask;
        }
        bool tray = e.Args.Contains("--tray") && Settings.Welcomed;
        if (tray && !RunsInBackground) { StartsWithWindows = false; Shutdown(); return; }
        L.Set(Settings.Language);
        Theme.Start();
        if (RunsInBackground && StartsWithWindows) StartsWithWindows = true; // the exe may have been moved
        Watcher = new Watcher(Network, Settings, () => DateTime.UtcNow);
        ShowTray();

        bool quiet = tray;
        if (!quiet) { ShowMain(null); CheckAll(); }
        if (e.Args.Contains(Installer.FirstArgument)) _main?.AfterSetup();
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

    public async void CheckAll() => await Watcher.CheckVisiblyAsync(Watcher.States, Settings.Reconnect);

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
        if (letter != null && Settings.Welcomed && Settings.Setup != Setup.Ask) _main.OpenDrive(letter);
    }

    /// <summary>Portable never stays next to the clock. Someone who used the app before this choice existed keeps what they had until they choose.</summary>
    public bool RunsInBackground => Settings.Setup switch { Setup.Portable => false, Setup.Installed => Settings.Background, _ => Settings.Welcomed };

    /// <summary>The icon is there only while the app may run in the background.</summary>
    public void ShowTray()
    {
        if (RunsInBackground && _tray is null) { _tray = new Tray(this); Watcher.Changed += _tray.Refresh; }
        else if (!RunsInBackground && _tray != null) { Watcher.Changed -= _tray.Refresh; _tray.Dispose(); _tray = null; }
    }

    public void UsePortable()
    {
        (Settings.Welcomed, Settings.Setup) = (true, Setup.Portable);
        StartsWithWindows = false;
        Store.Save(Settings);
        ShowTray();
    }

    /// <summary>Installs, starts the installed copy and closes this one. Returns what went wrong, or null.</summary>
    public string? Install(bool background, bool start)
    {
        if (Installer.Install() is { } problem) return problem;
        var before = (Settings.Welcomed, Settings.Setup, Settings.Background);
        (Settings.Welcomed, Settings.Setup, Settings.Background) = (true, Setup.Installed, background);
        Store.Save(Settings);
        Installer.SetStart(background && start ? Installer.InstalledExe : null);
        if (Installer.StartInstalled(first: !before.Welcomed)) { Quit(); return null; }
        (Settings.Welcomed, Settings.Setup, Settings.Background) = before;
        Store.Save(Settings);
        return L.T("Windows didn't start the installed app. A virus scanner may have blocked it.");
    }

    public bool IsWatching => Settings.Welcomed && Settings.Drives.Any(d => d.Mode == Mode.Watch);

    /// <summary>The window was closed. The app stays in the tray only when it may run in the background and has a drive to watch.</summary>
    public void OnWindowClosed()
    {
        if (IsExiting) return;
        if (!RunsInBackground || !IsWatching) { Quit(); return; }
        if (Settings.ToldAboutTray) return;
        Settings.ToldAboutTray = true;
        Store.Save(Settings);
        _tray?.Notify(new(L.T("Still watching your drives"), L.T("Share Manager stays here, next to the clock. Click the icon to open it."), null));
    }

    public bool StartsWithWindows { get => Installer.StartsWithWindows; set => Installer.StartsWithWindows = value; }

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
