using System.Drawing;
using System.Windows.Forms;
using BatteryGuard.Core;
using BatteryGuard.Core.Ui;

namespace BatteryGuard.Tray;

/// <summary>Names and roles for the custom-drawn controls, used by screen readers.</summary>
public static class ScreenAccessibility
{
    public static string NameFor(string id, ScreenState s)
    {
        if (id == "tab-now") return "Now";
        if (id == "tab-history") return "History";
        if (id == "close") return "Close window";
        if (id == "cmd") return "Command";
        if (id == "f2") return s.Reply?.Mode == GuardMode.FullOnce ? "Cancel full charge" : "Charge to 100% once";
        if (id == "f3") return s.Reply?.Mode == GuardMode.Off ? "Turn protection on" : "Turn protection off";
        if (id == "f5") return "Reconnect";
        if (id.StartsWith("row-", StringComparison.Ordinal))
        {
            string[] parts = id.Split('-');
            int row = parts.Length > 1 && int.TryParse(parts[1], out int n) ? n : 0;
            string label = row switch
            {
                0 => "Start charging at",
                1 => "Stop charging at",
                _ => $"Pause when battery hits {Screen.Number(s.Reply?.HeatPauseC ?? 40)} degrees",
            };
            string value = row switch
            {
                0 => Screen.Percent(s.Start),
                1 => Screen.Percent(s.Stop),
                _ => s.Reply is null ? "unknown" : s.Reply.Heat == true ? "on" : "off",
            };
            if (parts.Length > 2)
                return parts[2] == "less" ? $"{label}, decrease" : $"{label}, increase";
            return $"{label}, {value}";
        }
        return id;
    }

    public static AccessibleRole RoleFor(string id) => id switch
    {
        "tab-now" or "tab-history" => AccessibleRole.PageTab,
        "cmd" => AccessibleRole.Text,
        "close" or "f2" or "f3" or "f5" => AccessibleRole.PushButton,
        _ when id.StartsWith("row-", StringComparison.Ordinal) => AccessibleRole.PushButton,
        _ => AccessibleRole.StaticText,
    };

    public static string? DefaultActionFor(string id) => id.StartsWith("row-", StringComparison.Ordinal) switch
    {
        true => id.EndsWith("-less", StringComparison.Ordinal) || id.EndsWith("-more", StringComparison.Ordinal) ? "Adjust" : "Select",
        false when id is "tab-now" or "tab-history" or "close" or "f2" or "f3" or "f5" => "Press",
        false => null,
    };
}

internal sealed class ScreenAccessibleObject : Control.ControlAccessibleObject
{
    private readonly MainForm _form;

    public ScreenAccessibleObject(MainForm form) : base(form) => _form = form;

    public override string? Name { get => "BatteryGuard"; set { } }
    public override AccessibleRole Role => AccessibleRole.Client;

    public override int GetChildCount() => Screen.Regions(_form.CurrentState).Count;

    public override AccessibleObject? GetChild(int index)
    {
        var regions = Screen.Regions(_form.CurrentState);
        if (index < 0 || index >= regions.Count) return null;
        return new ScreenControlAccessible(this, _form, regions[index]);
    }

    private sealed class ScreenControlAccessible : AccessibleObject
    {
        private readonly ScreenAccessibleObject _parent;
        private readonly MainForm _form;
        private readonly Screen.Region _region;

        public ScreenControlAccessible(ScreenAccessibleObject parent, MainForm form, Screen.Region region)
        {
            _parent = parent;
            _form = form;
            _region = region;
        }

        public override string? Name
        {
            get => ScreenAccessibility.NameFor(_region.Id, _form.CurrentState);
            set { }
        }

        public override AccessibleRole Role => ScreenAccessibility.RoleFor(_region.Id);
        public override AccessibleObject Parent => _parent;
        public override string? DefaultAction => ScreenAccessibility.DefaultActionFor(_region.Id);
        public override AccessibleStates State => AccessibleStates.Focusable;
        public override Rectangle Bounds
        {
            get
            {
                float scale = _form.ScaleFactor;
                Rectangle origin = _form.Bounds;
                return new Rectangle(
                    origin.X + (int)Math.Round(_region.Bounds.X * scale),
                    origin.Y + (int)Math.Round(_region.Bounds.Y * scale),
                    (int)Math.Round(_region.Bounds.Width * scale),
                    (int)Math.Round(_region.Bounds.Height * scale));
            }
        }

        public override void DoDefaultAction() => _form.InvokeAccessible(_region.Id);
    }
}
