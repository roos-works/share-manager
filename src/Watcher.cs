namespace ShareManager;

/// <summary>What the app knows about one drive right now.</summary>
public sealed class DriveState
{
    public DriveState(Drive d) => Drive = d;
    public Drive Drive { get; }
    /// <summary>Null = not checked yet.</summary>
    public Finding? Finding { get; set; }
    public DateTime? Since { get; set; }
    public DateTime? LastOk { get; set; }
    public Problem Told { get; set; }
    public bool Checking { get; set; }
    public Problem Problem => Finding?.Problem ?? Problem.None;
    /// <summary>Waits for the user, because trying the same password again can lock the account.</summary>
    public bool Paused => Doctor.IsSignIn(Problem);
}

public sealed record Message(string Title, string Text, string? Letter);

/// <summary>Checks the drives and decides when to tell the user. Runs on the window thread; only the checks themselves run in the background.</summary>
public sealed class Watcher
{
    readonly INetwork _net;
    readonly Func<DateTime> _now;
    readonly Settings _settings;
    public List<DriveState> States { get; } = new();
    public event Action? Changed;
    public TimeSpan Limit { get; set; } = TimeSpan.FromSeconds(40);

    public Watcher(INetwork net, Settings settings, Func<DateTime> now) { _net = net; _settings = settings; _now = now; Sync(); }

    /// <summary>Follows the list in the settings.</summary>
    public void Sync()
    {
        States.RemoveAll(s => !_settings.Drives.Contains(s.Drive));
        foreach (var d in _settings.Drives.Where(d => States.All(s => s.Drive != d))) States.Add(new DriveState(d));
        States.Sort((a, b) => string.CompareOrdinal(a.Drive.Letter, b.Drive.Letter));
    }

    public DriveState? Find(string letter) => States.FirstOrDefault(s => s.Drive.Letter == letter);

    /// <summary>The round that runs by itself: only watched drives, and never one that waits for a password.</summary>
    public Task RoundAsync() => CheckAsync(States.Where(s => s.Drive.Mode == Mode.Watch && !s.Paused), _settings.Reconnect);

    List<DriveState>? _run;
    /// <summary>How far the check of several drives is, for the bar at the top. Null when there is nothing to show.</summary>
    public (int Done, int Total)? Progress => _run is { } r ? (r.Count(s => !s.Checking), r.Count) : null;
    /// <summary>The bar stays full for a moment, otherwise a quick check is only a flash.</summary>
    public TimeSpan Linger { get; set; } = TimeSpan.FromMilliseconds(1200);

    /// <summary>A check the user should see, unlike the rounds that run by themselves.</summary>
    public async Task CheckVisiblyAsync(IEnumerable<DriveState> which, bool connect)
    {
        var run = which.ToList();
        if (run.Count == 0) return;
        _run = run;
        await CheckAsync(run, connect);
        await Task.Delay(Linger);
        if (_run != run) return; // a newer check took over the bar
        _run = null;
        Changed?.Invoke();
    }

    /// <param name="connect">Also connect letters that are missing.</param>
    public async Task CheckAsync(IEnumerable<DriveState> which, bool connect)
    {
        var todo = which.Where(s => !s.Checking).ToList();
        if (todo.Count == 0) return;
        foreach (var s in todo) s.Checking = true;
        Changed?.Invoke();
        await Task.WhenAll(todo.GroupBy(s => s.Drive.Host.ToLowerInvariant()).Select(g => CheckServerAsync(g.ToList(), connect)));
    }

    /// <summary>One server at a time, one drive after the other: after a rejected password the other drives are not tried.</summary>
    async Task CheckServerAsync(List<DriveState> drives, bool connect)
    {
        Finding? rejected = null;
        foreach (var s in drives)
        {
            if (rejected != null) { s.Checking = false; Take(s, rejected); continue; }
            // A copy, because the user can change the drive during the check.
            var copy = new Drive { Letter = s.Drive.Letter, Name = s.Drive.Name, Path = s.Drive.Path, Mode = s.Drive.Mode, External = s.Drive.External };
            var work = Task.Factory.StartNew(() => Doctor.Check(copy, _net, connect), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            bool late = await Task.WhenAny(work, Task.Delay(Limit)) != work;
            if (late)
            {
                Take(s, new Finding(Problem.TooSlow, 0, 3));
                try { await work; } catch (Exception) { } // Windows can hang for minutes; do not start a second check on top of it
                s.Checking = false;
                Changed?.Invoke();
                continue;
            }
            Finding f;
            try { f = await work; } catch (Exception e) { f = new Finding(Problem.Unknown, e.HResult & 0xFFFF, 3); }
            s.Checking = false;
            Take(s, f);
            if (Doctor.IsSignIn(f.Problem)) rejected = f;
        }
    }

    public void Take(DriveState s, Finding f)
    {
        var before = s.Problem;
        s.Finding = f;
        if (f.Problem == Problem.None) { s.LastOk = _now(); s.Since = null; }
        else s.Since ??= _now();
        if (before != f.Problem) Store.Log($"{s.Drive.Letter}: {s.Drive.Path}  {(f.Problem == Problem.None ? "OK" : f.Problem)}{(f.Code != 0 ? $" (error {f.Code})" : "")}");
        Changed?.Invoke();
    }

    /// <summary>
    /// Messages that should be shown now. A problem that needs the user is told right away, others only after a while,
    /// and each problem once. Drives on the same server with the same problem share one message.
    /// </summary>
    public List<Message> Due()
    {
        var list = new List<Message>();
        var watched = States.Where(s => s.Drive.Mode == Mode.Watch).ToList();
        var bad = watched.Where(s => s.Problem != Problem.None && s.Told != s.Problem &&
            (Doctor.NeedsUser(s.Problem) || s.Told == Problem.None && _now() - s.Since >= TimeSpan.FromMinutes(_settings.NotifyMinutes))).ToList();
        foreach (var g in bad.GroupBy(s => (s.Problem, Host: s.Problem == Problem.NoNetwork ? "" : s.Drive.Host.ToLowerInvariant())))
        {
            var first = g.First();
            var names = string.Join(", ", g.Select(s => $"{s.Drive.Name} ({s.Drive.Letter}:)"));
            var title = $"{names}: {Doctor.Title(first.Problem)}";
            var text = Doctor.Why(first.Finding!, first.Drive) + " " + Doctor.Advice(first.Finding!, first.Drive, true);
            // Windows cuts titles off after 63 letters.
            list.Add(title.Length <= 63 ? new(title, text, first.Drive.Letter) : new(Doctor.Title(first.Problem), names + ". " + text, first.Drive.Letter));
            foreach (var s in g) s.Told = s.Problem;
        }
        var back = watched.Where(s => s.Problem == Problem.None && s.Told != Problem.None).ToList();
        if (back.Count > 0)
        {
            list.Add(new(L.T("Working again"), string.Join(", ", back.Select(s => $"{s.Drive.Name} ({s.Drive.Letter}:)")), null));
            foreach (var s in back) s.Told = Problem.None;
        }
        return list;
    }

    // ---- What the user asks for. These run in the background. ----

    /// <summary>Connects a new share, or an existing one with a new account. Saves the password only after it worked.</summary>
    public static Finding Connect(INetwork net, Settings settings, Drive d, string? user, string? password, IEnumerable<string> dropFirst)
    {
        var use = net.LetterUse(d.Letter);
        if (use.Length > 0 && !use.TrimEnd('\\').Equals(d.Path, StringComparison.OrdinalIgnoreCase)) return new(Problem.LetterTaken, 85, 4, use == "*" ? "" : use);
        if (Doctor.Reach(d.Host, net) is { } unreachable) return unreachable;
        foreach (var letter in dropFirst) net.Unmap(letter, true);
        int code = net.Map(d.Letter, d.Path, user, password);
        if (code == 0 && net.Open(d.Path) is var open and not 0) { net.Unmap(d.Letter, true); code = open; }
        if (code != 0)
        {
            var f = Doctor.FromCode(code);
            // Without an account of its own, a refusal simply means: sign in.
            return user is null && f.Problem is (Problem.WrongPassword or Problem.NoPermission) ? f with { Problem = Problem.SignInNeeded } : f;
        }
        if (user != null && password != null && net.SaveAccount(d.Host, user, password))
            lock (settings.SavedAccounts) if (!settings.SavedAccounts.Contains(d.Host, StringComparer.OrdinalIgnoreCase)) settings.SavedAccounts.Add(d.Host);
        net.SetLabel(d.Letter, d.Path, d.Name);
        return Finding.Fine;
    }

    /// <summary>Returns false when files are still open.</summary>
    public static bool Disconnect(INetwork net, Drive d, bool force)
    {
        if (d.External) return true; // only leaves the list
        var use = net.LetterUse(d.Letter);
        if (use.Length > 0 && !use.TrimEnd('\\').Equals(d.Path, StringComparison.OrdinalIgnoreCase)) return true; // the letter belongs to something else by now
        return net.Unmap(d.Letter, force) is not (2401 or 2402 or 2404);
    }
}
