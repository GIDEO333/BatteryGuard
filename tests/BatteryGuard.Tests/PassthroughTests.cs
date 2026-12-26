using BatteryGuard.Core;
using BatteryGuard.Core.Ui;
using Xunit;

namespace BatteryGuard.Tests;

public class PassthroughTests
{
    private static bool Shown(GuardState state, int? mA, bool onAc = true, EngineHealth health = EngineHealth.Ok) =>
        StatusText.For(new GuardReply { Ok = true, Health = health, State = state, Soc = 68, CurrentMa = mA,
            StopAt = 69, ResumeAt = 60, Mode = GuardMode.Protect }, onAc).Passthrough;

    [Theory]
    [InlineData(0)]
    [InlineData(-114)]
    [InlineData(-317)]
    public void Shown_while_holding_with_an_idle_battery(int mA) => Assert.True(Shown(GuardState.Holding, mA));

    [Theory]
    [InlineData(-1500)]
    [InlineData(3800)]
    public void Hidden_when_the_battery_is_in_use(int mA) => Assert.False(Shown(GuardState.Holding, mA));

    [Fact]
    public void Hidden_when_it_cannot_be_true()
    {
        Assert.False(Shown(GuardState.Holding, 0, onAc: false));
        Assert.False(Shown(GuardState.Holding, null));
        Assert.False(Shown(GuardState.Charging, 0));
        Assert.False(Shown(GuardState.FullOnce, 0));
        Assert.False(Shown(GuardState.Off, 0));
        Assert.False(Shown(GuardState.Holding, 0, health: EngineHealth.Error));
        Assert.False(StatusText.For(null, true).Passthrough);
    }
}
