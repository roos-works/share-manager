using System.ComponentModel;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ShareManager;

public enum Port { Open, Refused, Silent }

/// <summary>Everything the app asks from Windows and the network. The self-test uses a pretend version.</summary>
public interface INetwork
{
    bool HasNetwork();
    /// <summary>Empty when no device with this name is found.</summary>
    IPAddress[] Resolve(string host);
    Port Probe(IPAddress ip);
    bool Ping(IPAddress ip);
    bool IsNearby(IPAddress ip);
    /// <summary>Tries to list a folder. 0 = works, else the Windows error number.</summary>
    int Open(string path);
    /// <summary>Free bytes for this user, or null when unknown.</summary>
    long? Free(string path);
    /// <summary>"" = letter not in use, "*" = a disk of this PC, else the share behind the letter.</summary>
    string LetterUse(string letter);
    int Map(string letter, string path, string? user, string? password);
    int Unmap(string letter, bool force);
    int ListShares(string host, bool hidden, List<string> shares);
    int SignIn(string host, string user, string password);
    bool SaveAccount(string host, string user, string password);
    /// <summary>The user name Windows saved for this server, or "".</summary>
    string AccountName(string host);
    void ForgetAccount(string host);
    void SetLabel(string letter, string path, string name);
}

/// <summary>The real thing: the Windows functions behind "net use".</summary>
public sealed class WindowsNetwork : INetwork
{
    public bool HasNetwork() => NetworkInterface.GetIsNetworkAvailable();

    public IPAddress[] Resolve(string host)
    {
        if (IPAddress.TryParse(host, out var ip)) return new[] { ip };
        try
        {
            var task = Dns.GetHostAddressesAsync(host);
            return task.Wait(TimeSpan.FromSeconds(6)) ? task.Result.OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).Take(4).ToArray() : Array.Empty<IPAddress>();
        }
        catch (Exception e) when (e is AggregateException or SocketException or ArgumentException) { return Array.Empty<IPAddress>(); }
    }

    public Port Probe(IPAddress ip) => ProbeAsync(ip, 3000).GetAwaiter().GetResult();

    /// <summary>Is anyone answering on port 445, the door for file sharing?</summary>
    public static async Task<Port> ProbeAsync(IPAddress ip, int milliseconds)
    {
        using var socket = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        using var stop = new CancellationTokenSource(milliseconds);
        try { await socket.ConnectAsync(new IPEndPoint(ip, 445), stop.Token).ConfigureAwait(false); return Port.Open; }
        catch (OperationCanceledException) { return Port.Silent; }
        catch (SocketException e) { return e.SocketErrorCode == SocketError.ConnectionRefused ? Port.Refused : Port.Silent; }
    }

    public bool Ping(IPAddress ip)
    {
        try { using var p = new Ping(); return p.Send(ip, 1500).Status == IPStatus.Success; }
        catch (Exception e) when (e is PingException or InvalidOperationException) { return false; }
    }

    public bool IsNearby(IPAddress ip) => ip.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(ip) || Own().Any(o => Same(o.Ip, ip, o.Prefix));

    /// <summary>The IPv4 addresses of this PC, on network cards that are in use.</summary>
    public static List<(IPAddress Ip, int Prefix, bool Gateway)> Own()
    {
        var list = new List<(IPAddress, int, bool)>();
        try
        {
            foreach (var card in NetworkInterface.GetAllNetworkInterfaces().Where(c => c.OperationalStatus == OperationalStatus.Up && c.NetworkInterfaceType != NetworkInterfaceType.Loopback))
            {
                var p = card.GetIPProperties();
                bool gateway = p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                foreach (var a in p.UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)) list.Add((a.Address, a.PrefixLength, gateway));
            }
        }
        catch (NetworkInformationException) { }
        return list;
    }

    static uint Number(IPAddress ip) { var b = ip.GetAddressBytes(); return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]); }
    static bool Same(IPAddress a, IPAddress b, int prefix) => prefix is > 0 and <= 32 && (Number(a) ^ Number(b)) >> (32 - prefix) == 0;

    public int Open(string path)
    {
        var handle = FindFirstFileW(path.TrimEnd('\\') + @"\*", out _);
        if (handle != new IntPtr(-1)) { FindClose(handle); return 0; }
        int code = Marshal.GetLastWin32Error();
        return code is 2 or 18 ? 0 : code; // an empty share has nothing to list, and that is fine
    }

    public long? Free(string path) => GetDiskFreeSpaceExW(path.TrimEnd('\\') + @"\", out var free, out var total, out _) && total > 0 ? (long)Math.Min(free, long.MaxValue) : null;

    public string LetterUse(string letter)
    {
        int size = 1024;
        var name = new char[size];
        if (WNetGetConnectionW(letter + ":", name, ref size) == 0) return new string(name).TrimEnd('\0').Split('\0')[0];
        uint type = GetDriveTypeW(letter + @":\");
        return type is 0 or 1 or 4 ? "" : "*"; // 1 = nothing there; 4 = remembered but not connected: free to connect again
    }

    public int Map(string letter, string path, string? user, string? password)
    {
        var r = new NetResource { Type = 1, LocalName = letter + ":", RemoteName = path };
        return WNetAddConnection2W(ref r, password, user, 1); // 1 = Windows remembers the drive after a restart
    }

    public int Unmap(string letter, bool force)
    {
        int code = WNetCancelConnection2W(letter + ":", 1, force);
        return code == 2250 ? 0 : code; // was not connected
    }

    public int SignIn(string host, string user, string password)
    {
        var r = new NetResource { Type = 0, RemoteName = $@"\\{host}\IPC$" };
        return WNetAddConnection2W(ref r, password, user, 4); // 4 = temporary
    }

    public int ListShares(string host, bool hidden, List<string> shares)
    {
        int resume = 0;
        int code = NetShareEnum($@"\\{host}", 1, out var buffer, -1, out int read, out _, ref resume);
        try
        {
            if (code is not (0 or 234))
            {
                // Asking for the list hides some reasons: a blocked guest looks like "not found" (53). Opening the server tells the real one.
                int real = Open($@"\\{host}\IPC$");
                return real is 0 or 87 ? code : real; // 87 = it opens, but there are no files in it
            }
            int size = Marshal.SizeOf<ShareInfo>();
            for (int i = 0; i < read; i++)
            {
                var info = Marshal.PtrToStructure<ShareInfo>(buffer + i * size);
                if ((info.Type & 0xFF) != 0 || string.IsNullOrEmpty(info.Name)) continue; // only folders, no printers
                if (!hidden && (info.Name.EndsWith('$') || info.Type < 0)) continue;
                shares.Add(info.Name);
            }
            shares.Sort(StringComparer.CurrentCultureIgnoreCase);
            return 0;
        }
        finally { if (buffer != IntPtr.Zero) NetApiBufferFree(buffer); }
    }

    public bool SaveAccount(string host, string user, string password)
    {
        var blob = Marshal.StringToCoTaskMemUni(password);
        try
        {
            var c = new Credential { Type = 2, TargetName = host, UserName = user, Blob = blob, BlobSize = password.Length * 2, Persist = 2, Comment = "Roos Works Share Manager" };
            return CredWriteW(ref c, 0);
        }
        finally { Marshal.ZeroFreeCoTaskMemUnicode(blob); }
    }

    public string AccountName(string host)
    {
        if (!CredReadW(host, 2, 0, out var p)) return "";
        try { return Marshal.PtrToStructure<Credential>(p).UserName ?? ""; }
        finally { CredFree(p); }
    }

    public void ForgetAccount(string host) => CredDeleteW(host, 2, 0);

    /// <summary>The name Explorer shows for the drive.</summary>
    public void SetLabel(string letter, string path, string name)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\MountPoints2\" + path.Replace('\\', '#'));
            key.SetValue("_LabelFromReg", name);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException) { return; }
        var root = Marshal.StringToCoTaskMemUni(letter + @":\");
        SHChangeNotify(0x100, 0x1005, root, IntPtr.Zero); // tells Explorer that this drive is there, with its new name
        SHChangeNotify(0x20000, 0x1005, root, root);
        Marshal.FreeCoTaskMem(root);
    }

    /// <summary>Network drives Windows remembers, also those made without this app.</summary>
    public static List<Drive> Remembered()
    {
        var list = new List<Drive>();
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey("Network");
            foreach (var letter in root?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                using var key = root!.OpenSubKey(letter);
                if (key?.GetValue("RemotePath") is not string path) continue;
                list.Add(new Drive { Letter = letter, Path = path, Name = Label(path), Mode = Mode.Once });
            }
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException) { }
        return Store.Clean(list);
    }

    /// <summary>Every network drive on this PC: the ones Windows reconnects itself, and temporary ones from a login script or group policy.</summary>
    public static List<Drive> Existing()
    {
        var list = Remembered();
        var net = new WindowsNetwork();
        for (char c = 'D'; c <= 'Z'; c++)
        {
            var letter = c.ToString();
            if (list.Any(d => d.Letter == letter)) continue;
            var path = net.LetterUse(letter);
            // \\tsclient is a disk of the PC that controls this one over Remote Desktop, not a share.
            if (path.StartsWith(@"\\") && !path.StartsWith(@"\\tsclient\", StringComparison.OrdinalIgnoreCase)) list.Add(new Drive { Letter = letter, Path = path, Name = Label(path), External = true });
        }
        return Store.Clean(list).OrderBy(d => d.Letter).ToList();
    }

    static string Label(string path)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\MountPoints2\" + path.Replace('\\', '#'));
            return k?.GetValue("_LabelFromReg") as string ?? "";
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException) { return ""; }
    }

    /// <summary>What Windows itself says about an error number.</summary>
    public static string Message(int code) => new Win32Exception(code).Message;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NetResource { public int Scope, Type, DisplayType, Usage; public string? LocalName, RemoteName, Comment, Provider; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ShareInfo { public string Name; public int Type; public string Remark; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Credential
    {
        public int Flags, Type; public string TargetName; public string? Comment; public long LastWritten;
        public int BlobSize; public IntPtr Blob; public int Persist, AttributeCount; public IntPtr Attributes; public string? TargetAlias; public string UserName;
    }

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)] static extern int WNetAddConnection2W(ref NetResource r, string? password, string? user, int flags);
    [DllImport("mpr.dll", CharSet = CharSet.Unicode)] static extern int WNetCancelConnection2W(string name, int flags, bool force);
    [DllImport("mpr.dll", CharSet = CharSet.Unicode)] static extern int WNetGetConnectionW(string local, [Out] char[] remote, ref int length);
    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)] static extern int NetShareEnum(string server, int level, out IntPtr buffer, int max, out int read, out int total, ref int resume);
    [DllImport("netapi32.dll")] static extern int NetApiBufferFree(IntPtr buffer);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CredWriteW(ref Credential c, int flags);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CredDeleteW(string target, int type, int flags);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CredReadW(string target, int type, int flags, out IntPtr credential);
    [DllImport("advapi32.dll")] static extern void CredFree(IntPtr p);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr FindFirstFileW(string name, out FindData data);
    [DllImport("kernel32.dll")] static extern bool FindClose(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern uint GetDriveTypeW(string root);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool GetDiskFreeSpaceExW(string path, out ulong free, out ulong total, out ulong allFree);
    [DllImport("shell32.dll")] static extern void SHChangeNotify(int what, int flags, IntPtr a, IntPtr b);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct FindData { public int Attributes; public long Created, Accessed, Written; public int SizeHigh, SizeLow, R0, R1; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string Short; }
}

/// <summary>Looks for devices that share files. Only knocks on port 445 and only when the user asks.</summary>
public static class Scanner
{
    /// <summary>The network of this PC, at most 1024 addresses; bigger networks are cut to the part around this PC.</summary>
    public static string OwnRange()
    {
        var own = WindowsNetwork.Own().Where(o => !o.Ip.ToString().StartsWith("169.254.")).OrderByDescending(o => o.Gateway).ToList();
        return own.Count == 0 ? "" : Network($"{own[0].Ip}/{(own[0].Prefix is >= 22 and <= 30 ? own[0].Prefix : 24)}");
    }

    /// <summary>The way a range is written: 192.168.1.77/24 becomes 192.168.1.0/24. Anything that is not a range stays as it is.</summary>
    public static string Network(string range)
    {
        if (Addresses(range) is not { Count: > 0 } all) return range;
        var b = all[0].GetAddressBytes(); // the first device, one above the network address
        b[3]--;
        return $"{new IPAddress(b)}/{range.Split('/')[1].Trim()}";
    }

    /// <summary>Reads "192.168.1.0/24". Empty when it is not a range of 4 to 1024 addresses.</summary>
    public static List<IPAddress> Addresses(string range)
    {
        var list = new List<IPAddress>();
        var parts = range.Trim().Split('/');
        if (parts.Length != 2 || parts[0].Count(c => c == '.') != 3 || !IPAddress.TryParse(parts[0], out var ip) || ip.AddressFamily != AddressFamily.InterNetwork) return list;
        if (!int.TryParse(parts[1], out int prefix) || prefix is < 22 or > 30) return list;
        var b = ip.GetAddressBytes();
        uint size = 1u << (32 - prefix), first = (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]) & ~(size - 1);
        for (uint i = 1; i < size - 1; i++) { uint n = first + i; list.Add(new IPAddress(new[] { (byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n })); }
        return list;
    }

    public static async Task RunAsync(string range, Action<double> progress, Action<string, IPAddress> found, CancellationToken stop)
    {
        var own = WindowsNetwork.Own().Select(o => o.Ip).ToHashSet();
        var all = Addresses(range).Where(a => !own.Contains(a)).ToList();
        using var room = new SemaphoreSlim(48);
        int done = 0;
        await Task.WhenAll(all.Select(async ip =>
        {
            await room.WaitAsync(stop);
            try
            {
                if (await WindowsNetwork.ProbeAsync(ip, 900) == Port.Open) found(await NameAsync(ip), ip);
                progress(Interlocked.Increment(ref done) / (double)all.Count);
            }
            finally { room.Release(); }
        }));
    }

    /// <summary>
    /// Windows keeps an account per name, so \\\\nas and \\\\192.168.1.5 are two servers to it. A device that is already in use here keeps the name it is used with.
    /// </summary>
    /// <param name="known">Names in use on this PC that lead to the same address, the best one first.</param>
    public static string BestName(string found, IReadOnlyCollection<string> known)
    {
        static bool Number(string h) => IPAddress.TryParse(h, out _);
        if (known.Contains(found, StringComparer.OrdinalIgnoreCase)) return found;
        // Two different names stay as they are: a domain name also leads to a domain controller.
        return known.FirstOrDefault(k => Number(found) || Number(k) || k.Split('.')[0].Equals(found.Split('.')[0], StringComparison.OrdinalIgnoreCase)) ?? found;
    }

    /// <summary>The name of a device. Only used when that name leads back to the same address; otherwise the address itself.</summary>
    static async Task<string> NameAsync(IPAddress ip)
    {
        try
        {
            var full = (await Dns.GetHostEntryAsync(ip.ToString()).WaitAsync(TimeSpan.FromSeconds(5))).HostName;
            foreach (var name in new[] { full.Split('.')[0], full }.Distinct())
                if (Address.IsHost(name) && !IPAddress.TryParse(name, out _) && (await Dns.GetHostAddressesAsync(name).WaitAsync(TimeSpan.FromSeconds(3))).Contains(ip)) return name;
        }
        catch (Exception e) when (e is SocketException or TimeoutException or ArgumentException) { }
        return ip.ToString();
    }
}
