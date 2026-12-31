using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ShareManager;

/// <summary>A pretend network, so every problem can be made on purpose.</summary>
sealed class PretendNetwork : INetwork
{
    public bool Up = true;
    public readonly HashSet<string> Known = new(StringComparer.OrdinalIgnoreCase), Pings = new(StringComparer.OrdinalIgnoreCase), Far = new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, Port> Ports = new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, int> Codes = new(StringComparer.OrdinalIgnoreCase), ListCodes = new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, List<string>> Lists = new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, string> Letters = new(), Passwords = new(StringComparer.OrdinalIgnoreCase), Saved = new(StringComparer.OrdinalIgnoreCase), Labels = new();
    public long FreeBytes = 1L << 40;
    public int Opens, UnmapCode, SlowMs;
    readonly List<string> _hosts = new();

    IPAddress Ip(string host) { if (!_hosts.Contains(host)) _hosts.Add(host); return new IPAddress(new byte[] { 192, 168, 1, (byte)(10 + _hosts.IndexOf(host)) }); }
    string Name(IPAddress ip) => _hosts[ip.GetAddressBytes()[3] - 10];
    public void Add(string host, params string[] shares) { Known.Add(host); Ports[host] = Port.Open; Lists[host] = shares.ToList(); Ip(host.ToLowerInvariant()); }

    static string HostOf(string path) => path.TrimStart('\\').Split('\\')[0];
    public bool HasNetwork() => Up;
    public IPAddress[] Resolve(string host) { lock (_hosts) return Known.Contains(host) ? new[] { Ip(host.ToLowerInvariant()) } : Array.Empty<IPAddress>(); }
    public Port Probe(IPAddress ip) => Ports[Name(ip)];
    public bool Ping(IPAddress ip) => Pings.Contains(Name(ip));
    public bool IsNearby(IPAddress ip) => !Far.Contains(Name(ip));
    public int Open(string path)
    {
        Interlocked.Increment(ref Opens);
        if (SlowMs > 0) Thread.Sleep(SlowMs);
        if (path.Length == 2) return Letters.ContainsKey(path[..1]) ? Codes.GetValueOrDefault(path) : 3;
        return Codes.GetValueOrDefault(path);
    }
    public long? Free(string path) => FreeBytes;
    public string LetterUse(string letter) => Letters.GetValueOrDefault(letter, "");
    public int Map(string letter, string path, string? user, string? password)
    {
        if (Passwords.TryGetValue(HostOf(path), out var right) && password != null) { if (password != right) return 1326; Codes.Remove(path); }
        if (Codes.TryGetValue(path, out int code)) return code;
        Codes.Remove(letter + ":");
        Letters[letter] = path;
        return 0;
    }
    public int Unmap(string letter, bool force) { if (UnmapCode != 0 && !force) return UnmapCode; Letters.Remove(letter); return 0; }
    public int ListShares(string host, bool hidden, List<string> shares) { if (ListCodes.TryGetValue(host, out int c)) return c; shares.AddRange(Lists[host]); return 0; }
    public int SignIn(string host, string user, string password) { if (Passwords.GetValueOrDefault(host, password) != password) return 1326; ListCodes.Remove(host); return 0; }
    public bool SaveAccount(string host, string user, string password) { Saved[host] = user; return true; }
    public string AccountName(string host) => Saved.GetValueOrDefault(host, "");
    public void ForgetAccount(string host) => Saved.Remove(host);
    public void SetLabel(string letter, string path, string name) => Labels[letter] = name;
}

/// <summary>
/// --selftest [file]    checks the logic and all translations with a pretend network.
/// --render [folder]    saves pictures of all pages, in light, dark and every language.
/// --check \\server\share   looks at a real share and writes what is wrong to check.txt in the settings folder. Changes nothing.
/// </summary>
static partial class SelfTest
{
    static readonly List<string> Lines = new();
    static int _failed;
    static void Check(string name, bool ok, object? got = null) { Lines.Add((ok ? "ok    " : "FAIL  ") + name + (ok || got is null ? "" : "  -> " + got)); if (!ok) _failed++; }

    public static async Task<int> RunAsync(App app, string file)
    {
        Store.IsTestRun = true; BusyBar.Moving = false;
        Store.Folder = Path.Combine(Path.GetTempPath(), "sharemanager-test-" + Environment.ProcessId);
        L.Set("en");
        try { Addresses(); Reasons(); await Watching(); await ExternalDrives(); Background(app); Connecting(); Files(); Online(); Translations(); app.IsExiting = true; Theme.Apply(true); await Names(app); await Pages(app); }
        catch (Exception e) { Check("no crash: " + e, false); }
        try { Directory.Delete(Store.Folder, true); } catch (IOException) { }
        Lines.Add(_failed == 0 ? "ALL PASSED" : $"{_failed} FAILED");
        File.WriteAllLines(file, Lines);
        return _failed == 0 ? 0 : 1;
    }

    public static int CheckShare(string path)
    {
        L.Set("en");
        var d = new Drive { Letter = "?", Path = path, Name = "Check" };
        if (!Address.TryParse(path, out _, out _)) return 2;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var net = new WindowsNetwork();
        var shares = new List<string>();
        var f = Doctor.Reach(d.Host, net);
        int list = f is null ? net.ListShares(d.Host, true, shares) : -1;
        if (f is null) { int code = net.Open(path); f = code == 0 ? Finding.Fine : Doctor.FromCode(code); }
        Directory.CreateDirectory(Store.Folder);
        File.WriteAllText(Path.Combine(Store.Folder, "check.txt"), $"{path}\n{f}\n{Doctor.Title(f.Problem)}: {Doctor.Why(f, d)} {Doctor.Advice(f, d, true)}\nshares ({list}): {string.Join(", ", shares)}\nrange {Scanner.OwnRange()}, {watch.ElapsedMilliseconds} ms\n");
        return f.Problem == Problem.None ? 0 : 1;
    }

    static void Addresses()
    {
        foreach (var (text, host, share) in new[] { (@"\\files01\projects", "files01", "projects"), ("//nas/a b/", "nas", "a b"), ("smb://nas/a%20b", "nas", "a b"), (@"files01", "files01", ""), (@" ""\\10.0.0.5\x\y"" ", "10.0.0.5", @"x\y"), (@"\\s\data$", "s", "data$") })
            Check("address " + text, Address.TryParse(text, out var h, out var s) && h == host && s == share, h + "|" + s);
        foreach (var bad in new[] { "", @"\\", @"\\a b\c", @"\\s\a:b", @"\\s\..\c", @"\\-x\c", "http://x/y", @"\\s\a|b" }) Check("refused " + bad, !Address.TryParse(bad, out _, out _));
        Check("range /24", Scanner.Addresses("192.168.1.77/24") is { Count: 254 } a && a[0].ToString() == "192.168.1.1" && a[^1].ToString() == "192.168.1.254");
        Check("range: shown as the network", Scanner.Network("10.0.1.248/24") == "10.0.1.0/24" && Scanner.Network("10.0.7.9/22") == "10.0.4.0/22" && Scanner.Network("192.168.1.77/28") == "192.168.1.64/28" && Scanner.Network("nonsense") == "nonsense");
        Check("range /22", Scanner.Addresses("10.0.7.1/22") is { Count: 1022 } b && b[0].ToString() == "10.0.4.1");
        foreach (var bad in new[] { "", "10.0.0.0", "10.0.0.0/8", "x/24", "1/24", "fe80::1/24" }) Check("range refused " + bad, Scanner.Addresses(bad).Count == 0);
    }

    static Drive D(string letter, string host, string share, Mode mode = Mode.Watch) => new() { Letter = letter, Path = Address.Join(host, share), Name = share, Mode = mode };

    static void Reasons()
    {
        Problem Look(Action<PretendNetwork> set, bool connect = true, string letter = "S")
        {
            var n = new PretendNetwork();
            n.Add("nas", "data");
            n.Letters["S"] = @"\\NAS\data";
            set(n);
            return Doctor.Check(D(letter, "nas", "data"), n, connect).Problem;
        }
        void Is(string name, Problem want, Action<PretendNetwork> set, bool connect = true, string letter = "S") { var got = Look(set, connect, letter); Check($"reason {name} = {want}", got == want, got); }
        Is("all fine", Problem.None, _ => { });
        Is("no network", Problem.NoNetwork, n => n.Up = false);
        Is("name", Problem.NameNotFound, n => n.Known.Clear());
        Is("off", Problem.ServerOffline, n => n.Ports["nas"] = Port.Silent);
        Is("on, no sharing", Problem.SharingOff, n => { n.Ports["nas"] = Port.Silent; n.Pings.Add("nas"); });
        Is("refused", Problem.SharingOff, n => n.Ports["nas"] = Port.Refused);
        foreach (var (code, want) in new[] { (1326, Problem.WrongPassword), (86, Problem.WrongPassword), (1330, Problem.PasswordExpired), (1909, Problem.AccountLocked), (1331, Problem.AccountDisabled), (1327, Problem.SignInNotAllowed), (1311, Problem.NoCompanyServer), (5, Problem.NoPermission), (67, Problem.ShareMissing), (1219, Problem.OtherAccount), (1272, Problem.GuestBlocked), (384, Problem.OldProtocol), (unchecked((int)0x80090006), Problem.NotSigned), (1398, Problem.ClockWrong), (64, Problem.Dropped), (4242, Problem.Unknown) })
            Is("error " + code, want, n => n.Codes[@"\\nas\data"] = code);
        Is("full", Problem.Full, n => n.FreeBytes = 1000);
        Is("letter used by share", Problem.LetterTaken, n => n.Letters["S"] = @"\\other\x");
        Is("letter used by disk", Problem.LetterTaken, n => n.Letters["S"] = "*");
        Is("letter missing", Problem.LetterMissing, n => n.Letters.Clear(), false);
        Is("letter missing, connects", Problem.None, n => n.Letters.Clear());
        Is("letter stuck, connects", Problem.None, n => n.Codes["S:"] = 59);
        var far = new PretendNetwork(); far.Add("nas"); far.Ports["nas"] = Port.Silent; far.Far.Add("nas");
        Check("far away mentions VPN", Doctor.Why(Doctor.Check(D("S", "nas", "x"), far, true), D("S", "nas", "x")).Contains("VPN"));
        foreach (var p in Enum.GetValues<Problem>().Where(p => p != Problem.None))
        {
            var d = D("S", "nas", "x"); var f = new Finding(p, 5);
            Check("words for " + p, Doctor.Title(p).Length is > 3 and < 32 && Doctor.Why(f, d).Length > 20 && Doctor.Advice(f, d, true).Length > 10);
        }
    }

    static async Task Watching()
    {
        var now = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var n = new PretendNetwork();
        n.Add("nas", "a", "b"); n.Add("files", "c", "d");
        var s = new Settings { NotifyMinutes = 5, Drives = { D("A", "x", "y") } };
        s.Drives.Clear();
        s.Drives.AddRange(new[] { D("P", "nas", "a"), D("Q", "nas", "b"), D("R", "files", "c"), D("T", "files", "d", Mode.Once) });
        var w = new Watcher(n, s, () => now);
        await w.RoundAsync();
        Check("round connects watched drives", n.Letters.Count == 3 && w.States.Count(x => x.Finding?.Problem == Problem.None) == 3);
        Check("set up once is left alone", w.Find("T")!.Finding is null);
        Check("no message when fine", w.Due().Count == 0);

        n.Ports["files"] = Port.Silent;
        await w.RoundAsync();
        Check("offline: quiet at first", w.Due().Count == 0);
        now = now.AddMinutes(4); await w.RoundAsync();
        Check("offline: still quiet after 4 minutes", w.Due().Count == 0);
        now = now.AddMinutes(1);
        var m = w.Due();
        Check("offline: told after 5 minutes, with the reason", m.Count == 1 && m[0].Title.Contains("doesn't answer") && m[0].Text.Contains("files") && m[0].Letter == "R");
        now = now.AddMinutes(30); await w.RoundAsync();
        Check("offline: told once", w.Due().Count == 0);
        n.Ports["files"] = Port.Open; await w.RoundAsync();
        m = w.Due();
        Check("back: told", m.Count == 1 && m[0].Text.Contains("(R:)"));
        Check("back: told once", w.Due().Count == 0);

        n.Codes[@"\\nas\a"] = n.Codes[@"\\nas\b"] = 1326; n.Opens = 0;
        await w.RoundAsync();
        Check("rejected password: tried once per server", n.Opens <= 3, n.Opens); // nas once, files twice (share and letter)
        m = w.Due();
        Check("rejected password: told at once, in one message", m.Count == 1 && m[0].Title.Contains("P:") && m[0].Title.Contains("Q:"));
        n.Opens = 0; await w.RoundAsync(); await w.RoundAsync();
        Check("rejected password: not tried again", w.Find("P")!.Paused && n.Opens == 4, n.Opens);
        n.Passwords["nas"] = "right";
        var bad = Watcher.Connect(n, s, w.Find("P")!.Drive, "sam", "wrong", new[] { "P", "Q" });
        Check("wrong password again: not saved", bad.Problem == Problem.WrongPassword && n.Saved.Count == 0 && s.SavedAccounts.Count == 0);
        n.Codes.Remove(@"\\nas\b");
        var good = Watcher.Connect(n, s, w.Find("P")!.Drive, "sam", "right", new[] { "P", "Q" });
        await w.CheckAsync(w.States, true);
        Check("right password: saved and all drives back", good.Problem == Problem.None && n.Saved["nas"] == "sam" && s.SavedAccounts.Count == 1 && w.States.All(x => x.Problem == Problem.None));

        w.Linger = TimeSpan.Zero;
        var seen = new List<(int, int)>();
        void Look() { if (w.Progress is { } p) seen.Add(p); }
        w.Changed += Look;
        await w.CheckVisiblyAsync(w.States, true);
        w.Changed -= Look;
        Check("progress: starts at 0, ends with all, then goes away", seen.Count > 1 && seen[0] == (0, w.States.Count) && seen[^1] == (w.States.Count, w.States.Count) && seen.SequenceEqual(seen.Order()) && w.Progress is null, string.Join(" ", seen));
        var round = w.RoundAsync(); Check("progress: not for the rounds that run by themselves", w.Progress is null); await round;
        n.SlowMs = 400; w.Limit = TimeSpan.FromMilliseconds(100);
        var slow = w.CheckAsync(new[] { w.Find("R")! }, true);
        await Task.Delay(200);
        Check("very slow server is reported", w.Find("R")!.Problem == Problem.TooSlow);
        await slow;
        n.SlowMs = 0; w.Limit = TimeSpan.FromSeconds(10);
        s.Reconnect = false; n.Letters.Remove("R");
        await w.RoundAsync();
        Check("reconnect off: only reported", w.Find("R")!.Problem == Problem.LetterMissing && !n.Letters.ContainsKey("R"));
        s.Drives.RemoveAt(0); w.Sync();
        Check("removed drive is no longer watched", w.Find("P") is null && w.States.Count == 3);
    }

    static void Connecting()
    {
        var n = new PretendNetwork(); n.Add("nas", "a"); var s = new Settings();
        Check("connect", Watcher.Connect(n, s, D("P", "nas", "a"), null, null, Array.Empty<string>()).Problem == Problem.None && n.Labels["P"] == "a" && n.Saved.Count == 0);
        n.Codes[@"\\nas\b"] = 5;
        Check("refused without account asks to sign in", Watcher.Connect(n, s, D("Q", "nas", "b"), null, null, Array.Empty<string>()).Problem == Problem.SignInNeeded);
        n.Letters["X"] = "*";
        Check("does not take a used letter", Watcher.Connect(n, s, D("X", "nas", "a"), null, null, Array.Empty<string>()).Problem == Problem.LetterTaken);
        n.UnmapCode = 2401;
        Check("open files stop a disconnect", !Watcher.Disconnect(n, D("P", "nas", "a"), false) && n.Letters.ContainsKey("P"));
        Check("disconnect anyway", Watcher.Disconnect(n, D("P", "nas", "a"), true) && !n.Letters.ContainsKey("P"));
        n.Letters["P"] = @"\\else\where"; n.UnmapCode = 0;
        Check("never disconnects a letter that is someone else's", Watcher.Disconnect(n, D("P", "nas", "a"), true) && n.Letters.ContainsKey("P"));
    }

    static void Online()
    {
        Check("Windows name", UsageReporting.OsName("Windows 10 Pro", "25H2", 26200) == "Windows 11 25H2" && UsageReporting.OsName("Windows Server 2025 Standard", "24H2", 26100) == "Windows Server 2025 24H2");
        var hash = new string('a', 64);
        string Make(string version, string file, string sha) => $"{{\"version\":\"{version}\",\"file\":\"{file}\",\"sha256\":\"{sha}\",\"notes\":[\"x\"]}}";
        Check("update: reads version.json", Updater.Parse(Make("0.9.1", "App-0.9.1.exe", hash)) is { File: "App-0.9.1.exe", Notes.Count: 1 } u && u.Version == new Version(0, 9, 1));
        foreach (var bad in new[] { "", "{}", "hello", Make("x", "a.exe", hash), Make("1.0", "../a.exe", hash), Make("1.0", "a.zip", hash), Make("1.0", "a.exe", "12") })
        {
            bool refused = false;
            try { Updater.Parse(bad); } catch (UpdateException) { refused = true; }
            Check("update refused: " + (bad.Length > 40 ? bad[..40] : bad), refused);
        }
        Check("a test never sends to the internet", UsageReporting.SendBugReportAsync("x").Result == SendResult.Unavailable);
    }

    static async Task ExternalDrives()
    {
        var n = new PretendNetwork(); n.Add("nas", "a", "b");
        var d = D("P", "nas", "a"); d.External = true;
        var s = new Settings { Drives = { d } };
        var w = new Watcher(n, s, () => DateTime.UtcNow);
        await w.RoundAsync();
        Check("script drive: missing is told, never connected", w.States[0].Problem == Problem.LetterMissing && n.Letters.Count == 0);
        Check("script drive: advice fits", Doctor.Advice(w.States[0].Finding!, d, true).Contains("organisation"));
        n.Letters["P"] = d.Path; await w.RoundAsync();
        Check("script drive: fine", w.States[0].Finding == Finding.Fine);
        n.Codes["P:"] = 59; await w.RoundAsync();
        Check("script drive: stuck letter is left alone", w.States[0].Problem == Problem.LetterMissing && n.Letters.ContainsKey("P"));
        Check("script drive: removing it keeps the drive", Watcher.Disconnect(n, d, true) && n.Letters.ContainsKey("P"));
        foreach (var p in Enum.GetValues<Problem>().Where(p => p != Problem.None)) { var t = Doctor.Advice(new(p, 5), d, true); if (t.Contains("Type the") || t.Contains("disconnect this") || t.Contains("Press Try") || t.Contains("another letter")) Check("script drive: wrong advice for " + p, false, t); }
        Directory.CreateDirectory(Store.Folder);
        Store.Save(s); Check("script drive: remembered after a restart", Store.Load().Drives[0].External);
        var file = Path.Combine(Store.Folder, "e.rwshares"); Transfer.Export(file, s.Drives);
        Check("script drive: a normal drive after import", Transfer.Import(file) is { Count: 1 } l && !l[0].External);
    }

    /// <summary>A scan finds an address; the drive was connected with a name. Windows sees two servers, so the app has to use the same one.</summary>
    static async Task Names(App app)
    {
        Check("name: address becomes the name in use", Scanner.BestName("192.168.1.5", new[] { "tower" }) == "tower");
        Check("name: address in use wins from the found name", Scanner.BestName("tower", new[] { "192.168.1.5" }) == "192.168.1.5");
        Check("name: long and short form", Scanner.BestName("tower", new[] { "tower.home.lan" }) == "tower.home.lan");
        Check("name: used both ways, keeps what was found", Scanner.BestName("TOWER", new[] { "192.168.1.5", "tower" }) == "TOWER");
        Check("name: a domain name does not rename a server", Scanner.BestName("dc01", new[] { "example.local" }) == "dc01");
        Check("name: unknown device stays", Scanner.BestName("192.168.1.9", Array.Empty<string>()) == "192.168.1.9");
        var w = await OpenAsync(app, false);
        app.Settings.SavedAccounts.Add("nas02");
        w.Existing = () => new() { D("G", "oldnas", "x") };
        var known = await w.KnownServers();
        string For(string host) => string.Join(",", known[app.Network.Resolve(host)[0].ToString()]);
        Check("names in use: drives, drives outside the app and saved accounts", For("files01") == "files01" && For("oldnas") == "oldnas" && For("nas02") == "nas02");
        w.Close();
    }

    static void Files()
    {
        Directory.CreateDirectory(Store.Folder);
        var s = new Settings { Advanced = true, Welcomed = true, Language = "nl", Drives = { D("P", "nas", "a"), D("Q", "nas", @"b\c", Mode.Once) } };
        Store.Save(s);
        var r = Store.Load();
        Check("settings survive a restart", r is { Advanced: true, Welcomed: true, Language: "nl" } && r.Drives.Count == 2 && r.Drives[1] is { Path: @"\\nas\b\c", Mode: Mode.Once });
        var file = Path.Combine(Store.Folder, "x.rwshares");
        Transfer.Export(file, s.Drives);
        var text = File.ReadAllText(file);
        Check("export and import", Transfer.Import(file) is { Count: 2 } l && l[0].Letter == "P" && l[1].Path == @"\\nas\b\c");
        Check("export holds no account", !text.Contains("user", StringComparison.OrdinalIgnoreCase) && !text.Contains("password", StringComparison.OrdinalIgnoreCase));
        foreach (var (name, content) in new[] { ("nonsense", "hello"), ("other json", "{}"), ("empty", ""), ("null list", "{\"App\":\"Roos Works Share Manager\"}") })
        { File.WriteAllText(file, content); Check("import refuses " + name, Transfer.Import(file) is null); }
        File.WriteAllText(file, """{"App":"Roos Works Share Manager","Format":1,"Drives":[null,{"Letter":"C","Path":"\\\\s\\x"},{"Letter":"P","Path":"c:\\windows"},{"Letter":"q:","Path":"\\\\s\\y","Name":null,"Mode":"Watch"},{"Letter":"Q","Path":"\\\\s\\z"}]}""");
        Check("import keeps only good lines", Transfer.Import(file) is { Count: 1 } g && g[0] is { Letter: "Q", Name: "Y" });
        File.WriteAllText(Path.Combine(Store.Folder, "settings.json"), "{ broken");
        Check("damaged settings: start empty, keep a copy", Store.Load().Drives.Count == 0 && File.Exists(Path.Combine(Store.Folder, "settings.json.damaged")));
    }

    [GeneratedRegex(@"\{\d+\}")] private static partial Regex Hole();

    static void Translations()
    {
        var keys = L.Texts("nl").Keys.ToHashSet();
        foreach (var code in new[] { "nl", "de", "fr", "es" })
        {
            var map = L.Texts(code);
            Check(code + ": same texts as Dutch", keys.SetEquals(map.Keys), string.Join(" / ", keys.Except(map.Keys).Concat(map.Keys.Except(keys)).Take(3)));
            foreach (var (key, text) in map)
                if (text.Length == 0 || !Hole().Matches(key).Select(m => m.Value).Order().SequenceEqual(Hole().Matches(text).Select(m => m.Value).Order())) Check($"{code}: {key}", false, text);
        }
        foreach (var (key, _) in L.Texts("en-US")) Check("US text exists: " + key, keys.Contains(key));
        L.Missing.Clear();
    }

    /// <summary>Settings and a network with a bit of everything, for the pages.</summary>
    static (Settings, PretendNetwork) Demo(bool advanced)
    {
        var n = new PretendNetwork();
        n.Add("files01", "finance", "marketing", "projects", "templates"); n.Add("nas01"); n.Add("backup01"); n.Add("oldnas"); n.Add("nas02", "photos");
        n.Ports["backup01"] = Port.Silent; n.Codes[@"\\nas01\scans"] = 1326; n.ListCodes["nas01"] = 5; n.ListCodes["oldnas"] = 1272; n.Saved["nas01"] = "sam";
        var s = new Settings { Welcomed = true, Setup = Setup.Installed, Advanced = advanced };
        s.Drives.AddRange(new[] {
            new Drive { Letter = "P", Name = "Projects", Path = @"\\files01\projects" }, new Drive { Letter = "M", Name = "Marketing", Path = @"\\files01\marketing", Mode = Mode.Once },
            new Drive { Letter = "R", Name = "Archive", Path = @"\\backup01\archive" }, new Drive { Letter = "S", Name = "Scans", Path = @"\\nas01\scans" } });
        return (s, n);
    }

    static async Task<MainWindow> OpenAsync(App app, bool advanced, bool visible = false)
    {
        var (s, n) = Demo(advanced);
        app.Settings = s; app.Network = n;
        app.Watcher = new Watcher(n, s, () => DateTime.UtcNow);
        var w = new MainWindow(app) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -6000, Top = 0, ShowInTaskbar = false, ShowActivated = false, OwnRange = () => "192.168.1.0/24", Existing = () => new() };
        w.Show();
        await app.Watcher.CheckAsync(app.Watcher.States, true);
        return w;
    }

    static IEnumerable<(string Name, Func<Task> Go)> Tour(MainWindow w, App app)
    {
        yield return ("welcome", () => { w.Go(MainWindow.Page.Welcome); return Task.CompletedTask; });
        yield return ("drives", () => { w.Go(MainWindow.Page.Drives); return Task.CompletedTask; });
        yield return ("find", () => w.ShowDevicesAsync(("files01", "192.168.1.10"), ("nas01", "192.168.1.11"), ("oldnas", "192.168.1.13")));
        yield return ("connect", () => { w.ShowConnect("files01", "finance", false, null); return Task.CompletedTask; });
        yield return ("connect-error", () => { w.ShowConnect("nas02", "photos", true, new Finding(Problem.SignInNeeded, 1326)); return Task.CompletedTask; });
        yield return ("drive-ok", () => { w.OpenDrive("P"); return Task.CompletedTask; });
        yield return ("drive-password", () => { w.OpenDrive("S"); return Task.CompletedTask; });
        yield return ("drive-offline", () => { w.OpenDrive("R"); return Task.CompletedTask; });
        yield return ("import", () => { w.ShowImport(new() { D("P", "files01", "projects"), D("M", "nas02", "photos"), D("K", "nas02", "music") }); return Task.CompletedTask; });
        yield return ("settings", () => { w.Go(MainWindow.Page.Settings); return Task.CompletedTask; });
        yield return ("existing", () => { w.Existing = () => new() { D("G", "files01", "marketing-old"), new Drive { Letter = "H", Name = "Home", Path = @"\\files01\home", External = true } }; w.Go(MainWindow.Page.Existing); return Task.CompletedTask; });
        yield return ("existing-later", () => { w.Go(MainWindow.Page.Drives); return Task.CompletedTask; });
        yield return ("drive-external", () => { var p = app.Settings.Drives.First(d => d.Letter == "P"); p.External = true; w.OpenDrive("P"); p.External = false; w.Existing = () => new(); return Task.CompletedTask; });
        yield return ("setup", () => { app.Settings.Setup = Setup.Ask; w.Go(MainWindow.Page.Setup); return Task.CompletedTask; });
        yield return ("setup-portable", () => { w.ChoosePortable(); return Task.CompletedTask; });
        yield return ("portable-drives", () => { app.Settings.Setup = Setup.Portable; w.Go(MainWindow.Page.Drives); return Task.CompletedTask; });
        yield return ("portable-connect", () => { w.ShowConnect("files01", "finance", false, null); return Task.CompletedTask; });
        yield return ("portable-settings", () => { w.Go(MainWindow.Page.Settings); return Task.CompletedTask; });
        yield return ("nobackground-settings", () => { app.Settings.Setup = Setup.Installed; app.Settings.Background = false; w.Go(MainWindow.Page.Settings); return Task.CompletedTask; });
        yield return ("nobackground-drive", () => { w.OpenDrive("P"); app.Settings.Background = true; return Task.CompletedTask; });
        yield return ("report", () => { w.Go(MainWindow.Page.Report); return Task.CompletedTask; });
        yield return ("guide", () => { w.Go(MainWindow.Page.Guide); return Task.CompletedTask; });
        yield return ("guide-down", () => { w.ScrollTo(.5); return Task.CompletedTask; });
        yield return ("guide-end", () => { w.ScrollTo(1); return Task.CompletedTask; });
        yield return ("checked", () => { w.Go(MainWindow.Page.Drives); w.ShowChecked(L.T("You have the newest version."), false); return Task.CompletedTask; });
        yield return ("checked-wrong", () => { w.ShowChecked(L.T("Could not reach the update server. Try again later."), true); return Task.CompletedTask; });
        yield return ("scanning", async () => { await w.ShowDevicesAsync(("files01", "192.168.1.10"), ("192.168.1.11", "192.168.1.11")); w.ShowScan(.45); });
        yield return ("checking", () => { w.ShowScan(null); w.Go(MainWindow.Page.Drives); app.Watcher.Linger = TimeSpan.FromMilliseconds(900); _ = app.Watcher.CheckVisiblyAsync(app.Watcher.States, false); return Task.CompletedTask; });
        yield return ("update", () => { app.Update = new(new(9, 9, 9), "x.exe", "", new[] { "Example" }); w.Go(MainWindow.Page.Drives); w.SwitchLanguage(L.Code); app.Update = null; return Task.CompletedTask; });
    }

    /// <summary>When may the app stay next to the clock?</summary>
    static void Background(App app)
    {
        var before = app.Settings;
        bool Runs(Settings s) { app.Settings = s; return app.RunsInBackground; }
        Check("portable never runs in the background", !Runs(new() { Welcomed = true, Setup = Setup.Portable, Background = true }));
        Check("installed runs in the background by default", Runs(new() { Welcomed = true, Setup = Setup.Installed }));
        Check("installed: can be turned off", !Runs(new() { Welcomed = true, Setup = Setup.Installed, Background = false }));
        Check("before the first choice: no icon", !Runs(new()));
        var old = System.Text.Json.JsonSerializer.Deserialize<Settings>("{\"Welcomed\":true}", Store.Json)!;
        Check("after an update from 0.9: asks, and keeps watching until then", old.Setup == Setup.Ask && Runs(old));
        app.Settings = before;
    }

    static async Task Pages(App app)
    {
        app.IsExiting = true;
        Theme.Apply(true);
        foreach (bool advanced in new[] { false, true })
        {
            var w = await OpenAsync(app, advanced);
            foreach (var (code, _, _) in L.Languages)
            {
                w.SwitchLanguage(code);
                foreach (var (name, go) in Tour(w, app)) { await go(); await Settle(w); Lines.AddRange(Cut(w).Select(t => { _failed++; return $"FAIL  {code} {name}: text does not fit: {t}"; })); }
                foreach (var p in Enum.GetValues<Problem>()) { var f = new Finding(p, 5, 3); Doctor.Title(p); foreach (bool b in new[] { true, false }) { Doctor.Why(f with { FarAway = b, Detail = b ? "x" : "" }, D("S", "nas", "x")); Doctor.Advice(f with { FarAway = b }, D("S", "nas", "x"), b); Doctor.Advice(f, new Drive { Letter = "S", Path = @"\\nas\x", External = true }, b); } }
            }
            w.Close();
        }
        Check("every shown text is translated", L.Missing.Count == 0, "\n  " + string.Join("\n  ", L.Missing));
    }

    static async Task Settle(Window w) { await w.Dispatcher.InvokeAsync(w.UpdateLayout, DispatcherPriority.ContextIdle); }

    /// <summary>Buttons and headings whose text is wider than its place.</summary>
    static IEnumerable<string> Cut(MainWindow w)
    {
        var found = new List<string>();
        void Walk(DependencyObject o)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
            {
                var c = VisualTreeHelper.GetChild(o, i);
                if (c is TextBlock { IsVisible: true, Text.Length: > 0 } t)
                {
                    var right = t.TransformToAncestor(w).Transform(new Point(t.ActualWidth, 0)).X;
                    bool clipped = LayoutInformation(t);
                    if (right > w.ActualWidth + 1 || clipped) found.Add(t.Text);
                }
                Walk(c);
            }
        }
        static bool LayoutInformation(TextBlock t) => t.TextTrimming == TextTrimming.None && System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(t) != null;
        Walk(w);
        return found;
    }

    public static async Task<int> RenderAsync(App app, string folder)
    {
        Store.IsTestRun = true; BusyBar.Moving = false;
        Store.Folder = Path.Combine(Path.GetTempPath(), "sharemanager-test-" + Environment.ProcessId);
        Directory.CreateDirectory(folder);
        app.IsExiting = true;
        L.Set("en");
        foreach (var (dark, advanced, code) in new[] { (true, false, "en"), (true, true, "en"), (false, false, "nl"), (true, true, "de"), (false, true, "fr"), (false, false, "es") })
        {
            Theme.Apply(dark);
            L.Set(code);
            var w = await OpenAsync(app, advanced);
            foreach (var (name, go) in Tour(w, app))
            {
                await go();
                w.Height = 740;
                await Settle(w);
                if (w.Overflow > 0) w.Height = Math.Min(2600, 740 + w.Overflow);
                await Settle(w);
                var content = (FrameworkElement)w.Content;
                var b = new RenderTargetBitmap((int)(content.ActualWidth * 1.5), (int)(content.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
                b.Render(content);
                var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(b));
                using var f = File.Create(Path.Combine(folder, $"{code}-{(advanced ? "adv" : "simple")}-{name}.png"));
                png.Save(f);
            }
            w.Close();
        }
        return 0;
    }
}
