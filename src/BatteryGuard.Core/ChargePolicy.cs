namespace BatteryGuard.Core;

public enum GuardMode { Protect, FullOnce, Off }
public enum GuardState { Charging, Holding, HeatPause, FullOnce, Off }

public sealed record GuardSettings
{
    public const int MinLimit = 50, MaxLimit = 100, MinGap = 5;

    public GuardMode Mode { get; init; } = GuardMode.Protect;
    public int StopAt { get; init; } = 65;
    public int ResumeAt { get; init; } = 55;
    public bool HeatProtection { get; init; } = true;
    public double HeatPauseC { get; init; } = 40;
    public double HeatResumeC { get; init; } = 37;

    /// <summary>Returns null when valid, otherwise a message for the user.</summary>
    public string? Validate()
    {
        if (StopAt is < MinLimit + MinGap or > MaxLimit) return "StopAt must be 55-100.";
        if (ResumeAt < MinLimit) return "ResumeAt must be at least 50.";
        if (StopAt - ResumeAt < MinGap) return "ResumeAt must be at least 5 below StopAt.";
        if (HeatPauseC is < 30 or > 50) return "HeatPauseC must be 30-50.";
        if (HeatPauseC - HeatResumeC < 2) return "HeatResumeC must be at least 2 below HeatPauseC.";
        return null;
    }
}

/// <param name="Limit">Value that BCLM must have now (50-100).</param>
/// <param name="FullOnceDone">True once when FullOnce reached 100: the caller saves Mode = Protect.</param>
public sealed record GuardDecision(int Limit, GuardState State, bool FullOnceDone = false);

/// <summary>
/// Pure logic: no I/O, no clock. BCLM is only a maximum, so the resume level is made by moving
/// BCLM: at StopAt the limit drops to ResumeAt, at ResumeAt it goes back up to StopAt.
/// </summary>
public sealed class ChargePolicy
{
    private bool? _holding;
    private bool _hot;
    private (int StopAt, bool? Holding) _before;

    /// <summary>Forgets everything; the next decision is like the first one.</summary>
    public void Reset() { _holding = null; _hot = false; }

    /// <summary>
    /// Call when the user changes settings. A higher stop level means "charge more", so charging starts now.
    /// Any other change keeps what is going on: switching heat protection must not start or stop a charge.
    /// Presses that follow each other quickly count as one change, from the first level to the last:
    /// 77, 78, 77 changes nothing and must not leave a 1% top-up behind.
    /// </summary>
    public void SettingsChanged(GuardSettings before, GuardSettings after, bool sameChange = false)
    {
        if (!sameChange) _before = (before.StopAt, _holding);
        _holding = after.StopAt > _before.StopAt ? false : _before.Holding;
        if ((before.HeatProtection, before.HeatPauseC, before.HeatResumeC) != (after.HeatProtection, after.HeatPauseC, after.HeatResumeC))
            _hot = false;
    }

    /// <summary>Call before the first decision when the hardware shows that a charge to StopAt was going on.</summary>
    public void ContinueCharge() => _holding ??= false;

    public GuardDecision Decide(GuardSettings s, int soc, double? batteryTempC)
    {
        if (s.Validate() is { } error) throw new ArgumentException(error, nameof(s));
        if (soc is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(soc));

        if (s.Mode == GuardMode.Off) { Reset(); return new(GuardSettings.MaxLimit, GuardState.Off); }

        // Sailing latch. On the first call between the two levels: hold, so a reboot never starts a charge.
        if (soc >= s.StopAt) _holding = true;
        else if (soc <= s.ResumeAt) _holding = false;
        else _holding ??= true;

        // Heat latch. Without a temperature the latch is released; the firmware keeps its own protection.
        if (!s.HeatProtection || batteryTempC is null) _hot = false;
        else if (batteryTempC >= s.HeatPauseC) _hot = true;
        else if (batteryTempC <= s.HeatResumeC) _hot = false;

        bool fullDone = s.Mode == GuardMode.FullOnce && soc >= 100;
        if (_hot) return new(GuardSettings.MinLimit, GuardState.HeatPause, fullDone);
        if (s.Mode == GuardMode.FullOnce && !fullDone) return new(GuardSettings.MaxLimit, GuardState.FullOnce);
        return _holding.Value
            ? new(s.ResumeAt, GuardState.Holding, fullDone)
            : new(s.StopAt, GuardState.Charging, fullDone);
    }
}
