using BatteryGuard.Core;
using Xunit;

namespace BatteryGuard.Tests;

public class ProtocolTests
{
    private readonly GuardEngine _engine;
    private readonly SimulatedSmc _smc = new() { Soc = 77 };

    public ProtocolTests()
    {
        string path = Path.Combine(Path.GetTempPath(), "bg-" + Guid.NewGuid().ToString("N"), "settings.json");
        _engine = new GuardEngine(_smc, new SettingsStore(path), TimeProvider.System, _ => { });
        _engine.Tick();
    }

    private GuardReply Send(string line) => GuardReply.Parse(PipeProtocol.Handle(line, _engine))!;

    [Fact]
    public void Status_reports_everything_and_changes_nothing()
    {
        int writes = _smc.Writes.Count;
        var r = Send("{\"cmd\":\"status\"}");
        Assert.True(r.Ok);
        Assert.Equal((77, 55, 65, 55), (r.Soc!.Value, r.Limit!.Value, r.StopAt!.Value, r.ResumeAt!.Value));
        Assert.Equal((GuardState?)GuardState.Holding, r.State);
        Assert.Equal((EngineHealth?)EngineHealth.Ok, r.Health);
        Assert.Equal(writes, _smc.Writes.Count);
    }

    [Fact]
    public void Set_applies_at_once()
    {
        var r = Send("{\"cmd\":\"set\",\"stopAt\":80,\"resumeAt\":70}");
        Assert.Equal((80, 70, 80), (r.StopAt!.Value, r.ResumeAt!.Value, r.Limit!.Value));
        Assert.Equal((byte)80, _smc.Limit);   // battery 77%, stop level raised: charge
    }

    [Fact]
    public void Heat_keeps_the_temperatures_that_are_not_sent()
    {
        var r = Send("{\"cmd\":\"heat\",\"enabled\":false}");
        Assert.Equal((false, 40.0, 37.0), (r.Heat!.Value, r.HeatPauseC!.Value, r.HeatResumeC!.Value));
        Assert.Equal(42.0, Send("{\"cmd\":\"heat\",\"enabled\":true,\"pauseC\":42}").HeatPauseC!.Value);
    }

    [Theory]
    [InlineData("fullOnce", 100)]
    [InlineData("off", 100)]
    [InlineData("protect", 55)]
    public void Mode_moves_the_limit(string mode, int limit) =>
        Assert.Equal(limit, Send("{\"cmd\":\"mode\",\"mode\":\"" + mode + "\"}").Limit!.Value);

    [Theory]
    [InlineData("")]
    [InlineData("nonsense")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"cmd\":\"write\",\"key\":\"BCLM\"}")]
    [InlineData("{\"cmd\":\"set\",\"stopAt\":80}")]
    [InlineData("{\"cmd\":\"set\",\"stopAt\":80.5,\"resumeAt\":70}")]
    [InlineData("{\"cmd\":\"set\",\"stopAt\":\"80\",\"resumeAt\":70}")]
    [InlineData("{\"cmd\":\"set\",\"stopAt\":40,\"resumeAt\":30}")]
    [InlineData("{\"cmd\":\"heat\"}")]
    [InlineData("{\"cmd\":\"heat\",\"enabled\":true,\"pauseC\":90}")]
    [InlineData("{\"cmd\":\"mode\",\"mode\":\"turbo\"}")]
    [InlineData("{\"cmd\":\"mode\",\"mode\":\"1\"}")]
    public void Bad_requests_fail_and_change_nothing(string line)
    {
        var before = _engine.Status.Settings;
        var r = Send(line);
        Assert.False(r.Ok);
        Assert.NotNull(r.Error);
        Assert.Equal(before, _engine.Status.Settings);
        Assert.Equal((byte)55, _smc.Limit);
    }

    [Fact]
    public void Reply_is_one_line_and_garbage_is_not_a_reply()
    {
        Assert.DoesNotContain("\n", PipeProtocol.Handle("{\"cmd\":\"status\"}", _engine));
        Assert.Null(GuardReply.Parse("hello"));
    }
}
