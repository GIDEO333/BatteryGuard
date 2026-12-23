using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using BatteryGuard.Core;
using BatteryGuard.Core.Ui;

namespace BatteryGuard.Tray;

/// <summary>Owns the tray icon, polling loop and the lifetime of the window.</summary>
public sealed class TrayApp : ApplicationContext
{
    private const string ShowEventName = @"Local\BatteryGuard-Tray-Show";

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    private readonly string _pipe;
    private readonly string _historyFolder;
    private readonly DispatcherWindow _dispatcher;
    private readonly EventWaitHandle _showEvent;
    private readonly RegisteredWaitHandle _showWait;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly CancellationTokenSource _cts = new();
    private readonly NotifyIcon _notify;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _fullItem;
    private readonly ToolStripMenuItem _toggleItem;
    private readonly Task _loop;

    private GuardReply? _reply;
    private bool _onAc;
    private MainForm? _form;
    private Icon? _icon;
    private IntPtr _iconHandle;
    private string _iconKey = "";
    private int _version;
    private bool _disposed;

    public event Action<GuardReply?>? StatusChanged;

    public TrayApp(string pipe, string historyFolder, bool show)
    {
        _pipe = pipe;
        _historyFolder = historyFolder;

        _dispatcher = new DispatcherWindow();
        _ = _dispatcher.Handle;
        _dispatcher.TaskbarCreated += RestoreTrayIcon;
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _showWait = ThreadPool.RegisterWaitForSingleObject(_showEvent,
            (_, _) => PostUi(ShowWindow), null, Timeout.Infinite, executeOnlyOnce: false);

        _menu = new ContextMenuStrip
        {
            Renderer = new SolidMenuRenderer(),
            BackColor = Theme.GroundSolid,
            ForeColor = Theme.Ink,
            ShowImageMargin = false,
            ShowCheckMargin = false,
            DropShadowEnabled = false,
            Padding = new Padding(0),
        };
        var openItem = new ToolStripMenuItem("Open BatteryGuard");
        _fullItem = new ToolStripMenuItem("Charge to 100% once");
        _toggleItem = new ToolStripMenuItem("Turn protection off");
        var closeItem = new ToolStripMenuItem("Close tray icon");
        openItem.Click += (_, _) => ShowWindow();
        _fullItem.Click += async (_, _) => await SendModeFromTrayAsync("fullOnce");
        _toggleItem.Click += async (_, _) => await SendModeFromTrayAsync(_reply?.Mode == GuardMode.Off ? "protect" : "off");
        closeItem.Click += (_, _) => ExitThread();
        _menu.Items.AddRange(new ToolStripItem[] { openItem, _fullItem, _toggleItem, closeItem });

        _notify = new NotifyIcon
        {
            ContextMenuStrip = _menu,
            Visible = true,
            Text = "BatteryGuard",
        };
        _notify.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) ToggleWindow();
        };

        _onAc = PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online;
        UpdateTrayVisuals();
        _loop = Task.Run(LoopAsync);
        if (show) PostUi(ShowWindow);
    }

    public GuardReply? Reply => _reply;
    public bool OnAc => _onAc;

    private static System.Windows.Forms.PowerLineStatus PowerLineStatus =>
        SystemInformation.PowerStatus.PowerLineStatus;

    public void RequestRefresh()
    {
        if (_disposed) return;
        try { _wake.Release(); }
        catch (SemaphoreFullException) { }
        catch (ObjectDisposedException) { }
    }

    public async Task RefreshNowAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(true);
        try
        {
            if (_disposed) return;
            int version = _version;
            GuardReply? reply = await PipeClient.SendAsync("{\"cmd\":\"status\"}", _pipe).ConfigureAwait(true);
            if (version == _version && !_disposed) ApplyStatusOnUi(reply);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<GuardReply?> SendCommandAsync(string json)
    {
        Interlocked.Increment(ref _version);
        await _gate.WaitAsync().ConfigureAwait(true);
        try
        {
            if (_disposed) return null;
            int version = _version;
            GuardReply? command = await PipeClient.SendAsync(json, _pipe).ConfigureAwait(true);
            GuardReply? status = command is null
                ? null
                : await PipeClient.SendAsync("{\"cmd\":\"status\"}", _pipe).ConfigureAwait(true);
            if (version == _version && !_disposed) ApplyStatusOnUi(status ?? command);
            return command;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task SendModeFromTrayAsync(string mode)
    {
        try { await SendCommandAsync(UiCommand.Mode(mode)); }
        catch (ObjectDisposedException) { }
    }

    private async Task LoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try { await RefreshNowAsync().ConfigureAwait(false); }
            catch (ObjectDisposedException) { break; }
            catch (Exception e) when (e is IOException or OperationCanceledException) { }
            int delay = _form is not null ? 5000 : 30000;
            try
            {
                await _wake.WaitAsync(delay, _cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
        }
    }

    private void ApplyStatusOnUi(GuardReply? reply)
    {
        if (_dispatcher.InvokeRequired)
        {
            try { _dispatcher.Invoke(() => ApplyStatusUi(reply)); }
            catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException) { }
        }
        else ApplyStatusUi(reply);
    }

    private void ApplyStatusUi(GuardReply? reply)
    {
        if (_disposed) return;
        _reply = reply;
        _onAc = PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online;
        UpdateTrayVisuals();
        StatusChanged?.Invoke(reply);
    }

    private void PostUi(Action action)
    {
        if (_disposed) return;
        try
        {
            if (_dispatcher.InvokeRequired) _dispatcher.BeginInvoke(action);
            else action();
        }
        catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException) { }
    }

    private void ToggleWindow()
    {
        if (_form is not null) CloseWindow();
        else ShowWindow();
    }

    private void ShowWindow()
    {
        if (_disposed) return;
        if (_form is not null && !_form.IsDisposed)
        {
            if (!_form.Visible) _form.Show();
            BringForward(_form);
            RequestRefresh();
            return;
        }
        var form = new MainForm(this, _historyFolder);
        form.FormClosed += (_, _) =>
        {
            if (ReferenceEquals(_form, form)) _form = null;
        };
        _form = form;
        form.Show();
        BringForward(form);
        RequestRefresh();
    }

    private static void BringForward(MainForm form)
    {
        form.TopMost = true;
        form.TopMost = false;
        form.BringToFront();
        form.Activate();
        SetForegroundWindow(form.Handle);
    }

    private void CloseWindow()
    {
        MainForm? form = _form;
        _form = null;
        if (form is null) return;
        form.Close();
        form.Dispose();
    }

    private void UpdateTrayVisuals()
    {
        StatusView view = StatusText.For(_reply, _onAc);
        string title = "BatteryGuard: " + view.Title;
        if (title.Length > 63) title = title[..62] + "…";
        if (_notify.Text != title) _notify.Text = title;

        string label = _reply?.Soc is int soc ? soc.ToString(CultureInfo.InvariantCulture) : "--";
        Color background = Theme.ToneColor(view.Tone);
        string key = label + "|" + background.ToArgb().ToString(CultureInfo.InvariantCulture);
        if (key != _iconKey)
        {
            _iconKey = key;
            SetTrayIcon(label, background);
        }
        string toggle = _reply?.Mode == GuardMode.Off ? "Turn protection on" : "Turn protection off";
        if (_toggleItem.Text != toggle) _toggleItem.Text = toggle;
        _fullItem.Text = "Charge to 100% once";
    }

    private void SetTrayIcon(string label, Color background)
    {
        using var bitmap = new Bitmap(32, 32, PixelFormat.Format32bppPArgb);
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using var path = new GraphicsPath();
            const float r = 6f;
            path.AddArc(0, 0, r * 2, r * 2, 180, 90);
            path.AddArc(32 - r * 2, 0, r * 2, r * 2, 270, 90);
            path.AddArc(32 - r * 2, 32 - r * 2, r * 2, r * 2, 0, 90);
            path.AddArc(0, 32 - r * 2, r * 2, r * 2, 90, 90);
            path.CloseFigure();
            using var fill = new SolidBrush(background);
            g.FillPath(fill, path);
            float size = label.Length >= 3 ? 12f : label.Length == 2 && label == "--" ? 15f : 18f;
            using var font = Theme.Bold(size);
            using var ink = new SolidBrush(Theme.GroundSolid);
            using var format = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
            };
            g.DrawString(label, font, ink, new RectangleF(0, 1, 32, 32), format);
        }
        IntPtr handle = bitmap.GetHicon();
        Icon icon = Icon.FromHandle(handle);
        Icon? oldIcon = _icon;
        IntPtr oldHandle = _iconHandle;
        _icon = icon;
        _iconHandle = handle;
        _notify.Icon = icon;
        oldIcon?.Dispose();
        if (oldHandle != IntPtr.Zero) DestroyIcon(oldHandle);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            _cts.Cancel();
            try { _showWait.Unregister(null); }
            catch (ObjectDisposedException) { }
            _showEvent.Dispose();
            MainForm? form = _form;
            _form = null;
            if (form is not null)
            {
                try { form.Close(); } catch (ObjectDisposedException) { }
                form.Dispose();
            }
            _notify.Visible = false;
            _notify.Dispose();
            _menu.Dispose();
            if (_icon is not null)
            {
                _icon.Dispose();
                _icon = null;
            }
            if (_iconHandle != IntPtr.Zero)
            {
                DestroyIcon(_iconHandle);
                _iconHandle = IntPtr.Zero;
            }
            _dispatcher.Dispose();
        }
        base.Dispose(disposing);
    }
    private void RestoreTrayIcon()
    {
        if (_disposed) return;
        try
        {
            _notify.Visible = false;
            _notify.Visible = true;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }
}

/// <summary>Hidden window that hears Explorer's TaskbarCreated broadcast.</summary>
internal sealed class DispatcherWindow : Control
{
    private readonly int _taskbarCreated;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string name);

    public event Action? TaskbarCreated;

    public DispatcherWindow() => _taskbarCreated = RegisterWindowMessage("TaskbarCreated");

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (_taskbarCreated != 0 && m.Msg == _taskbarCreated) TaskbarCreated?.Invoke();
    }
}

/// <summary>Tray menu drawn with solid colours only.</summary>
internal sealed class SolidMenuRenderer : ToolStripProfessionalRenderer
{
    public SolidMenuRenderer() : base(new ProfessionalColorTable()) => RoundedEdges = false;

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var brush = new SolidBrush(Theme.GroundSolid);
        e.Graphics.FillRectangle(brush, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var pen = new Pen(Theme.MenuBorder);
        Rectangle r = e.AffectedBounds;
        r.Width = Math.Max(0, r.Width - 1);
        r.Height = Math.Max(0, r.Height - 1);
        e.Graphics.DrawRectangle(pen, r);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        using var brush = new SolidBrush(e.Item.Selected ? Theme.MenuSelect : Theme.GroundSolid);
        e.Graphics.FillRectangle(brush, new Rectangle(Point.Empty, e.Item.Size));
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? Theme.Ink : Theme.InkSoft;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
}
