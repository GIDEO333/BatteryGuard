using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using BatteryGuard.Core;
using BatteryGuard.Core.Ui;

namespace BatteryGuard.Tray;

/// <summary>Draws every pixel of the BatteryGuard window. Pure: no I/O.</summary>
public static class Screen
{
    public const float LogicalWidth = 640f;
    public const float LogicalHeight = 590f;
    public static readonly Size Size = new(640, 590);

    private const float ContentX = 24f;
    private const float ContentWidth = 592f;
    private const float BarStep = 5.9f;
    private const float BarWidth = 4.3f;

    internal readonly record struct Region(string Id, RectangleF Bounds);

    public static void Paint(Graphics g, ScreenState s, float scale)
    {
        using var p = new Painter(g, scale);
        using var window = p.RoundedRect(0, 0, LogicalWidth, LogicalHeight, 8);
        p.FillPath(s.Solid ? Theme.GroundSolid : Theme.Ground, window);

        GraphicsState saved = g.Save();
        try
        {
            g.SetClip(window, CombineMode.Intersect);
            var view = StatusText.For(s.Reply, s.OnAc);
            TopBar(s, p);
            if (s.History) History(s, p);
            else Now(s, p, view);
            Common(s, p, view);
        }
        finally
        {
            g.Restore(saved);
        }

        using var border = p.RoundedRect(0.5f, 0.5f, LogicalWidth - 1f, LogicalHeight - 1f, 7.5f);
        p.DrawPath(Theme.Border, 1f, border);
    }

    public static string? HitTest(Point logicalPoint, ScreenState s)
    {
        foreach (var r in Regions(s))
            if (logicalPoint.X >= r.Bounds.Left && logicalPoint.X < r.Bounds.Right &&
                logicalPoint.Y >= r.Bounds.Top && logicalPoint.Y < r.Bounds.Bottom)
                return r.Id;
        return null;
    }

    internal static List<Region> Regions(ScreenState s)
    {
        var regions = new List<Region>();
        regions.Add(new("close", new RectangleF(596, 0, 44, 44)));
        float tabX = 149f;
        float nowWidth = TextWidth("now", 14) + 24f;
        regions.Add(new("tab-now", new RectangleF(tabX, 0, nowWidth, 44)));
        tabX += nowWidth;
        float historyWidth = TextWidth("history", 14) + 24f;
        regions.Add(new("tab-history", new RectangleF(tabX, 0, historyWidth, 44)));

        if (!s.History)
        {
            for (int i = 0; i < 3; i++)
            {
                float y = 254f + i * 44f;
                regions.Add(new($"row-{i}-less", new RectangleF(480, y, 44, 44)));
                regions.Add(new($"row-{i}-more", new RectangleF(584, y, 44, 44)));
            }
            for (int i = 0; i < 3; i++)
            {
                float y = 254f + i * 44f;
                regions.Add(new($"row-{i}", new RectangleF(12, y, 616, 44)));
            }
        }

        regions.Add(new("cmd", new RectangleF(24, 486, 592, 46)));
        foreach (var action in Actions(s))
            regions.Add(new(action.Id, new RectangleF(action.X - 6, 546, action.Width + 12, 44)));
        return regions;
    }

    internal readonly record struct ActionItem(string Key, string Label, string Id, float X, float Width);

    internal static List<ActionItem> Actions(ScreenState s)
    {
        var list = new List<(string Key, string Label, string Id)>();
        bool unavailable = s.Reply is null || !s.Reply.Ok;
        if (unavailable || s.Reply!.Health == EngineHealth.Error)
        {
            list.Add(("F5", "reconnect", "f5"));
        }
        else
        {
            bool full = s.Reply.Mode == GuardMode.FullOnce;
            list.Add(("F2", full ? "cancel full charge" : "charge to 100% once", "f2"));
            bool off = s.Reply.Mode == GuardMode.Off;
            list.Add(("F3", off ? "turn protection on" : "turn protection off", "f3"));
        }

        var result = new List<ActionItem>();
        float x = 24f;
        float space = TextWidth(" ", 14);
        foreach (var item in list)
        {
            float width = TextWidth(item.Key, 14) + space + TextWidth(item.Label, 14);
            result.Add(new(item.Key, item.Label, item.Id, x, width));
            x += width + 24f;
        }
        return result;
    }

    internal static float TextWidth(string text, float logicalSize) => text.Length * 0.6f * logicalSize;

    private static void TopBar(ScreenState s, Painter p)
    {
        p.FillRect(Theme.Line, 0, 44, LogicalWidth, 1);
        p.Text("batteryguard", p.Bold, Theme.Ink, 24, p.CenterBaseline(0, 44, p.Bold));

        float x = 149f;
        DrawTab("now", !s.History, ref x, s, p);
        DrawTab("history", s.History, ref x, s, p);

        if (s.Hover == "close") p.FillRect(Theme.Select, 596, 0, 44, 44);
        p.Text("×", p.Regular, Theme.Ink, 618 - TextWidth("×", 14) / 2f, p.CenterBaseline(0, 44, p.Regular));
    }

    private static void DrawTab(string label, bool active, ref float x, ScreenState s, Painter p)
    {
        float width = TextWidth(label, 14) + 24f;
        if (active) p.FillRect(Theme.TabActive, x, 0, width, 44);
        else if (s.Hover == "tab-" + label) p.FillRect(Theme.HoverBg, x, 0, width, 44);
        p.Text(label, p.Regular, active ? Theme.Ink : Theme.InkSoft, x + 12f, p.CenterBaseline(0, 44, p.Regular));
        x += width;
    }

    private static void Now(ScreenState s, Painter p, StatusView view)
    {
        p.Text(view.Title, p.Title, Theme.ToneColor(view.Tone), ContentX, p.LineBaseline(66, 32, p.Title));
        if (view.Passthrough) DrawPassthrough(view.Title, p);
        string[] detail = Wrap(view.Detail, 14, ContentWidth, 2);
        for (int i = 0; i < detail.Length; i++)
            p.Text(detail[i], p.Regular, Theme.InkSoft, ContentX, p.LineBaseline(100 + i * 22, 22, p.Regular));

        int? soc = s.Reply?.Soc;
        GaugeCell[] cells = soc is { } value
            ? UiLogic.Gauge(value, s.Start, s.Stop, view.Guarded)
            : Enumerable.Repeat(GaugeCell.Empty, 100).ToArray();
        Color fullColor = Theme.ToneColor(view.Tone);
        for (int i = 0; i < 100; i++)
        {
            Color color = cells[i] switch
            {
                GaugeCell.Full => fullColor,
                GaugeCell.Band => Theme.BandBar,
                _ => Theme.EmptyBar,
            };
            p.FillRect(color, ContentX + i * BarStep, 158, BarWidth, 60);
        }

        if (view.Guarded)
        {
            float lineLeft = ContentX + s.Start * BarStep;
            float lineRight = ContentX + s.Stop * BarStep - 1.6f;
            if (lineRight > lineLeft) p.FillRect(Theme.Band, lineLeft, 222, lineRight - lineLeft, 4);
            string startText = Percent(s.Start);
            string stopText = Percent(s.Stop);
            float sw = TextWidth(startText, 14);
            float tw = TextWidth(stopText, 14);
            float startRight = Math.Clamp(lineLeft - 6, ContentX + sw, ContentX + ContentWidth);
            float stopLeft = Math.Clamp(lineRight + 6, ContentX, ContentX + ContentWidth - tw);
            p.Text(startText, p.Regular, Theme.Band, startRight - sw, 238);
            p.Text(stopText, p.Regular, Theme.Band, stopLeft, 238);
        }

        string[] labels =
        [
            "start charging at",
            "stop charging at",
            $"pause when battery hits {Number(s.Reply?.HeatPauseC ?? 40)}°C",
        ];
        string[] values =
        [
            Percent(s.Start),
            Percent(s.Stop),
            s.Reply is null ? "–" : s.Reply.Heat == true ? "on" : "off",
        ];

        for (int i = 0; i < 3; i++)
        {
            float y = 254f + i * 44f;
            if (s.Row == i) p.FillRect(Theme.Select, 12, y, 616, 44);
            p.Text(labels[i], p.Regular, Theme.Ink, ContentX, p.CenterBaseline(y, 44, p.Regular));
            for (int side = 0; side < 2; side++)
            {
                string id = $"row-{i}-{(side == 0 ? "less" : "more")}";
                float boxX = side == 0 ? 480 : 584;
                if (s.Hover == id) p.FillRect(Theme.HoverBg, boxX, y, 44, 44);
                string glyph = side == 0 ? "‹" : "›";
                float gx = boxX + 22 - TextWidth(glyph, 14) / 2f;
                p.Text(glyph, p.Regular, Theme.InkSoft, gx, p.CenterBaseline(y, 44, p.Regular));
            }
            p.Text(values[i], p.Bold, Theme.Ink, 554 - TextWidth(values[i], 14) / 2f, p.CenterBaseline(y, 44, p.Bold));
        }

        string tempText = s.Reply is null ? "–" : StatusText.Celsius(s.Reply.TempC);
        string healthText = s.Reply is null ? "–" : StatusText.Percent(s.Reply.HealthPercent);
        string cycleText = s.Reply?.Cycles?.ToString(CultureInfo.InvariantCulture) ?? "–";
        bool hot = s.Reply is { Heat: true, TempC: { } temp, HeatPauseC: { } pause } && temp >= pause;
        float x = ContentX;
        float baseline = p.LineBaseline(396, 22, p.Regular);
        Stat("temp", tempText, hot ? Theme.Heat : Theme.Ink);
        Stat("health", healthText, Theme.Ink);
        Stat("cycles", cycleText, Theme.Ink);

        void Stat(string name, string value, Color valueColor)
        {
            p.Text(name, p.Regular, Theme.InkSoft, x, baseline);
            x += TextWidth(name, 14) + TextWidth(" ", 14);
            p.Text(value, p.Bold, valueColor, x, baseline);
            x += TextWidth(value, 14) + 32f;
        }
    }

    private static void DrawPassthrough(string title, Painter p)
    {
        const float titleTop = 66f;
        const float titleHeight = 32f;
        const float gapAfterTitle = 20f;
        const float iconSize = 18f;
        const float iconTextGap = 6f;

        float titleRight = ContentX + p.MeasureText(title, p.Title);
        float iconX = titleRight + gapAfterTitle;
        float tagWidth = p.MeasureText(StatusText.PassthroughTag, p.Tag);
        float endX = iconX + iconSize + iconTextGap + tagWidth;
        if (endX > ContentX + ContentWidth) return;

        float centerY = titleTop + titleHeight / 2f;
        float iconTop = centerY - iconSize / 2f;
        float cell = iconSize / PlugIcon.Size;
        foreach (var part in PlugIcon.Parts)
            p.FillRect(Color.White, iconX + part.X * cell, iconTop + part.Y * cell, part.Width * cell, part.Height * cell);

        p.Text(StatusText.PassthroughTag, p.Tag, Color.White,
            iconX + iconSize + iconTextGap, p.CenterBaseline(titleTop, titleHeight, p.Tag));
    }

    private static void History(ScreenState s, Painter p)
    {
        string title = s.HistoryHours == 168 ? "Battery, last 7 days" : "Battery, last 24 hours";
        p.Text(title, p.Title, Theme.Ink, ContentX, p.LineBaseline(66, 32, p.Title));

        HistoryBar[] bars = s.Bars ?? [];
        bool any = false;
        foreach (var bar in bars)
        {
            if (bar.Soc is not null || bar.TempC is not null) { any = true; break; }
        }
        if (!any)
        {
            p.Text("No history yet. Charts appear after a few minutes.", p.Regular, Theme.InkSoft,
                ContentX, p.LineBaseline(116, 22, p.Regular));
            return;
        }

        p.Text("battery level", p.Regular, Theme.InkSoft, ContentX, p.LineBaseline(116, 22, p.Regular));
        var (socLow, socHigh) = HistoryReader.SocRange(bars, s.Start, s.Stop);
        float SocY(double v) => 284f - (float)((v - socLow) / (socHigh - socLow)) * 140f;
        float bandTop = SocY(s.Stop);
        float bandBottom = SocY(s.Start);
        p.FillRect(Theme.BandFill, 68, bandTop, 544, bandBottom - bandTop);
        int count = Math.Min(bars.Length, HistoryReader.Bars);
        for (int i = 0; i < count; i++)
        {
            if (bars[i].Soc is { } soc)
            {
                float top = SocY(soc);
                p.FillRect(Theme.Charge, 68 + i * 7, top, 5, 284 - top);
            }
        }
        p.Text(Percent(s.Stop), p.Regular, Theme.Band, ContentX, SocY(s.Stop) + 5f);
        p.Text(Percent(s.Start), p.Regular, Theme.Band, ContentX, SocY(s.Start) + 5f);

        p.Text("battery temperature", p.Regular, Theme.InkSoft, ContentX, p.LineBaseline(302, 22, p.Regular));
        double pauseC = s.Reply?.HeatPauseC ?? 40;
        var (tempLow, tempHigh) = HistoryReader.TempRange(bars, pauseC);
        float TempY(double v) => 426f - (float)((v - tempLow) / (tempHigh - tempLow)) * 96f;
        for (int i = 0; i < count; i++)
        {
            if (bars[i].TempC is { } temp)
            {
                float top = TempY(temp);
                p.FillRect(Theme.InkSoft, 68 + i * 7, top, 5, 426 - top);
            }
        }
        float heatY = TempY(pauseC);
        p.FillRect(Theme.Heat, 68, heatY - 0.75f, 544, 1.5f);
        p.Text(Number(pauseC) + "°C", p.Regular, Theme.Heat, ContentX, heatY + 6f);

        float axis = p.LineBaseline(434, 22, p.Regular);
        p.Text(s.HistoryHours == 168 ? "7 days ago" : "24 hours ago", p.Regular, Theme.InkSoft, 68, axis);
        string right = "now";
        p.Text(right, p.Regular, Theme.InkSoft, 612 - TextWidth(right, 14), axis);
    }

    private static void Common(ScreenState s, Painter p, StatusView view)
    {
        if (s.Message.Length > 0)
        {
            string message = Truncate(s.Message, 14, ContentWidth);
            p.Text(message, p.Regular, Theme.InkSoft, ContentX, p.LineBaseline(460, 22, p.Regular));
        }

        using (var box = p.RoundedRect(24, 486, 592, 46, 4))
            p.FillPath(Theme.CommandBg, box);
        if (s.InputFocused)
        {
            using var focus = p.RoundedRect(24.5f, 486.5f, 591, 45, 3.5f);
            p.DrawPath(Theme.Band, 1f, focus);
        }
        p.Text(">", p.Bold, Theme.ToneColor(view.Tone), 38, p.CenterBaseline(486, 46, p.Bold));
        float inputBaseline = p.CenterBaseline(486, 46, p.Regular);
        if (s.Input.Length == 0)
        {
            p.Text("limit 55 65", p.Regular, Theme.InkSoft, 58, inputBaseline);
        }
        else
        {
            string input = s.Input.Length > 60 ? s.Input[..60] : s.Input;
            p.Text(input, p.Regular, Theme.Ink, 58, inputBaseline);
            if (s.InputFocused)
            {
                int caret = Math.Clamp(s.Caret, 0, input.Length);
                float caretX = 58 + TextWidth(input[..caret], 14);
                p.FillRect(Theme.Ink, caretX, 500, 1.2f, 18);
            }
        }

        p.FillRect(Theme.Line, 0, 546, LogicalWidth, 1);
        foreach (var action in Actions(s))
        {
            if (s.Hover == action.Id)
            {
                using var hover = p.RoundedRect(action.X - 6, 550, action.Width + 12, 36, 4);
                p.FillPath(Theme.HoverBg, hover);
            }
            float baseline = p.CenterBaseline(546, 44, p.Regular);
            p.Text(action.Key, p.Bold, Theme.Ink, action.X, baseline);
            float labelX = action.X + TextWidth(action.Key, 14) + TextWidth(" ", 14);
            p.Text(action.Label, p.Regular, Theme.InkSoft, labelX, baseline);
        }
    }

    internal static string Percent(int value) => value.ToString(CultureInfo.InvariantCulture) + "%";
    internal static string Number(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);

    private static string Truncate(string text, float size, float maxWidth)
    {
        if (TextWidth(text, size) <= maxWidth) return text;
        string result = text;
        while (result.Length > 0 && TextWidth(result + "…", size) > maxWidth)
            result = result[..^1];
        return result + "…";
    }

    private static string[] Wrap(string text, float size, float maxWidth, int maxLines)
    {
        string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [];
        var lines = new List<string>();
        foreach (string word in words)
        {
            if (lines.Count == 0) { lines.Add(word); continue; }
            string candidate = lines[^1] + " " + word;
            if (TextWidth(candidate, size) <= maxWidth) lines[^1] = candidate;
            else lines.Add(word);
        }
        if (lines.Count <= maxLines) return [.. lines];
        string[] kept = lines.Take(maxLines).ToArray();
        kept[^1] = Truncate(kept[^1], size, maxWidth);
        return kept;
    }

    private sealed class Painter : IDisposable
    {
        private static readonly StringFormat TextFormat = new(StringFormat.GenericTypographic)
        {
            FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip | StringFormatFlags.MeasureTrailingSpaces,
        };

        private readonly Graphics _g;
        private readonly float _scale;
        private readonly Dictionary<Color, SolidBrush> _brushes = [];
        private readonly List<Pen> _pens = [];

        public Font Regular { get; }
        public Font Bold { get; }
        public Font Title { get; }
        public Font Tag { get; }

        public Painter(Graphics g, float scale)
        {
            _g = g;
            _scale = scale;
            _g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            _g.SmoothingMode = SmoothingMode.AntiAlias;
            _g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            _g.CompositingQuality = CompositingQuality.HighSpeed;
            Regular = Theme.Regular(14f * scale);
            Bold = Theme.Bold(14f * scale);
            Title = Theme.Bold(24f * scale);
            Tag = Theme.Bold(24f * 0.6f * scale);
        }

        private SolidBrush Brush(Color color)
        {
            if (!_brushes.TryGetValue(color, out var brush))
            {
                brush = new SolidBrush(color);
                _brushes[color] = brush;
            }
            return brush;
        }

        public void FillRect(Color color, float x, float y, float width, float height) =>
            _g.FillRectangle(Brush(color), x * _scale, y * _scale, width * _scale, height * _scale);

        public void FillPath(Color color, GraphicsPath path) => _g.FillPath(Brush(color), path);

        public void DrawPath(Color color, float width, GraphicsPath path)
        {
            var pen = new Pen(color, Math.Max(1f, width * _scale));
            _pens.Add(pen);
            _g.DrawPath(pen, path);
        }

        public GraphicsPath RoundedRect(float x, float y, float width, float height, float radius)
        {
            var path = new GraphicsPath();
            float sx = x * _scale, sy = y * _scale, sw = width * _scale, sh = height * _scale;
            float r = Math.Min(radius * _scale, Math.Min(sw, sh) / 2f);
            if (r <= 0.01f)
            {
                path.AddRectangle(new RectangleF(sx, sy, sw, sh));
                return path;
            }
            float d = r * 2f;
            path.AddArc(sx, sy, d, d, 180, 90);
            path.AddArc(sx + sw - d, sy, d, d, 270, 90);
            path.AddArc(sx + sw - d, sy + sh - d, d, d, 0, 90);
            path.AddArc(sx, sy + sh - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public void Text(string text, Font font, Color color, float x, float baseline)
        {
            if (text.Length == 0) return;
            _g.DrawString(text, font, Brush(color), x * _scale, baseline * _scale - Ascent(font), TextFormat);
        }

        public float MeasureText(string text, Font font) =>
            text.Length == 0 ? 0f : _g.MeasureString(text, font, int.MaxValue, TextFormat).Width / _scale;

        private float Ascent(Font font) =>
            font.Size * font.FontFamily.GetCellAscent(font.Style) / font.FontFamily.GetEmHeight(font.Style);

        private float Descent(Font font) =>
            font.Size * font.FontFamily.GetCellDescent(font.Style) / font.FontFamily.GetEmHeight(font.Style);

        public float CenterBaseline(float top, float height, Font font)
        {
            float ascent = Ascent(font) / _scale;
            float descent = Descent(font) / _scale;
            return top + (height + ascent - descent) / 2f;
        }

        public float LineBaseline(float top, float lineHeight, Font font)
        {
            float ascent = Ascent(font) / _scale;
            float descent = Descent(font) / _scale;
            return top + (lineHeight - (ascent + descent)) / 2f + ascent;
        }

        public void Dispose()
        {
            foreach (var brush in _brushes.Values) brush.Dispose();
            foreach (var pen in _pens) pen.Dispose();
            Regular.Dispose();
            Bold.Dispose();
            Title.Dispose();
            Tag.Dispose();
        }
    }
}
