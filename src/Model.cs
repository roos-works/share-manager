using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ShareManager;

public enum Mode { Watch, Once }

/// <summary>Ask: the user has not chosen yet, also after an update from a version without this choice.</summary>
public enum Setup { Ask, Portable, Installed }

/// <summary>One share with its name and drive letter, as the user set it up.</summary>
public sealed class Drive
{
    public string Letter { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>\\server\share, sometimes with folders behind it.</summary>
    public string Path { get; set; } = "";
    public Mode Mode { get; set; } = Mode.Watch;
    /// <summary>Connected by the organisation or a script: the app only watches it, and never connects or removes it.</summary>
    public bool External { get; set; }

    [JsonIgnore] public string Host => Path.TrimStart('\\').Split('\\')[0];
}

public sealed class Settings
{
    /// <summary>False until the first-start questions are answered.</summary>
    public bool Welcomed { get; set; }
    public Setup Setup { get; set; }
    /// <summary>Installed only: stay next to the clock after the window closes.</summary>
    public bool Background { get; set; } = true;
    public bool Advanced { get; set; }
    public string Language { get; set; } = L.FollowWindows;
    public bool Reconnect { get; set; } = true;
    public int NotifyMinutes { get; set; } = 5;
    public int CheckSeconds { get; set; } = 60;
    public bool ToldAboutTray { get; set; }
    /// <summary>The version the tray message was about, so it comes once.</summary>
    public string ToldUpdate { get; set; } = "";
    /// <summary>Servers whose password this app put in Windows Credential Manager. Never the password itself.</summary>
    public List<string> SavedAccounts { get; set; } = new();
    public List<Drive> Drives { get; set; } = new();
}

/// <summary>Reads \\server\share in the ways people type or paste it.</summary>
public static partial class Address
{
    [GeneratedRegex(@"^[A-Za-z0-9_](?:[A-Za-z0-9._\-]{0,253}[A-Za-z0-9_])?$")] private static partial Regex HostRule();
    static readonly char[] Forbidden = "\"/:|<>+=;,?*[]".ToCharArray();

    public static bool IsHost(string s) => HostRule().IsMatch(s);

    /// <summary>Share is empty when only a server was typed.</summary>
    public static bool TryParse(string? text, out string host, out string share)
    {
        host = share = "";
        var t = (text ?? "").Trim().Trim('"');
        foreach (var start in new[] { "smb://", "file://", "cifs://" })
            if (t.StartsWith(start, StringComparison.OrdinalIgnoreCase)) t = Uri.UnescapeDataString(t[start.Length..]);
        if (t.Length is 0 or > 400) return false;
        var parts = t.Replace('/', '\\').Split('\\', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim()).ToArray();
        if (parts.Length == 0 || !IsHost(parts[0])) return false;
        if (parts.Skip(1).Any(p => p.Length == 0 || p.Trim('.').Length == 0 || p.IndexOfAny(Forbidden) >= 0 || p.Any(char.IsControl))) return false;
        host = parts[0];
        share = string.Join('\\', parts.Skip(1));
        return true;
    }

    public static string Join(string host, string share) => $@"\\{host}\{share}";
}

/// <summary>Settings and event log in %APPDATA%. With SHAREMANAGER_TEST_ROOT set, everything stays in that folder and Windows is not changed.</summary>
public static class Store
{
    static readonly string? TestFolder = Environment.GetEnvironmentVariable("SHAREMANAGER_TEST_ROOT");
    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    public static bool IsTestRun { get; set; } = !string.IsNullOrEmpty(TestFolder);
    public static string Folder { get; set; } = !string.IsNullOrEmpty(TestFolder) ? TestFolder
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Roos Works Share Manager");
    /// <summary>Tests can replace the internet by a server on this PC; any other address is ignored.</summary>
    public static Uri? TestServer { get; } = IsTestRun && Uri.TryCreate(Environment.GetEnvironmentVariable("SHAREMANAGER_TEST_SERVER"), UriKind.Absolute, out var u) && u.IsLoopback ? u : null;
    static string SettingsFile => Path.Combine(Folder, "settings.json");
    public static string LogFile => Path.Combine(Folder, "events.log");

    public static Settings Load()
    {
        Settings s;
        try { s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsFile), Json) ?? new(); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { s = new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            // Damaged: keep a copy, so the list is not lost when the next save overwrites it.
            try { File.Copy(SettingsFile, SettingsFile + ".damaged", true); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
            s = new();
        }
        s.Drives = Clean(s.Drives);
        s.SavedAccounts ??= new();
        s.NotifyMinutes = Math.Clamp(s.NotifyMinutes, 1, 60);
        s.CheckSeconds = Math.Clamp(s.CheckSeconds, 30, 3600);
        return s;
    }

    /// <summary>Only drives that make sense: files can be edited by hand or come from someone else.</summary>
    public static List<Drive> Clean(IEnumerable<Drive?>? drives)
    {
        var good = new List<Drive>();
        foreach (var d in drives ?? Array.Empty<Drive?>())
        {
            if (d is null || !Address.TryParse(d.Path, out var host, out var share) || share.Length == 0) continue;
            var letter = (d.Letter ?? "").Trim().TrimEnd(':').ToUpperInvariant();
            if (letter.Length != 1 || letter[0] < 'D' || letter[0] > 'Z' || good.Any(g => g.Letter == letter)) continue;
            good.Add(new Drive { Letter = letter, Path = Address.Join(host, share), Name = CleanName(d.Name, share), Mode = Enum.IsDefined(d.Mode) ? d.Mode : Mode.Watch, External = d.External });
        }
        return good;
    }

    public static string CleanName(string? name, string share)
    {
        var n = new string((name ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (n.Length == 0) { n = share.Split('\\')[^1]; n = char.ToUpperInvariant(n[0]) + n[1..]; }
        return n.Length > 60 ? n[..60] : n;
    }

    public static void Save(Settings s) => Write(() =>
    {
        // First a new file, then swap: a power cut never leaves half a file.
        var temp = SettingsFile + ".new";
        File.WriteAllText(temp, JsonSerializer.Serialize(s, Json));
        File.Move(temp, SettingsFile, true);
    });

    public static void Log(string text) => Write(() =>
    {
        if (new FileInfo(LogFile) is { Exists: true, Length: > 500_000 }) File.Move(LogFile, LogFile + ".old", true);
        File.AppendAllText(LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {text}{Environment.NewLine}");
    });

    static void Write(Action write)
    {
        // Several servers are checked at the same time; one writes at a time.
        try { lock (Json) { Directory.CreateDirectory(Folder); write(); } }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>Export and import of the list. A file never holds user names or passwords.</summary>
public static class Transfer
{
    sealed class Content { public string App { get; set; } = ""; public int Format { get; set; } public List<Drive?>? Drives { get; set; } }

    public static void Export(string file, IEnumerable<Drive> drives) =>
        File.WriteAllText(file, JsonSerializer.Serialize(new Content { App = "Roos Works Share Manager", Format = 1, Drives = drives.ToList<Drive?>() }, Store.Json));

    /// <summary>Null when this is not a file from this app.</summary>
    public static List<Drive>? Import(string file)
    {
        try
        {
            if (new FileInfo(file).Length > 1_000_000) return null;
            var c = JsonSerializer.Deserialize<Content>(File.ReadAllText(file), Store.Json);
            if (c is not { App: "Roos Works Share Manager", Drives: not null }) return null;
            var list = Store.Clean(c.Drives);
            foreach (var d in list) d.External = false; // true on that PC, but not here
            return list;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }
}
