using System.Globalization;

namespace BatteryGuard.Core.Ui;

public enum Tone { Charge, Heat, Idle }

/// <param name="Guarded">True when the 55-65 band must be drawn on the gauge.</param>
/// <param name="CanEdit">False when the service cannot be reached.</param>
public sealed record StatusView(string Title, string Detail, Tone Tone, bool Guarded, bool CanEdit);

/// <summary>All status wording in one place. Null reply = service not reachable.</summary>
public static class StatusText
{
    public static StatusView For(GuardReply? r, bool onAc)
    {
        if (r is null || !r.Ok)
            return new("BatteryGuard service stopped", "Start the service to control charging.", Tone.Idle, false, false);
        if (r.Health == EngineHealth.Starting)
            return new("Starting", "Reading the battery.", Tone.Idle, false, true);
        if (r.Health == EngineHealth.Conflict)
            return new("Another app changed the limit", "Close that app, then set your limit again.", Tone.Idle, false, true);
        if (r.Health == EngineHealth.Error)
        {
            string e = r.Error ?? "";
            if (e.Contains("busy", StringComparison.OrdinalIgnoreCase))
                return new("Charging control unavailable", "A fan control app is using the SMC. Close it, then reconnect.", Tone.Idle, false, true);
            if (e.Contains("not available", StringComparison.OrdinalIgnoreCase))
                return new("SMC driver not running", "Install or start the driver, then reconnect.", Tone.Idle, false, true);
            return new("Charging control unavailable", e, Tone.Idle, false, true);
        }

        string soc = Percent(r.Soc), stop = Percent(r.StopAt), resume = Percent(r.ResumeAt);
        if (r.State == GuardState.Off)
            return new("Protection is off", "The battery will charge to 100% while plugged in.", Tone.Idle, false, true);
        if (!onAc)
            return new($"On battery, {soc}", $"The {stop} limit applies again when you plug in.", Tone.Charge, r.Mode == GuardMode.Protect, true);
        return r.State switch
        {
            GuardState.HeatPause => new("Charging paused: too hot",
                $"Battery is {Celsius(r.TempC)}. Charging resumes at {Whole(r.HeatResumeC)}°C.", Tone.Heat, r.Mode == GuardMode.Protect, true),
            GuardState.FullOnce => new("Charging to 100% once", $"The {stop} limit returns automatically afterwards.", Tone.Charge, false, true),
            GuardState.Charging => new($"Charging to {stop}", $"Charging then stops until the battery drops to {resume}.", Tone.Charge, true, true),
            _ => new($"Holding at {soc}", $"Running on charger power. Charging resumes at {resume}.", Tone.Charge, true, true),
        };
    }

    public static string Percent(int? v) => v is null ? "–" : v.Value.ToString(CultureInfo.InvariantCulture) + "%";
    public static string Celsius(double? v) => v is null ? "–" : v.Value.ToString("0.0", CultureInfo.InvariantCulture) + "°C";
    private static string Whole(double? v) => v is null ? "–" : v.Value.ToString("0.#", CultureInfo.InvariantCulture);
}
