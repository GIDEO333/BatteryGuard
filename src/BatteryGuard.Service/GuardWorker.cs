using BatteryGuard.Core;

namespace BatteryGuard.Service;

public sealed class GuardWorker : BackgroundService
{
    private static readonly TimeSpan DriverRetryInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan SleepGap = TimeSpan.FromSeconds(90);
    private readonly GuardEngine _engine;
    private readonly HistoryLog _history;
    private readonly FileLog _log;
    private readonly SimulatedSmc? _simulated;
    private readonly TimeProvider _time;
    private readonly TimeSpan _interval;
    private DateTimeOffset _lastTick = DateTimeOffset.MinValue;
    private DateTimeOffset _lastDriverAttempt = DateTimeOffset.MinValue;

    public GuardWorker(GuardEngine engine, HistoryLog history, FileLog log, SimulatedSmc? simulated,
        TimeSpan interval, TimeProvider time)
    {
        (_engine, _history, _log, _simulated, _interval, _time) = (engine, history, log, simulated, interval, time);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_simulated is null) EnsureDriver();
        RunTick();

        using var timer = new PeriodicTimer(_interval, _time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                if (_lastTick != DateTimeOffset.MinValue && _time.GetUtcNow() - _lastTick > SleepGap)
                    _log.Write("Resumed after sleep.");
                RunTick();
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private void RunTick()
    {
        DateTimeOffset now = _time.GetUtcNow();
        _lastTick = now;
        try
        {
            EngineStatus status = _engine.Tick();
            _history.Append(status);
            if (_simulated is not null) _simulated.Step();
            if (_simulated is null && status.Health == EngineHealth.Error &&
                now - _lastDriverAttempt >= DriverRetryInterval)
                EnsureDriver();
        }
        catch (Exception e)
        {
            _log.Write($"Unexpected error: {e.GetType().Name}: {e.Message}");
        }
    }

    private void EnsureDriver()
    {
        _lastDriverAttempt = _time.GetUtcNow();
        try
        {
            string? error = DriverStarter.EnsureRunning(TimeSpan.FromSeconds(15));
            if (error is not null) _log.Write(error);
        }
        catch (Exception e)
        {
            _log.Write($"Could not start SMC driver: {e.Message}");
        }
    }
}
