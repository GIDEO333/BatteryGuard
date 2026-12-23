using BatteryGuard.Core;
using Xunit;

namespace BatteryGuard.Tests;

public class EngineTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class FlakySmc(SimulatedSmc inner) : ISmcTransport
    {
        public bool Down;
        public byte[] Read(string key) => Down ? throw new SmcException("busy", 5) : inner.Read(key);
        public void Write(string key, byte[] data) { if (Down) throw new SmcException("busy", 5); inner.Write(key, data); }
    }

    private readonly string _path = Path.Combine(Path.GetTempPath(), "bg-" + Guid.NewGuid().ToString("N"), "settings.json");
    private readonly Clock _clock = new();
    private readonly SimulatedSmc _smc = new() { Soc = 77 };
    private readonly List<string> _log = [];

    private GuardEngine Create(ISmcTransport? smc = null) => new(smc ?? _smc, new SettingsStore(_path), _clock, _log.Add);

    [Fact]
    public void First_tick_holds_above_the_limit()
    {
        var s = Create().Tick();
        Assert.Equal((EngineHealth.Ok, (GuardState?)GuardState.Holding, (int?)55), (s.Health, s.State, s.Limit));
        Assert.Equal((byte)55, _smc.Limit);
    }

    [Fact]
    public void Three_failures_give_error_then_recover_without_writing()
    {
        var flaky = new FlakySmc(_smc);
        var e = Create(flaky);
        e.Tick();
        int writes = _smc.Writes.Count;
        flaky.Down = true;
        Assert.Equal(EngineHealth.Ok, e.Tick().Health);
        Assert.Equal(EngineHealth.Ok, e.Tick().Health);
        Assert.Equal(EngineHealth.Error, e.Tick().Health);
        Assert.NotNull(e.Status.Error);
        flaky.Down = false;
        Assert.Equal(EngineHealth.Ok, e.Tick().Health);
        Assert.Equal(writes, _smc.Writes.Count);
    }

    [Fact]
    public void One_reset_is_repaired_but_a_fight_becomes_a_conflict()
    {
        var e = Create();
        e.Tick();
        for (int i = 0; i < 3; i++)
        {
            _smc.Limit = 100;
            _clock.Now += TimeSpan.FromSeconds(30);
            Assert.Equal(EngineHealth.Ok, e.Tick().Health);
            Assert.Equal((byte)55, _smc.Limit);
        }
        _smc.Limit = 100;
        Assert.Equal(EngineHealth.Conflict, e.Tick().Health);
        Assert.Equal((byte)100, _smc.Limit);
        Assert.Equal(EngineHealth.Ok, e.Update(new GuardSettings()).Health);
        Assert.Equal((byte)55, _smc.Limit);
    }

    [Fact]
    public void Rare_outside_changes_never_become_a_conflict()
    {
        var e = Create();
        e.Tick();
        for (int i = 0; i < 10; i++)
        {
            _smc.Limit = 100;
            _clock.Now += TimeSpan.FromMinutes(6);
            Assert.Equal(EngineHealth.Ok, e.Tick().Health);
        }
    }

    [Fact]
    public void Full_once_returns_to_protect_and_is_saved()
    {
        var e = Create();
        Assert.Equal(GuardState.FullOnce, e.Update(new GuardSettings { Mode = GuardMode.FullOnce }).State);
        _smc.Soc = 100;
        Assert.Equal(GuardMode.Protect, e.Tick().Settings.Mode);
        Assert.Equal((byte)55, _smc.Limit);
        Assert.Equal(GuardMode.Protect, new SettingsStore(_path).Load().Settings.Mode);
    }

    [Fact]
    public void Settings_survive_a_restart()
    {
        Create().Update(new GuardSettings { StopAt = 80, ResumeAt = 70, HeatProtection = false });
        var s = Create().Status.Settings;
        Assert.Equal((80, 70, false), (s.StopAt, s.ResumeAt, s.HeatProtection));
    }

    [Fact]
    public void Bad_settings_change_nothing()
    {
        var e = Create();
        e.Tick();
        Assert.Throws<ArgumentException>(() => e.Update(new GuardSettings { StopAt = 60, ResumeAt = 58 }));
        Assert.Equal(65, e.Status.Settings.StopAt);
        Assert.False(File.Exists(_path));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("null")]
    [InlineData("{\"stopAt\":20}")]
    [InlineData("{\"mode\":\"turbo\"}")]
    public void Damaged_file_gives_defaults_and_a_warning(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, text);
        var (settings, warning) = new SettingsStore(_path).Load();
        Assert.Equal(new GuardSettings(), settings);
        Assert.NotNull(warning);
    }
}
