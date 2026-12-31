using System.Net;

namespace ShareManager;

public enum Problem
{
    None, NoNetwork, NameNotFound, ServerOffline, SharingOff, SignInNeeded, WrongPassword, PasswordExpired, AccountLocked, AccountDisabled, SignInNotAllowed,
    NoCompanyServer, NoPermission, ShareMissing, OtherAccount, GuestBlocked, OldProtocol, NotSigned, ClockWrong, Full, LetterTaken, LetterMissing, Dropped, TooSlow, Unknown
}

/// <summary>What is wrong with a share, and what the checks saw.</summary>
/// <param name="Code">Windows error number, 0 when there is none.</param>
/// <param name="Step">How far it came: 0 = network, 1 = name, 2 = server answers, 3 = share opens, 4 = drive letter, 5 = everything works.</param>
public sealed record Finding(Problem Problem, int Code = 0, int Step = 5, string Detail = "", bool FarAway = false)
{
    public static readonly Finding Fine = new(Problem.None);
}

/// <summary>Finds out why a share does not work, one step at a time: network, name, server, share, letter.</summary>
public static class Doctor
{
    /// <summary>Trying again with the same password can lock the account, so the app waits for the user.</summary>
    public static bool IsSignIn(Problem p) => p is Problem.SignInNeeded or Problem.WrongPassword or Problem.PasswordExpired or Problem.AccountLocked or Problem.AccountDisabled or Problem.SignInNotAllowed;

    /// <summary>These do not go away by waiting.</summary>
    public static bool NeedsUser(Problem p) => IsSignIn(p) || p is Problem.NoPermission or Problem.ShareMissing or Problem.OtherAccount or Problem.GuestBlocked or Problem.OldProtocol
        or Problem.NotSigned or Problem.ClockWrong or Problem.LetterTaken or Problem.Full;

    /// <summary>Is a new password the way out?</summary>
    public static bool AsksPassword(Problem p) => p is Problem.SignInNeeded or Problem.WrongPassword or Problem.PasswordExpired or Problem.GuestBlocked;

    /// <param name="connect">Also connect the drive letter when it is missing.</param>
    public static Finding Check(Drive d, INetwork net, bool connect)
    {
        connect &= !d.External;
        var use = net.LetterUse(d.Letter);
        if (use.Length > 0 && !SamePath(use, d.Path)) return new(Problem.LetterTaken, 85, 4, use == "*" ? "" : use);

        if (Reach(d.Host, net) is { } unreachable) return unreachable;

        int code = net.Open(d.Path);
        if (code != 0) return FromCode(code);

        if (use.Length == 0)
        {
            if (!connect) return new(Problem.LetterMissing, 0, 4);
            code = net.Map(d.Letter, d.Path, null, null);
            if (code != 0) return FromCode(code) with { Step = 4 };
            net.SetLabel(d.Letter, d.Path, d.Name);
            Store.Log($"{d.Letter}: {d.Path}  connected again");
        }
        else if (net.Open(d.Letter + ":") is var stale and not 0)
        {
            // The share works but the letter is stuck, for example after sleep.
            if (!connect) return new(Problem.LetterMissing, stale, 4);
            net.Unmap(d.Letter, false);
            code = net.Map(d.Letter, d.Path, null, null);
            if (code != 0) return FromCode(code) with { Step = 4 };
            Store.Log($"{d.Letter}: {d.Path}  connected again (was stuck)");
        }
        return net.Free(d.Path) is < 50_000_000 ? new(Problem.Full, 112, 5) : Finding.Fine;
    }

    /// <summary>Null when the server answers.</summary>
    public static Finding? Reach(string host, INetwork net)
    {
        bool local = host.Equals("localhost", StringComparison.OrdinalIgnoreCase);
        if (!local && !net.HasNetwork()) return new(Problem.NoNetwork, 0, 0);
        var ips = net.Resolve(host);
        if (ips.Length == 0) return new(Problem.NameNotFound, 0, 1);
        bool refused = false;
        foreach (var ip in ips)
            switch (net.Probe(ip)) { case Port.Open: return null; case Port.Refused: refused = true; break; }
        bool far = !ips.Any(net.IsNearby);
        return refused || ips.Any(net.Ping) ? new(Problem.SharingOff, 0, 2, ips[0].ToString(), far) : new(Problem.ServerOffline, 0, 2, ips[0].ToString(), far);
    }

    static bool SamePath(string a, string b) => a.TrimEnd('\\').Equals(b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    /// <summary>Turns a Windows error number into a reason. The server answered already when this is used.</summary>
    public static Finding FromCode(int code) => new(code switch
    {
        86 or 1326 or 2202 => Problem.WrongPassword,
        1330 or 1907 => Problem.PasswordExpired,
        1909 => Problem.AccountLocked,
        1331 or 1793 => Problem.AccountDisabled,
        1327 or 1328 or 1329 or 1385 => Problem.SignInNotAllowed,
        1311 or 1355 or 1786 or 1787 or 1788 or 1789 or 1792 => Problem.NoCompanyServer,
        1244 or 1312 or 1223 or 2138 => Problem.SignInNeeded,
        5 or 65 => Problem.NoPermission,
        3 or 67 or 2310 => Problem.ShareMissing,
        1219 => Problem.OtherAccount,
        1272 => Problem.GuestBlocked,
        384 => Problem.OldProtocol,
        unchecked((int)0x80090006) => Problem.NotSigned,
        1398 => Problem.ClockWrong,
        85 or 1202 => Problem.LetterTaken,
        51 or 53 or 54 or 55 or 58 or 59 or 64 or 121 or 1203 or 1222 or 1225 or 1231 or 1232 or 1236 => Problem.Dropped,
        _ => Problem.Unknown,
    }, code, 3);

    // ---- Words ----

    public static string Title(Problem p) => p switch
    {
        Problem.None => L.T("Connected"),
        Problem.NoNetwork => L.T("This PC is offline"),
        Problem.NameNotFound => L.T("Server name not found"),
        Problem.ServerOffline => L.T("Server doesn't answer"),
        Problem.SharingOff => L.T("File sharing is off"),
        Problem.SignInNeeded => L.T("Sign-in needed"),
        Problem.WrongPassword => L.T("Password rejected"),
        Problem.PasswordExpired => L.T("Password expired"),
        Problem.AccountLocked => L.T("Account locked"),
        Problem.AccountDisabled => L.T("Account turned off"),
        Problem.SignInNotAllowed => L.T("Sign-in not allowed"),
        Problem.NoCompanyServer => L.T("Sign-in server not found"),
        Problem.NoPermission => L.T("No permission"),
        Problem.ShareMissing => L.T("Share is gone"),
        Problem.OtherAccount => L.T("Two accounts at once"),
        Problem.GuestBlocked => L.T("Guest access blocked"),
        Problem.OldProtocol => L.T("Device is too old"),
        Problem.NotSigned => L.T("Connection not secure"),
        Problem.ClockWrong => L.T("Clock is wrong"),
        Problem.Full => L.T("Share is full"),
        Problem.LetterTaken => L.T("Drive letter in use"),
        Problem.LetterMissing => L.T("Not connected"),
        Problem.Dropped => L.T("Connection dropped"),
        Problem.TooSlow => L.T("Server is very slow"),
        _ => L.T("Unknown problem"),
    };

    /// <summary>What is going on, in words for someone who does not work in IT.</summary>
    public static string Why(Finding f, Drive d)
    {
        var h = d.Host;
        return f.Problem switch
        {
            Problem.None => L.T("Everything works."),
            Problem.NoNetwork => L.T("This PC has no network connection, so none of your shares can be reached."),
            Problem.NameNotFound => L.F("Your network doesn't know a device called {0}. The name may have changed, or you are on a different network than usual.", h),
            Problem.ServerOffline => L.F(f.FarAway ? "{0} doesn't answer. It is on another network, so you may need a VPN connection first." : "{0} doesn't answer at all. It is probably turned off or not connected to the network.", h),
            Problem.SharingOff => L.F("{0} is on, but its file sharing doesn't answer. Sharing may be turned off, or a firewall blocks it.", h),
            Problem.SignInNeeded => L.F("{0} wants a user name and password before it opens this share.", h),
            Problem.WrongPassword => L.F("{0} is online, but doesn't accept the user name or password. The password was probably changed.", h),
            Problem.PasswordExpired => L.F("The password of your account on {0} is too old and must be changed.", h),
            Problem.AccountLocked => L.F("Your account on {0} is locked, usually after too many wrong passwords.", h),
            Problem.AccountDisabled => L.F("Your account on {0} is turned off or has expired.", h),
            Problem.SignInNotAllowed => L.F("{0} knows your account, but doesn't let it sign in here. Often the account has no password, or may only be used at certain times.", h),
            Problem.NoCompanyServer => L.T("The server that checks your work account can't be reached. This is common when you are not at the office."),
            Problem.NoPermission => L.F("You are signed in to {0}, but your account may not open this share.", h),
            Problem.ShareMissing => L.F("{0} works, but this share is no longer there. It may have been renamed or removed.", h),
            Problem.OtherAccount => L.F("This PC is already signed in to {0} with another account. Windows allows only one account per server at a time.", h),
            Problem.GuestBlocked => L.F("{0} doesn't know this account and wants to let you in as a guest, without a password. Windows blocks that, because a guest connection isn't protected.", h),
            Problem.OldProtocol => L.F("{0} only speaks an old version of file sharing (SMB 1) that Windows blocks because it isn't safe.", h),
            Problem.NotSigned => L.F("{0} can't prove that nobody changes the data on the way (SMB signing). Windows requires that.", h),
            Problem.ClockWrong => L.F("The clock of this PC and the clock of {0} differ too much, so signing in fails.", h),
            Problem.Full => L.F("The share works, but there is almost no space left on {0}. Saving files will fail.", h),
            Problem.LetterTaken => f.Detail.Length > 0 ? L.F("{0}: is already used for {1}.", d.Letter, f.Detail) : L.F("{0}: is already used by another disk, for example a USB stick.", d.Letter),
            Problem.LetterMissing => L.F("The share works, but {0}: is not connected on this PC.", d.Letter),
            Problem.Dropped => L.F("{0} answers, but breaks off the connection. It may be starting up, very busy, or the network is unstable.", h),
            Problem.TooSlow => L.F("{0} answers, but opening the share takes too long. The server or the network is probably very busy.", h),
            _ => L.F("Windows can't open the share and gives error {0}: {1}", f.Code, WindowsNetwork.Message(f.Code)),
        };
    }

    /// <summary>What the user can do about it.</summary>
    public static string Advice(Finding f, Drive d, bool watching) => f.Problem switch
    {
        Problem.LetterTaken when d.External => L.T("Remove it from this list and add it again."),
        Problem.NameNotFound when d.External => L.T("Check that you are on the right network or VPN."),
        Problem.Dropped or Problem.TooSlow when d.External => L.T("Wait a few minutes and try again."),
        _ when d.External && (IsSignIn(f.Problem) || f.Problem is Problem.LetterMissing or Problem.ShareMissing or Problem.OtherAccount or Problem.GuestBlocked or Problem.NoPermission) => L.T("Your organisation or a script connects this drive. Sign out of Windows and in again. If that doesn't help, ask your administrator."),
        Problem.None => "",
        Problem.NoNetwork => L.T("Check the Wi-Fi or the network cable."),
        Problem.NameNotFound => L.T("Check that you are on the right network or VPN. If the server got a new name, disconnect this drive and add it again."),
        Problem.ServerOffline => f.FarAway ? L.T("Start your VPN and try again.") : L.T("Check that it is turned on. Restarting it often helps."),
        Problem.SharingOff => L.T("Wait a few minutes if the device just started. Otherwise turn file sharing on at that device, or ask its administrator."),
        Problem.SignInNeeded or Problem.WrongPassword => L.T("Type the current password here."),
        Problem.PasswordExpired => L.T("Change your password first, then type the new one here."),
        Problem.AccountLocked => L.T("Wait half an hour or ask the administrator to unlock it. The app doesn't try again by itself, so it isn't locked for longer."),
        Problem.AccountDisabled or Problem.SignInNotAllowed or Problem.NoPermission => L.T("Ask the administrator of the server to change this."),
        Problem.NoCompanyServer => L.T("Start your VPN and try again."),
        Problem.ShareMissing => L.T("Ask what the new name is, then disconnect this drive and add it again."),
        Problem.OtherAccount => L.T("Disconnect the other drives to this server, or sign out of Windows and in again."),
        Problem.GuestBlocked => L.T("Sign in with a user account of the device itself. If it has none yet, create one there first, with a password."),
        Problem.OldProtocol => L.T("Look for an update of the device, or turn on SMB 2 or newer in its settings. If that isn't possible, replace it."),
        Problem.NotSigned => L.T("Look for an update of the device, or turn on SMB signing in its settings."),
        Problem.ClockWrong => L.T("Set the date and time of both devices to automatic."),
        Problem.Full => L.T("Delete files you no longer need, or ask for more space."),
        Problem.LetterTaken => L.T("Choose another letter for this share, or free the letter."),
        Problem.LetterMissing => L.T("Press Try again to connect it."),
        Problem.Dropped or Problem.TooSlow => watching ? L.T("The app keeps trying by itself.") : L.T("Wait a few minutes and try again."),
        _ => L.T("Try again. If it stays, give this error number to your administrator."),
    };
}
