namespace BatteryGuard.Core;

public enum EngineHealth { Starting, Ok, Error, Conflict }

/// <param name="Limit">BCLM as last read or written; null before the first good read.</param>
public sealed record EngineStatus(EngineHealth Health, GuardState? State, BatteryReading? Battery, int? Limit,
    GuardSettings Settings, string? Error, DateTimeOffset At);

/// <summary>
/// One control step per Tick. Thread-safe: the timer and the pipe may call it at the same time.
/// Never throws for SMC problems; it reports them in Status and tries again on the next Tick.
/// </summary>
public sealed class GuardEngine
{
    public const int FailuresBeforeError = 3, ChangesBeforeConflict = 3;
    public static readonly TimeSpan ConflictWindow = TimeSpan.FromMinutes(10);
    /// <summary>Changes closer together than this are one change (someone is pressing + and -).</summary>
    public static readonly TimeSpan SameChangeWindow = TimeSpan.FromSeconds(10);

    private readonly object _gate = new();
    private readonly SmcBattery _battery;
    private readonly SettingsStore _store;
    private readonly TimeProvider _time;
    private readonly Action<string> _log;
    private readonly ChargePolicy _policy = new();
    private readonly Queue<DateTimeOffset> _foreignChanges = new();
    private GuardSettings _settings;
    private EngineStatus _status;
    private int? _applied;
    private DateTimeOffset? _lastChange;
    private int _failures;
    private bool _conflict;
    private bool _started;

    public GuardEngine(ISmcTransport smc, SettingsStore store, TimeProvider time, Action<string> log)
    {
        (_battery, _store, _time, _log) = (new SmcBattery(smc), store, time, log);
        (_settings, string? warning) = store.Load();
        if (warning is not null) log(warning);
        _status = new(EngineHealth.Starting, null, null, null, _settings, null, time.GetUtcNow());
    }

    public EngineStatus Status { get { lock (_gate) return _status; } }

    public EngineStatus Tick()
    {
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            try
            {
                int limit = _battery.ReadLimit();
                NoteForeignChange(limit, now);
                var reading = _battery.ReadBattery();
                if (_conflict)
                    return Set(new(EngineHealth.Conflict, null, reading, limit, _settings, "Another app keeps changing the charge limit.", now));

                // After a restart: BCLM still at StopAt means that a charge was interrupted, so finish it.
                if (!_started && limit == _settings.StopAt && limit < GuardSettings.MaxLimit) _policy.ContinueCharge();
                _started = true;

                var d = _policy.Decide(_settings, reading.Soc, reading.TempC);
                if (d.FullOnceDone) FinishFullOnce();
                if (_battery.EnsureLimit(d.Limit)) _log($"Charge limit {limit} -> {d.Limit} ({d.State}, battery {reading.Soc}%).");
                _applied = d.Limit;
                if (_failures >= FailuresBeforeError) _log("SMC works again.");
                _failures = 0;
                return Set(new(EngineHealth.Ok, d.State, reading, d.Limit, _settings, null, now));
            }
            catch (SmcException e)
            {
                _failures++;
                if (_failures is 1 or FailuresBeforeError) _log($"SMC error {e.Code} (attempt {_failures}): {e.Message}");
                return Set(_failures < FailuresBeforeError
                    ? _status with { Settings = _settings, At = now }
                    : new(EngineHealth.Error, null, null, _status.Limit, _settings, e.Message, now));
            }
        }
    }

    /// <summary>Validates, saves, clears a conflict and applies at once. Throws ArgumentException for bad values
    /// and IOException when saving fails; in both cases nothing changes.</summary>
    public EngineStatus Update(GuardSettings settings)
    {
        lock (_gate)
        {
            _store.Save(settings);
            var now = _time.GetUtcNow();
            _policy.SettingsChanged(_settings, settings, now - _lastChange < SameChangeWindow);
            _lastChange = now;
            _settings = settings;
            _conflict = false;
            _foreignChanges.Clear();
            _applied = null;
            _log($"Settings: {settings.Mode}, {settings.ResumeAt}-{settings.StopAt}%, heat {(settings.HeatProtection ? "on" : "off")}.");
            return Tick();
        }
    }

    private void NoteForeignChange(int limit, DateTimeOffset now)
    {
        while (_foreignChanges.Count > 0 && now - _foreignChanges.Peek() > ConflictWindow) _foreignChanges.Dequeue();
        if (_conflict || _applied is null || _applied == limit) return;
        _log($"Charge limit was changed outside BatteryGuard: {_applied} -> {limit}.");
        _applied = limit;
        _foreignChanges.Enqueue(now);
        if (_foreignChanges.Count <= ChangesBeforeConflict) return;
        _conflict = true;
        _log("Conflict: BatteryGuard stops writing until the settings change.");
    }

    private void FinishFullOnce()
    {
        _settings = _settings with { Mode = GuardMode.Protect };
        try { _store.Save(_settings); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _log($"Could not save settings: {e.Message}"); }
    }

    private EngineStatus Set(EngineStatus s) => _status = s;
}
