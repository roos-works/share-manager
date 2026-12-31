using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;

namespace ShareManager;

/// <summary>
/// Installs the app for this user only, so no administrator is needed: a copy of the exe, a shortcut in the Start menu
/// and an entry in Windows under Installed apps. In a test run everything lands next to the test folder instead.
/// </summary>
internal static class Installer
{
    const string Name = "Roos Works Share Manager";
    public const string UninstallArgument = "--uninstall", AfterArgument = "--after", FirstArgument = "--first";

    static string InstallFolder => Store.IsTestRun ? Store.Folder + " installed" : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", Name);
    public static string InstalledExe => Path.Combine(InstallFolder, Name + ".exe");
    static string Shortcut => Store.IsTestRun ? Store.Folder + " shortcut.lnk" : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name + ".lnk");
    static string Registered => Store.IsTestRun ? @"Software\RoosWorksShareManagerTest\" + Path.GetFileName(Store.Folder) + @"\" : @"Software\Microsoft\Windows\CurrentVersion\";
    static string RunKey => Registered + "Run";
    static string UninstallKey => Registered + @"Uninstall\" + Name;

    /// <summary>Is this the installed copy, and not the downloaded one?</summary>
    public static bool IsInstalledCopy => string.Equals(Environment.ProcessPath, InstalledExe, StringComparison.OrdinalIgnoreCase);

    static bool IsExpected(Exception e) => e is IOException or UnauthorizedAccessException or System.Security.SecurityException or COMException or System.ComponentModel.Win32Exception;

    /// <summary>Returns null when it worked, otherwise what went wrong.</summary>
    public static string? Install()
    {
        try
        {
            Directory.CreateDirectory(InstallFolder);
            if (!IsInstalledCopy && !(File.Exists(InstalledExe) && VersionOf(InstalledExe) > VersionOf(Environment.ProcessPath!)))
            {
                // First a new file, then swap: a full disk never leaves half an exe.
                var temp = InstalledExe + ".new";
                File.WriteAllBytes(temp, File.ReadAllBytes(Environment.ProcessPath!));
                File.Move(temp, InstalledExe, true);
            }
            MakeShortcut();
            Register();
            return null;
        }
        catch (Exception e) when (IsExpected(e)) { return e.Message; }
    }

    static Version VersionOf(string exe) => Version.TryParse(FileVersionInfo.GetVersionInfo(exe).FileVersion, out var v) ? v : new();

    /// <summary>The entry under Installed apps. Also done at every start, because an update changes the version.</summary>
    public static void Register()
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(UninstallKey);
            k.SetValue("DisplayName", Name);
            k.SetValue("DisplayVersion", App.Version);
            k.SetValue("Publisher", "Roos Works");
            k.SetValue("DisplayIcon", InstalledExe);
            k.SetValue("InstallLocation", InstallFolder);
            k.SetValue("URLInfoAbout", Updater.HomePage);
            k.SetValue("UninstallString", $"\"{InstalledExe}\" {UninstallArgument}");
            k.SetValue("QuietUninstallString", $"\"{InstalledExe}\" {UninstallArgument} --quiet");
            k.SetValue("EstimatedSize", (int)(new FileInfo(InstalledExe).Length / 1024), RegistryValueKind.DWord);
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
        catch (Exception e) when (IsExpected(e)) { Store.Log("Installed apps entry: " + e.Message); }
    }

    /// <summary>Starts the installed copy, which waits until this one has closed. False when Windows refuses.</summary>
    public static bool StartInstalled(bool first = false)
    {
        var start = new ProcessStartInfo(InstalledExe) { UseShellExecute = false, ArgumentList = { AfterArgument, Environment.ProcessId.ToString() } };
        if (first) start.ArgumentList.Add(FirstArgument); // then it asks about drives that are already there
        try { Process.Start(start); return true; }
        catch (Exception e) when (IsExpected(e)) { Store.Log("Start installed copy: " + e.Message); return false; }
    }

    public static void WaitFor(string[] args)
    {
        int i = Array.IndexOf(args, AfterArgument);
        if (i < 0 || i + 1 >= args.Length || !int.TryParse(args[i + 1], out int id)) return;
        try { using var p = Process.GetProcessById(id); p.WaitForExit(20000); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { } // already closed
    }

    // ---- Start with Windows ----

    public static bool StartsWithWindows
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue(Name) != null; }
        set => SetStart(value ? Environment.ProcessPath : null);
    }

    public static void SetStart(string? exe)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey, true) ?? (exe is null ? null : Registry.CurrentUser.CreateSubKey(RunKey));
            if (exe != null) k?.SetValue(Name, $"\"{exe}\" --tray"); else k?.DeleteValue(Name, false);
        }
        catch (Exception e) when (IsExpected(e)) { Store.Log("Start with Windows: " + e.Message); }
    }

    // ---- Uninstall ----

    /// <summary>Started by Windows from Installed apps. Network drives stay as they are.</summary>
    public static void Uninstall(string id, bool quiet)
    {
        if (!quiet && MessageBox.Show(L.T("Remove Share Manager from this PC? Your settings and the list in the app are deleted. Connected network drives stay in Windows."), Name, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        // Ask the running app to stop, and wait until it has.
        using (var stop = new EventWaitHandle(false, EventResetMode.AutoReset, id + ".Quit"))
        using (var single = new Mutex(false, id))
        {
            bool free;
            try
            {
                free = single.WaitOne(0);
                if (!free) { stop.Set(); free = single.WaitOne(20000); }
            }
            catch (AbandonedMutexException) { free = true; }
            if (!free) { if (!quiet) MessageBox.Show(L.T("Share Manager is still running. Close it and try again."), Name, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        }

        SetStart(null);
        void Try(Action a) { try { a(); } catch (Exception e) when (IsExpected(e)) { } }
        Try(() => File.Delete(Shortcut));
        Try(() => Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false));
        Try(() => Directory.Delete(Store.Folder, true));
        if (!quiet) MessageBox.Show(L.T("Share Manager has been removed."), Name, MessageBoxButton.OK, MessageBoxImage.Information);
        // A running exe can't be deleted, but it can be moved. Windows cleans up the temporary folder.
        if (IsInstalledCopy) Try(() => File.Move(InstalledExe, Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Updater.TempPrefix + Guid.NewGuid().ToString("N"))).FullName, Name + ".exe")));
        else Try(() => File.Delete(InstalledExe));
        Try(() => Directory.Delete(InstallFolder)); // only when empty
    }

    // ---- The shortcut ----

    static void MakeShortcut()
    {
        var link = (IShellLink)new ShellLink();
        link.SetPath(InstalledExe);
        link.SetWorkingDirectory(InstallFolder);
        link.SetIconLocation(InstalledExe, 0);
        ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Save(Shortcut, true);
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }

    // The order of these is fixed by Windows; the ones the app doesn't use are only place holders.
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLink
    {
        void GetPath(); void GetIDList(); void SetIDList(); void GetDescription(); void SetDescription(); void GetWorkingDirectory();
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);
        void GetArguments(); void SetArguments(); void GetHotkey(); void SetHotkey(); void GetShowCmd(); void SetShowCmd(); void GetIconLocation();
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string file, int index);
        void SetRelativePath(); void Resolve();
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}
