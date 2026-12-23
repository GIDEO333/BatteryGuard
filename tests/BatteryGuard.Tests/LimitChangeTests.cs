using BatteryGuard.Core;
using Xunit;

namespace BatteryGuard.Tests;

public class LimitChangeTests
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "bg-" + Guid.NewGuid().ToString("N"), "settings.json");
    private readonly SimulatedSmc _smc = new() { Soc = 76 };

    private GuardEngine Start()
    {
        var e = new GuardEngine(_smc, new SettingsStore(_path), TimeProvider.System, _ => { });
        e.Tick();
        return e;
    }

    private static GuardSettings Band(int resume, int stop) => new() { ResumeAt = resume, StopAt = stop };

    [Fact]
    public void Raising_the_stop_level_charges_at_once_and_stops_there()
    {
        var e = Start();
        Assert.Equal((GuardState?)GuardState.Holding, e.Status.State);
        Assert.Equal((GuardState?)GuardState.Charging, e.Update(Band(55, 77)).State);
        Assert.Equal((byte)77, _smc.Limit);
        _smc.Soc = 77;
        Assert.Equal((GuardState?)GuardState.Holding, e.Tick().State);
        Assert.Equal((byte)55, _smc.Limit);
    }

    [Fact]
    public void Raising_it_to_a_level_below_the_battery_keeps_holding() =>
        Assert.Equal((GuardState?)GuardState.Holding, Start().Update(Band(55, 70)).State);

    [Fact]
    public void Other_changes_never_start_a_charge()
    {
        _smc.Soc = 60;
        var e = Start();
        Assert.Equal((GuardState?)GuardState.Holding, e.Update(new GuardSettings { HeatProtection = false }).State);
        Assert.Equal((GuardState?)GuardState.Holding, e.Update(new GuardSettings()).State);
        Assert.Equal((GuardState?)GuardState.Holding, e.Update(Band(50, 65)).State);
        Assert.Equal((GuardState?)GuardState.Holding, e.Update(Band(50, 62)).State);
    }

    [Fact]
    public void Other_changes_never_stop_a_charge()
    {
        _smc.Soc = 50;
        var e = Start();
        _smc.Soc = 60;
        Assert.Equal((GuardState?)GuardState.Charging, e.Update(new GuardSettings { HeatProtection = false }).State);
        Assert.Equal((GuardState?)GuardState.Charging, e.Update(Band(55, 63)).State);
        Assert.Equal((byte)63, _smc.Limit);
    }

    [Fact]
    public void Raising_the_start_level_above_the_battery_charges()
    {
        _smc.Soc = 60;
        Assert.Equal((GuardState?)GuardState.Charging, Start().Update(Band(60, 65)).State);
    }

    [Fact]
    public void Full_once_can_be_cancelled_without_charging_on()
    {
        _smc.Soc = 60;
        var e = Start();
        e.Update(new GuardSettings { Mode = GuardMode.FullOnce });
        Assert.Equal((GuardState?)GuardState.Holding, e.Update(new GuardSettings()).State);
        e.Update(new GuardSettings { Mode = GuardMode.Off });
        Assert.Equal((GuardState?)GuardState.Holding, e.Update(new GuardSettings()).State);
    }

    [Fact]
    public void A_heat_pause_survives_a_new_limit()
    {
        _smc.TempC = 41;
        var e = Start();
        _smc.TempC = 39;
        Assert.Equal((GuardState?)GuardState.HeatPause, e.Update(Band(55, 80)).State);
        _smc.TempC = 36;
        Assert.Equal((GuardState?)GuardState.Charging, e.Tick().State);
    }

    [Fact]
    public void A_restart_finishes_an_interrupted_charge_but_never_starts_one()
    {
        Start().Update(Band(55, 80));
        Assert.Equal((GuardState?)GuardState.Charging, Start().Status.State);
        _smc.Limit = 55;
        Assert.Equal((GuardState?)GuardState.Holding, Start().Status.State);
        _smc.Limit = 100;
        Assert.Equal((GuardState?)GuardState.Holding, Start().Status.State);
    }
}
