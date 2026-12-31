using System.Globalization;

namespace ShareManager;

/// <summary>
/// Texts in the chosen language. The English text in the code is the key; the translations are in texts.txt.
/// A missing translation shows the English text. The self-test checks that nothing is missing.
/// </summary>
public static class L
{
    public const string FollowWindows = "system";

    /// <summary>The only list of languages; the names are in their own language on purpose.</summary>
    public static readonly (string Code, string Name, string Culture)[] Languages =
    {
        ("nl", "Nederlands", "nl-NL"), ("en", "English (UK)", "en-GB"), ("en-US", "English (US)", "en-US"),
        ("de", "Deutsch", "de-DE"), ("fr", "Français", "fr-FR"), ("es", "Español", "es-ES"),
    };

    static readonly Dictionary<string, Dictionary<string, string>> Maps = Read();
    static Dictionary<string, string> _map = new();

    public static string Code { get; private set; } = "en";
    public static CultureInfo Culture => CultureInfo.GetCultureInfo(Languages.First(l => l.Code == Code).Culture);
    /// <summary>Texts that were asked for but have no translation (for the self-test).</summary>
    public static readonly HashSet<string> Missing = new();
    public static IReadOnlyDictionary<string, string> Texts(string code) => Maps[code];

    public static string Resolve(string? setting)
    {
        if (Languages.Any(l => l.Code == setting)) return setting!;
        var windows = CultureInfo.InstalledUICulture.Name == "" ? CultureInfo.CurrentUICulture : CultureInfo.CurrentUICulture;
        if (Languages.Any(l => l.Code == windows.Name)) return windows.Name;
        return Languages.Any(l => l.Code == windows.TwoLetterISOLanguageName) ? windows.TwoLetterISOLanguageName : "en";
    }

    public static void Set(string? setting) { Code = Resolve(setting); _map = Maps[Code]; }

    public static string T(string english)
    {
        if (_map.TryGetValue(english, out var text)) return text;
        if (Code is not ("en" or "en-US")) Missing.Add(Code + ": " + english);
        return english;
    }

    /// <summary>Text with values filled in: L.F("Connect as {0}", letter).</summary>
    public static string F(string english, params object[] values)
    {
        try { return string.Format(Culture, T(english), values); }
        catch (FormatException) { return string.Format(Culture, english, values); }
    }

    /// <summary>
    /// texts.txt: a block per text, separated by an empty line. First the English text, then lines "nl ...", "de ...", "fr ...", "es ...".
    /// "us ..." is only there when American English differs.
    /// </summary>
    static Dictionary<string, Dictionary<string, string>> Read()
    {
        var maps = Languages.ToDictionary(l => l.Code, _ => new Dictionary<string, string>());
        using var s = typeof(L).Assembly.GetManifestResourceStream("texts.txt")!;
        using var r = new StreamReader(s);
        string? key = null;
        while (r.ReadLine() is { } line)
        {
            if (line.Length == 0) { key = null; continue; }
            if (key is null) { key = line; continue; }
            var code = line[..2] == "us" ? "en-US" : line[..2];
            maps[code][key] = line[3..];
        }
        return maps;
    }
}
