using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using BatteryGuard.Core;
using BatteryGuard.Core.Ui;
using WinScreen = System.Windows.Forms.Screen;

namespace BatteryGuard.Tray;

/// <summary>The borderless terminal-style window. Created on open and disposed on close.</summary>
public sealed class MainForm : Form
{
    private const int WsExLayered = 0x00080000;
    private const int WmNcLeftButtonDown = 0x00A1;
    private const int WmExitSizeMove = 0x0232;
    private const int HtCaption = 2;

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    private readonly TrayApp _app;
    private readonly string _historyFolder;
    private readonly string _positionPath;
    private readonly System.Windows.Forms.Timer _debounceTimer = new() { Interval = 400 };
    private readonly System.Windows.Forms.Timer _historyTimer = new() { Interval = 60000 };
    private readonly System.Windows.Forms.Timer _repeatTimer = new() { Interval = 400 };

    private ScreenState _state;
    private Bitmap? _canvas;
    private Backdrop.LayeredSurface? _surface;
    private bool _solid = true;
    private GuardReply? _reply;
    private bool _onAc;
    private bool _history;
    private int _historyHours = 24;
    private HistoryBar[] _bars = new HistoryBar[HistoryReader.Bars];
    private int _row = 1;
    private int _start = 55;
    private int _stop = 65;
    private string _input = "";
    private int _caret;
    private bool _inputFocused;
    private string _message = "";
    private string? _hover;
    private bool _localDirty;
    private int _editGeneration;
    private int _historyVersion;
    private string? _pressedId;
    private string? _repeatId;

    public MainForm(TrayApp app, string historyFolder)
    {
        _app = app;
        _historyFolder = historyFolder;
        _positionPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BatteryGuard", "window.txt");

        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        MaximizeBox = false;
        MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.None;
        Text = "BatteryGuard";
        using (Icon? appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath))
            if (appIcon is not null) Icon = (Icon)appIcon.Clone();
        BackColor = Theme.GroundSolid;
        KeyPreview = true;
        ClientSize = Screen.Size;
        AccessibleName = "BatteryGuard";
        AccessibleRole = AccessibleRole.Client;
        AccessibleDescription = "Battery charge control window";

        _reply = app.Reply;
        _onAc = app.OnAc;
        LoadLimits(_reply);
        _state = BuildState();

        app.StatusChanged += OnAppStatus;
        _debounceTimer.Tick += OnDebounceTick;
        _historyTimer.Tick += OnHistoryTick;
        _repeatTimer.Tick += OnRepeatTick;
    }

    internal ScreenState CurrentState => _state;
    internal float ScaleFactor => DeviceDpi / 96f;

    internal void InvokeAccessible(string id) => ClickControl(id);

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= WsExLayered;
            return cp;
        }
    }

    protected override AccessibleObject CreateAccessibilityInstance() => new ScreenAccessibleObject(this);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        bool blur = Backdrop.CanUseTransparency() && Backdrop.EnableBlur(Handle);
        _solid = !blur;
        ApplyScale();
        LoadPosition();
        _state = BuildState();
        Render();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Render();
        Activate();
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnPaint(PaintEventArgs e) { }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplyScale();
        ClampToScreen();
        Render();
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == WmExitSizeMove) SavePosition();
    }

    private void ApplyScale()
    {
        float scale = ScaleFactor;
        int w = (int)Math.Round(Screen.Size.Width * scale);
        int h = (int)Math.Round(Screen.Size.Height * scale);
        if (ClientSize.Width != w || ClientSize.Height != h)
            ClientSize = new Size(w, h);
    }

    private void LoadPosition()
    {
        int? savedX = null, savedY = null;
        try
        {
            string[] lines = File.ReadAllLines(_positionPath);
            if (lines.Length > 0)
            {
                string[] parts = lines[0].Split(',');
                if (parts.Length == 2 &&
                    int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int x) &&
                    int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int y))
                {
                    savedX = x;
                    savedY = y;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { }

        Rectangle primary = WinScreen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1024, 768);
        if (savedX is int sx && savedY is int sy)
        {
            var rect = new Rectangle(sx, sy, Width, Height);
            Rectangle work = primary;
            if (WinScreen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(rect)))
                work = WinScreen.FromPoint(new Point(sx, sy)).WorkingArea;
            int x = Math.Clamp(sx, work.Left, Math.Max(work.Left, work.Right - Width));
            int y = Math.Clamp(sy, work.Top, Math.Max(work.Top, work.Bottom - Height));
            Location = new Point(x, y);
        }
        else
        {
            Location = new Point(
                primary.Left + Math.Max(0, (primary.Width - Width) / 2),
                primary.Top + Math.Max(0, (primary.Height - Height) / 2));
        }
    }

    private void ClampToScreen()
    {
        Rectangle work = WinScreen.FromPoint(new Point(Left + Width / 2, Top + Height / 2)).WorkingArea;
        int x = Math.Clamp(Left, work.Left, Math.Max(work.Left, work.Right - Width));
        int y = Math.Clamp(Top, work.Top, Math.Max(work.Top, work.Bottom - Height));
        if (x != Left || y != Top) Location = new Point(x, y);
    }

    private void SavePosition()
    {
        if (!IsHandleCreated) return;
        try
        {
            string? directory = Path.GetDirectoryName(_positionPath);
            if (directory is not null) Directory.CreateDirectory(directory);
            File.WriteAllText(_positionPath,
                string.Create(CultureInfo.InvariantCulture, $"{Left},{Top}"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private ScreenState BuildState() =>
        new(_reply, _onAc, _history, _historyHours, _bars, _row, _start, _stop, _input, _caret,
            _inputFocused, _message, _hover, _solid);

    private void RefreshUi()
    {
        ScreenState next = BuildState();
        if (next == _state) return;
        _state = next;
        Render();
    }

    private void Render()
    {
        if (!IsHandleCreated || IsDisposed) return;
        float scale = ScaleFactor;
        int w = (int)Math.Round(Screen.Size.Width * scale);
        int h = (int)Math.Round(Screen.Size.Height * scale);
        if (_canvas is null || _canvas.Width != w || _canvas.Height != h)
        {
            _canvas?.Dispose();
            _canvas = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            _surface?.Dispose();
            _surface = new Backdrop.LayeredSurface(w, h);
        }
        using (Graphics g = Graphics.FromImage(_canvas))
        {
            g.Clear(Color.FromArgb(0, 0, 0, 0));
            Screen.Paint(g, _state, scale);
        }
        if (Visible) _surface?.Update(Handle, Location, _canvas);
    }

    private void LoadLimits(GuardReply? reply)
    {
        if (reply?.ResumeAt is int resume && reply.StopAt is int stop)
        {
            _start = resume;
            _stop = stop;
        }
    }

    private void OnAppStatus(GuardReply? reply)
    {
        bool changed = !Equals(_reply, reply) || _onAc != _app.OnAc;
        _reply = reply;
        _onAc = _app.OnAc;
        if (!_localDirty) LoadLimits(reply);
        if (changed) RefreshUi();
    }

    private void MarkLimitsDirty()
    {
        _editGeneration++;
        _localDirty = true;
        _debounceTimer.Stop();
        _debounceTimer.Start();
    }

    private async void OnDebounceTick(object? sender, EventArgs e)
    {
        _debounceTimer.Stop();
        int generation = _editGeneration;
        int start = _start, stop = _stop;
        GuardReply? cmd = await _app.SendCommandAsync(UiCommand.SetLimits(start, stop));
        if (IsDisposed || generation != _editGeneration) return;
        _localDirty = false;
        GuardReply? latest = _app.Reply;
        if (latest is not null)
        {
            _reply = latest;
            _onAc = _app.OnAc;
            LoadLimits(latest);
        }
        _message = cmd switch
        {
            { Ok: true } => "",
            { Ok: false } => cmd.Error ?? "Request failed.",
            null => "BatteryGuard service is not running.",
        };
        RefreshUi();
    }

    private async Task SendTypedAsync(string json)
    {
        _debounceTimer.Stop();
        _localDirty = false;
        _editGeneration++;
        if (json.Contains("\"mode\"", StringComparison.Ordinal)) ExitHistory();
        _message = "";
        GuardReply? cmd = await _app.SendCommandAsync(json);
        if (IsDisposed) return;
        _message = cmd switch
        {
            { Ok: true } => "",
            { Ok: false } => cmd.Error ?? "Request failed.",
            null => "BatteryGuard service is not running.",
        };
        GuardReply? latest = _app.Reply;
        if (latest is not null)
        {
            _reply = latest;
            _onAc = _app.OnAc;
            LoadLimits(latest);
        }
        RefreshUi();
    }

    private async Task SendModeAsync(string mode)
    {
        ExitHistory();
        _message = "";
        GuardReply? cmd = await _app.SendCommandAsync(UiCommand.Mode(mode));
        if (IsDisposed) return;
        _message = cmd switch
        {
            { Ok: true } => "",
            { Ok: false } => cmd.Error ?? "Request failed.",
            null => "BatteryGuard service is not running.",
        };
        GuardReply? latest = _app.Reply;
        if (latest is not null)
        {
            _reply = latest;
            _onAc = _app.OnAc;
            LoadLimits(latest);
        }
        RefreshUi();
    }

    private async Task ToggleHeatAsync()
    {
        StatusView view = StatusText.For(_reply, _onAc);
        if (_history || _reply is null || !view.CanEdit || _reply.Health == EngineHealth.Error) return;
        bool enabled = _reply.Heat != true;
        _message = "";
        string json = $"{{\"cmd\":\"heat\",\"enabled\":{(enabled ? "true" : "false")}}}";
        GuardReply? cmd = await _app.SendCommandAsync(json);
        if (IsDisposed) return;
        _message = cmd switch
        {
            { Ok: true } => "",
            { Ok: false } => cmd.Error ?? "Request failed.",
            null => "BatteryGuard service is not running.",
        };
        GuardReply? latest = _app.Reply;
        if (latest is not null && !_localDirty)
        {
            _reply = latest;
            _onAc = _app.OnAc;
            LoadLimits(latest);
        }
        RefreshUi();
    }

    private void AdjustRow(int row, int delta, bool shift)
    {
        if (_history) return;
        StatusView view = StatusText.For(_reply, _onAc);
        if (!view.CanEdit || _reply?.Health == EngineHealth.Error) return;
        _row = row;
        _inputFocused = false;
        _message = "";
        if (row == 0)
        {
            (_start, _stop) = UiLogic.MoveStart(_start, _stop, delta * (shift ? 5 : 1));
            MarkLimitsDirty();
        }
        else if (row == 1)
        {
            (_start, _stop) = UiLogic.MoveStop(_start, _stop, delta * (shift ? 5 : 1));
            MarkLimitsDirty();
        }
        else
        {
            _ = ToggleHeatAsync();
        }
        RefreshUi();
    }

    private void ExecuteCommand()
    {
        string text = _input;
        _input = "";
        _caret = 0;
        UiCommand parsed = UiCommand.Parse(text);
        if (parsed.Action == UiAction.None)
        {
            if (parsed.Reply.Length > 0) _message = parsed.Reply;
            RefreshUi();
            return;
        }
        _message = "";
        switch (parsed.Action)
        {
            case UiAction.Send:
                RefreshUi();
                _ = SendTypedAsync(parsed.RequestJson!);
                break;
            case UiAction.ShowNow:
                ExitHistory();
                if (text.Trim().Equals("status", StringComparison.OrdinalIgnoreCase)) _ = _app.RefreshNowAsync();
                RefreshUi();
                break;
            case UiAction.ShowDay:
                SetHistory(24);
                break;
            case UiAction.ShowWeek:
                SetHistory(168);
                break;
        }
    }

    private void SetHistory(int hours)
    {
        _message = "";
        _history = true;
        _historyHours = hours;
        _bars = new HistoryBar[HistoryReader.Bars];
        int version = ++_historyVersion;
        _historyTimer.Stop();
        _historyTimer.Start();
        _ = LoadHistoryAsync(hours, version);
    }

    private void ExitHistory()
    {
        if (!_history) return;
        _history = false;
        _historyTimer.Stop();
        _historyVersion++;
        RefreshUi();
    }

    private async Task LoadHistoryAsync(int hours, int version)
    {
        HistoryBar[] bars;
        try
        {
            bars = await Task.Run(() => HistoryReader.Read(_historyFolder, DateTime.Now, hours));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            bars = new HistoryBar[HistoryReader.Bars];
        }
        if (IsDisposed || version != _historyVersion || !_history || _historyHours != hours) return;
        _bars = bars;
        RefreshUi();
    }

    private void OnHistoryTick(object? sender, EventArgs e)
    {
        if (!_history) return;
        int version = ++_historyVersion;
        _ = LoadHistoryAsync(_historyHours, version);
    }

    private void RunF2()
    {
        if (!Screen.Actions(BuildState()).Any(a => a.Id == "f2")) return;
        string mode = _reply?.Mode == GuardMode.FullOnce ? "protect" : "fullOnce";
        _ = SendModeAsync(mode);
    }

    private void RunF3()
    {
        if (!Screen.Actions(BuildState()).Any(a => a.Id == "f3")) return;
        string mode = _reply?.Mode == GuardMode.Off ? "protect" : "off";
        _ = SendModeAsync(mode);
    }

    private void RunF5()
    {
        _message = "";
        _ = _app.RefreshNowAsync();
        RefreshUi();
    }

    private void ClickControl(string id)
    {
        switch (id)
        {
            case "tab-now":
                _message = "";
                ExitHistory();
                _ = _app.RefreshNowAsync();
                RefreshUi();
                break;
            case "tab-history":
                if (!_history) SetHistory(24);
                break;
            case "close":
                Close();
                break;
            case "cmd":
                _inputFocused = true;
                RefreshUi();
                break;
            case "f2":
                RunF2();
                break;
            case "f3":
                RunF3();
                break;
            case "f5":
                RunF5();
                break;
            default:
                if (id.StartsWith("row-", StringComparison.Ordinal))
                {
                    string[] parts = id.Split('-');
                    if (parts.Length >= 2 && int.TryParse(parts[1], out int row) && !_history)
                    {
                        if (parts.Length == 2)
                        {
                            if (_row != row)
                            {
                                _row = row;
                                _message = "";
                                RefreshUi();
                            }
                        }
                        else
                        {
                            int delta = parts[2] == "less" ? -1 : 1;
                            AdjustRow(row, delta, false);
                        }
                    }
                }
                break;
        }
    }

    protected override bool IsInputKey(Keys keyData)
    {
        Keys key = keyData & Keys.KeyCode;
        if (key is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Tab) return true;
        return base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
        Keys key = e.KeyCode;
        if (e.Control && key == Keys.V)
        {
            PasteClipboard();
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
        switch (key)
        {
            case Keys.F2:
                RunF2();
                e.Handled = true;
                break;
            case Keys.F3:
                RunF3();
                e.Handled = true;
                break;
            case Keys.F5:
                RunF5();
                e.Handled = true;
                break;
            case Keys.Tab:
                if (_history) ExitHistory();
                else SetHistory(24);
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.Escape:
                HandleEscape();
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.Enter:
                ExecuteCommand();
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.Back:
                if (_input.Length > 0 && _caret > 0)
                {
                    _input = _input.Remove(_caret - 1, 1);
                    _caret--;
                    _inputFocused = true;
                    _message = "";
                    RefreshUi();
                }
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.Delete:
                if (_input.Length > 0 && _caret < _input.Length)
                {
                    _input = _input.Remove(_caret, 1);
                    _inputFocused = true;
                    _message = "";
                    RefreshUi();
                }
                e.Handled = true;
                break;
            case Keys.Left:
                if (_input.Length > 0)
                {
                    if (_caret > 0)
                    {
                        _caret--;
                        _inputFocused = true;
                        RefreshUi();
                    }
                }
                else AdjustRow(_row, -1, e.Shift);
                e.Handled = true;
                break;
            case Keys.Right:
                if (_input.Length > 0)
                {
                    if (_caret < _input.Length)
                    {
                        _caret++;
                        _inputFocused = true;
                        RefreshUi();
                    }
                }
                else AdjustRow(_row, 1, e.Shift);
                e.Handled = true;
                break;
            case Keys.Up:
                if (!_history) SelectRow(_row - 1);
                e.Handled = true;
                break;
            case Keys.Down:
                if (!_history) SelectRow(_row + 1);
                e.Handled = true;
                break;
            case Keys.Home:
                if (_inputFocused || _input.Length > 0)
                {
                    _caret = 0;
                    _inputFocused = true;
                    RefreshUi();
                }
                e.Handled = true;
                break;
            case Keys.End:
                if (_inputFocused || _input.Length > 0)
                {
                    _caret = _input.Length;
                    _inputFocused = true;
                    RefreshUi();
                }
                e.Handled = true;
                break;
        }
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        if (!char.IsControl(e.KeyChar))
        {
            InsertText(e.KeyChar.ToString());
            e.Handled = true;
        }
        base.OnKeyPress(e);
    }

    private void SelectRow(int target)
    {
        target = Math.Clamp(target, 0, 2);
        if (target == _row) return;
        _row = target;
        _message = "";
        RefreshUi();
    }

    private void HandleEscape()
    {
        if (_input.Length > 0)
        {
            _input = "";
            _caret = 0;
            _message = "";
            _inputFocused = false;
            RefreshUi();
        }
        else
        {
            Close();
        }
    }

    private void PasteClipboard()
    {
        try
        {
            if (!Clipboard.ContainsText()) return;
            InsertText(Clipboard.GetText());
        }
        catch (Exception e) when (e is ExternalException or System.Threading.ThreadStateException) { }
    }

    private void InsertText(string text)
    {
        if (text.Length == 0) return;
        string single = text.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");
        var filtered = new System.Text.StringBuilder();
        foreach (char c in single)
            if (!char.IsControl(c)) filtered.Append(c);
        if (filtered.Length == 0) return;
        int caret = Math.Clamp(_caret, 0, _input.Length);
        int room = 60 - _input.Length;
        if (room <= 0) return;
        string insert = filtered.ToString(0, Math.Min(filtered.Length, room));
        _input = _input.Insert(caret, insert);
        _caret = caret + insert.Length;
        _inputFocused = true;
        _message = "";
        RefreshUi();
    }

    private Point ToLogicalPoint(Point client) => new(
        (int)Math.Floor(client.X / ScaleFactor),
        (int)Math.Floor(client.Y / ScaleFactor));

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point logical = ToLogicalPoint(e.Location);
        string? hit = Screen.HitTest(logical, _state);
        if (hit != _hover)
        {
            _hover = hit;
            Cursor = hit is null
                ? (logical.Y < 44 ? Cursors.SizeAll : Cursors.Default)
                : Cursors.Hand;
            RefreshUi();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Point logical = ToLogicalPoint(e.Location);
        string? hit = Screen.HitTest(logical, _state);
        if (hit is null)
        {
            if (logical.Y < 44)
            {
                if (_inputFocused)
                {
                    _inputFocused = false;
                    RefreshUi();
                }
                ReleaseCapture();
                SendMessage(Handle, WmNcLeftButtonDown, (IntPtr)HtCaption, IntPtr.Zero);
            }
            else if (_inputFocused)
            {
                _inputFocused = false;
                RefreshUi();
            }
            return;
        }
        if (hit == "cmd")
        {
            _inputFocused = true;
            float x = logical.X - 58f;
            int caret = _input.Length == 0 ? 0 : (int)Math.Round(x / (0.6f * 14f));
            _caret = Math.Clamp(caret, 0, _input.Length);
            RefreshUi();
            return;
        }
        _pressedId = hit;
        Capture = true;
        if (hit.StartsWith("row-", StringComparison.Ordinal) &&
            (hit.EndsWith("-less", StringComparison.Ordinal) || hit.EndsWith("-more", StringComparison.Ordinal)) &&
            !hit.StartsWith("row-2-", StringComparison.Ordinal))
        {
            _pressedId = null;
            _repeatId = hit;
            ClickControl(hit);
            _repeatTimer.Interval = 400;
            _repeatTimer.Start();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (Capture || _hover is null) return;
        _hover = null;
        Cursor = Cursors.Default;
        RefreshUi();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        _repeatTimer.Stop();
        _repeatId = null;
        string? pressed = _pressedId;
        _pressedId = null;
        Capture = false;
        if (pressed is not null)
        {
            Point logical = ToLogicalPoint(e.Location);
            if (Screen.HitTest(logical, _state) == pressed) ClickControl(pressed);
        }
        if (IsDisposed) return;
        Point point = ToLogicalPoint(e.Location);
        string? hit = Screen.HitTest(point, _state);
        if (hit != _hover)
        {
            _hover = hit;
            Cursor = hit is null ? Cursors.Default : Cursors.Hand;
            RefreshUi();
        }
    }

    private void OnRepeatTick(object? sender, EventArgs e)
    {
        if (_repeatId is null)
        {
            _repeatTimer.Stop();
            return;
        }
        if (_repeatTimer.Interval == 400) _repeatTimer.Interval = 80;
        ClickControl(_repeatId);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        _repeatTimer.Stop();
        _repeatId = null;
        _pressedId = null;
        if (_inputFocused)
        {
            _inputFocused = false;
            RefreshUi();
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        SavePosition();
        _app.StatusChanged -= OnAppStatus;
        _debounceTimer.Stop();
        _historyTimer.Stop();
        _repeatTimer.Stop();
        _historyVersion++;
        _canvas?.Dispose();
        _canvas = null;
        _surface?.Dispose();
        _surface = null;
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _debounceTimer.Dispose();
            _historyTimer.Dispose();
            _repeatTimer.Dispose();
            _canvas?.Dispose();
            _canvas = null;
            _surface?.Dispose();
            _surface = null;
        }
        base.Dispose(disposing);
    }
}
