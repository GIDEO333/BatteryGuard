using System.Globalization;

namespace BatteryGuard.Core.Ui;

public enum UiAction { None, Send, ShowNow, ShowDay, ShowWeek }
public enum GaugeCell { Empty, Band, Full }

/// <summary>Result of a typed command. Reply is the text for the line above the prompt.</summary>
public sealed record UiCommand(UiAction Action, string? RequestJson = null, string Reply = "")
{
    public static UiCommand Parse(string text)
    {
        string[] w = text.Trim().ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return w switch
        {
            [] => new(UiAction.None),
            ["limit", var a, var b] when Number(a, out int start) && Number(b, out int stop) => Limit(start, stop),
            ["limit", ..] => Hint("Example: limit 55 65"),
            ["heat", "on"] => Send("{\"cmd\":\"heat\",\"enabled\":true}"),
            ["heat", "off"] => Send("{\"cmd\":\"heat\",\"enabled\":false}"),
            ["heat", ..] => Hint("Example: heat on"),
            ["full"] => Send(Mode("fullOnce")),
            ["on"] => Send(Mode("protect")),
            ["off"] => Send(Mode("off")),
            ["now"] or ["status"] => new(UiAction.ShowNow),
            ["history"] => new(UiAction.ShowDay),
            ["history", "7"] => new(UiAction.ShowWeek),
            ["history", ..] => Hint("Example: history 7"),
            _ => Hint("Commands: limit, heat, full, off, on, history, now"),
        };
    }

    public static string Mode(string mode) => $"{{\"cmd\":\"mode\",\"mode\":\"{mode}\"}}";
    public static string SetLimits(int start, int stop) =>
        string.Create(CultureInfo.InvariantCulture, $"{{\"cmd\":\"set\",\"stopAt\":{stop},\"resumeAt\":{start}}}");

    private static UiCommand Limit(int start, int stop)
    {
        string? error = new GuardSettings { ResumeAt = start, StopAt = stop }.Validate();
        return error is null ? Send(SetLimits(start, stop)) : Hint("Use 50-100, at least 5 apart. Example: limit 55 65");
    }

    private static bool Number(string s, out int v) => int.TryParse(s.TrimEnd('%'), NumberStyles.None, CultureInfo.InvariantCulture, out v);
    private static UiCommand Send(string json) => new(UiAction.Send, json);
    private static UiCommand Hint(string text) => new(UiAction.None, null, text);
}

public static class UiLogic
{
    /// <summary>Moves the start level; pushes the stop level when they get closer than 5.</summary>
    public static (int Start, int Stop) MoveStart(int start, int stop, int delta)
    {
        start = Math.Clamp(start + delta, GuardSettings.MinLimit, GuardSettings.MaxLimit - GuardSettings.MinGap);
        return (start, Math.Max(stop, start + GuardSettings.MinGap));
    }

    /// <summary>Moves the stop level; pushes the start level when they get closer than 5.</summary>
    public static (int Start, int Stop) MoveStop(int start, int stop, int delta)
    {
        stop = Math.Clamp(stop + delta, GuardSettings.MinLimit + GuardSettings.MinGap, GuardSettings.MaxLimit);
        return (Math.Min(start, stop - GuardSettings.MinGap), stop);
    }

    /// <summary>100 cells, one per percent.</summary>
    public static GaugeCell[] Gauge(int soc, int start, int stop, bool guarded)
    {
        var cells = new GaugeCell[100];
        for (int i = 0; i < 100; i++)
            cells[i] = i < soc ? GaugeCell.Full : guarded && i >= start && i < stop ? GaugeCell.Band : GaugeCell.Empty;
        return cells;
    }
}
