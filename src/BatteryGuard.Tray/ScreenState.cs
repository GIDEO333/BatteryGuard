using BatteryGuard.Core;
using BatteryGuard.Core.Ui;

namespace BatteryGuard.Tray;

/// <summary>Everything needed to draw one frame. No I/O here.</summary>
public sealed record ScreenState(
    GuardReply? Reply,
    bool OnAc,
    bool History,
    int HistoryHours,
    HistoryBar[] Bars,
    int Row,
    int Start,
    int Stop,
    string Input,
    int Caret,
    bool InputFocused,
    string Message,
    string? Hover,
    bool Solid);
