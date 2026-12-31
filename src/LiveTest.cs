namespace ShareManager;

/// <summary>--live \\server\share: connects a real share, breaks it, lets the watcher repair it and removes it again. Result in live.txt in the settings folder.</summary>
static class LiveTest
{
    public static async Task<int> RunAsync(string path)
    {
        L.Set("en");
        Store.IsTestRun = true;
        if (!Address.TryParse(path, out var host, out var share) || share.Length == 0) return 2;
        var lines = new List<string>();
        int failed = 0;
        void Check(string name, bool ok, object? got) { lines.Add($"{(ok ? "ok   " : "FAIL ")} {name}  ({got})"); if (!ok) failed++; }
        var net = new WindowsNetwork();
        var letter = "ZYXWVUT".Select(c => c.ToString()).First(l => net.LetterUse(l) == "" && !Directory.Exists(l + @":\"));
        var d = new Drive { Letter = letter, Path = Address.Join(host, share), Name = "Live test" };
        var s = new Settings { Drives = { d } };
        try
        {
            var f = Watcher.Connect(net, s, d, null, null, Array.Empty<string>());
            Check("connect", f.Problem == Problem.None && Directory.Exists(letter + @":\"), f);
            Check("letter leads to the share", net.LetterUse(letter).Equals(d.Path, StringComparison.OrdinalIgnoreCase), net.LetterUse(letter));
            Check("Windows remembers it, with its name", WindowsNetwork.Remembered().Any(x => x.Letter == letter && x.Name == "Live test"), string.Join(",", WindowsNetwork.Remembered().Select(x => x.Letter + x.Path + x.Name)));
            var w = new Watcher(net, s, () => DateTime.UtcNow);
            await w.RoundAsync();
            Check("watcher: fine", w.States[0].Finding == Finding.Fine, w.States[0].Finding);
            net.Unmap(letter, true);
            Check("broken on purpose", net.LetterUse(letter) == "", net.LetterUse(letter));
            await w.RoundAsync();
            Check("watcher connected it again", w.States[0].Finding == Finding.Fine && net.LetterUse(letter) != "", w.States[0].Finding);
            var other = new Drive { Letter = letter, Path = Address.Join(host, "something-else") };
            Check("letter in use is noticed", Doctor.Check(other, net, true).Problem == Problem.LetterTaken, Doctor.Check(other, net, true));
            Check("C: is seen as a disk", net.LetterUse("C") == "*", net.LetterUse("C"));
            int wrong = net.SignIn(host, "sharemanager-no-such-user", "x");
            Check("wrong account is explained", Doctor.FromCode(wrong).Problem is Problem.WrongPassword or Problem.OtherAccount, wrong);
            const string target = "sharemanager-self-test";
            Check("save account", net.SaveAccount(target, "someone", "x") && net.AccountName(target) == "someone", net.AccountName(target));
            net.ForgetAccount(target);
            Check("forget account", net.AccountName(target) == "", net.AccountName(target));
        }
        finally
        {
            Check("disconnect", Watcher.Disconnect(net, d, false) && net.LetterUse(letter) == "" && WindowsNetwork.Remembered().All(x => x.Letter != letter), net.LetterUse(letter));
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\MountPoints2\" + d.Path.Replace('\\', '#'), false);
            Directory.CreateDirectory(Store.Folder);
            File.WriteAllLines(Path.Combine(Store.Folder, "live.txt"), lines);
        }
        return failed;
    }
}
