using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Clipt;

sealed class HotkeyWindow : NativeWindow, IDisposable
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    public event Action? Pressed;

    public HotkeyWindow() => CreateHandle(new CreateParams());

    public bool Register(uint mods, uint vk) => RegisterHotKey(Handle, 1, mods, vk);

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312) Pressed?.Invoke(); // WM_HOTKEY
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        UnregisterHotKey(Handle, 1);
        DestroyHandle();
    }
}

sealed class TrayApp : ApplicationContext
{
    readonly Settings _s = Settings.Load();
    readonly Recorder _rec;
    readonly NotifyIcon _tray;
    readonly HotkeyWindow _hk = new();
    readonly ToolStripMenuItem _toggle;
    readonly System.Windows.Forms.Timer _boot = new() { Interval = 300 };
    readonly Control _ui = new();
    string? _lastClip;
    bool _busy;

    public TrayApp()
    {
        _ = _ui.Handle; // create the handle so BeginInvoke works from other threads
        _rec = new Recorder(_s);
        _rec.Stopped += () => _ui.BeginInvoke(() =>
        {
            SetStatus(false);
            _tray!.ShowBalloonTip(4000, "Clipt", "Recording stopped unexpectedly. See log.txt in %AppData%\\Clipt.", ToolTipIcon.Warning);
        });

        var menu = new ContextMenuStrip();
        menu.Items.Add($"Save last {_s.BufferSeconds}s", null, async (_, _) => await SaveAsync());
        _toggle = new ToolStripMenuItem("Pause recording", null, async (_, _) => await ToggleAsync());
        menu.Items.Add(_toggle);
        menu.Items.Add("Open clips folder", null, (_, _) => OpenFolder());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => Quit());

        _tray = new NotifyIcon
        {
            Icon = MakeIcon(),
            Visible = true,
            ContextMenuStrip = menu,
            Text = "Clipt - starting..."
        };
        _tray.DoubleClick += async (_, _) => await SaveAsync();
        _tray.BalloonTipClicked += (_, _) =>
        {
            if (_lastClip != null && File.Exists(_lastClip))
                Process.Start("explorer.exe", $"/select,\"{_lastClip}\"");
        };

        _hk.Pressed += async () => await SaveAsync();

        _boot.Tick += async (_, _) =>
        {
            _boot.Stop();
            if (!_hk.Register(_s.HotkeyMods, _s.HotkeyVk))
                _tray.ShowBalloonTip(4000, "Clipt", "Hotkey is already in use by another app. Change it in settings.json.", ToolTipIcon.Warning);
            await StartAsync();
        };
        _boot.Start();
    }

    async Task StartAsync()
    {
        _tray.Text = "Clipt - starting...";
        bool ok = await _rec.StartAsync();
        SetStatus(ok);
        if (!ok)
            _tray.ShowBalloonTip(5000, "Clipt", "Could not start recording. See log.txt in %AppData%\\Clipt.", ToolTipIcon.Error);
    }

    async Task ToggleAsync()
    {
        if (_rec.IsRecording) { _rec.Stop(); SetStatus(false); }
        else await StartAsync();
    }

    async Task SaveAsync()
    {
        if (_busy) return;
        if (!_rec.IsRecording)
        {
            _tray.ShowBalloonTip(2500, "Clipt", "Not recording right now.", ToolTipIcon.Info);
            return;
        }
        _busy = true;
        try
        {
            var path = await _rec.SaveClipAsync();
            if (path == null)
            {
                _tray.ShowBalloonTip(3000, "Clipt", "Couldn't save the clip yet. Try again in a few seconds.", ToolTipIcon.Warning);
                return;
            }
            _lastClip = path;
            System.Media.SystemSounds.Asterisk.Play();
            _tray.ShowBalloonTip(3000, "Clip saved", Path.GetFileName(path), ToolTipIcon.Info);
        }
        finally { _busy = false; }
    }

    void SetStatus(bool recording)
    {
        _tray.Text = recording ? $"Clipt - recording ({_rec.ActiveEncoder})" : "Clipt - not recording";
        _toggle.Text = recording ? "Pause recording" : "Start recording";
    }

    void OpenFolder()
    {
        Directory.CreateDirectory(_s.OutputDir);
        Process.Start("explorer.exe", $"\"{_s.OutputDir}\"");
    }

    void Quit()
    {
        _boot.Dispose();
        _hk.Dispose();
        _rec.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        ExitThread();
    }

    static Icon MakeIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var purple = new SolidBrush(Color.FromArgb(124, 92, 255));
            g.FillEllipse(purple, 1, 1, 30, 30);
            g.FillPolygon(Brushes.White, new[] { new Point(12, 9), new Point(12, 23), new Point(24, 16) });
        }
        return Icon.FromHandle(bmp.GetHicon());
    }
}
