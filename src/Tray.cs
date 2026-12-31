using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace ShareManager;

/// <summary>The icon next to the clock. It gets a yellow dot when a watched drive has a problem.</summary>
public sealed class Tray : IDisposable
{
    readonly App _app;
    readonly Forms.NotifyIcon _icon;
    readonly Drawing.Icon _fine, _warn;
    string? _letter;

    public Tray(App app)
    {
        _app = app;
        using var file = Application.GetResourceStream(new Uri("pack://application:,,,/app.ico")).Stream;
        _fine = new Drawing.Icon(file, Forms.SystemInformation.SmallIconSize);
        _warn = WithDot(_fine);
        _icon = new Forms.NotifyIcon { Icon = _fine, Visible = true };
        _icon.MouseUp += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) _app.ShowMain(null);
            else if (e.Button == Forms.MouseButtons.Right) OpenMenu();
        };
        _icon.BalloonTipClicked += (_, _) => _app.ShowMain(_letter);
        Refresh();
    }

    static Drawing.Icon WithDot(Drawing.Icon icon)
    {
        using var b = icon.ToBitmap();
        using (var g = Drawing.Graphics.FromImage(b))
        {
            float s = b.Width * .5f;
            g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.FillEllipse(Drawing.Brushes.Black, b.Width - s - 1, b.Height - s - 1, s + 1, s + 1);
            using var yellow = new Drawing.SolidBrush(Drawing.Color.FromArgb(255, 194, 77));
            g.FillEllipse(yellow, b.Width - s, b.Height - s, s - 1, s - 1);
        }
        return Drawing.Icon.FromHandle(b.GetHicon()); // one per run, freed when the app ends
    }

    public void Refresh()
    {
        int bad = _app.Watcher.States.Count(s => s.Drive.Mode == Mode.Watch && s.Problem != Problem.None);
        var text = "Share Manager: " + (bad == 0 ? L.T("everything is connected") : L.F("{0} not working", bad));
        if (_icon.Text != text) _icon.Text = text;
        var icon = bad == 0 ? _fine : _warn;
        if (_icon.Icon != icon) _icon.Icon = icon;
    }

    public void Notify(Message m)
    {
        _letter = m.Letter;
        var text = m.Text;
        if (text.Length > 250) text = text[..text.LastIndexOf(' ', 248)] + "…";
        _icon.ShowBalloonTip(8000, m.Title, text, Forms.ToolTipIcon.None);
    }

    void OpenMenu()
    {
        var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        void Add(string text, Action run) { var i = new MenuItem { Header = text }; i.Click += (_, _) => run(); menu.Items.Add(i); }
        Add(L.T("Open Share Manager"), () => _app.ShowMain(null));
        Add(L.T("Check all drives now"), _app.CheckAll);
        Add(L.T("Exit (stops watching)"), _app.Quit);
        // Without this the menu stays open when you click somewhere else.
        menu.Opened += (_, _) => { if (PresentationSource.FromVisual(menu) is HwndSource h) SetForegroundWindow(h.Handle); };
        menu.IsOpen = true;
    }

    public void Dispose() { _icon.Visible = false; _icon.Dispose(); }

    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
}
