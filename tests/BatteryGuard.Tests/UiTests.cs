using BatteryGuard.Core;
using BatteryGuard.Core.Ui;
using Xunit;

namespace BatteryGuard.Tests;

public class UiTests
{
    private static readonly GuardReply Base = new()
    {
        Ok = true, Health = EngineHealth.Ok, State = GuardState.Holding, Mode = GuardMode.Protect,
        Soc = 61, StopAt = 65, ResumeAt = 55, TempC = 41.2, HeatResumeC = 37,
    };

    [Theory]
    [InlineData(GuardState.Holding, "Holding at 61%", "Running on charger power. Charging resumes at 55%.", Tone.Charge)]
    [InlineData(GuardState.Charging, "Charging to 65%", "Charging then stops until the battery drops to 55%.", Tone.Charge)]
    [InlineData(GuardState.HeatPause, "Charging paused: too hot", "Battery is 41.2°C. Charging resumes at 37°C.", Tone.Heat)]
    [InlineData(GuardState.FullOnce, "Charging to 100% once", "The 65% limit returns automatically afterwards.", Tone.Charge)]
    [InlineData(GuardState.Off, "Protection is off", "The battery will charge to 100% while plugged in.", Tone.Idle)]
    public void States(GuardState state, string title, string detail, Tone tone)
    {
        var v = StatusText.For(Base with { State = state }, true);
        Assert.Equal((title, detail, tone), (v.Title, v.Detail, v.Tone));
    }

    [Theory]
    [InlineData(EngineHealth.Starting, null, "Starting")]
    [InlineData(EngineHealth.Conflict, "x", "Another app changed the limit")]
    [InlineData(EngineHealth.Error, "SMC driver is busy (another SMC app is open).", "Charging control unavailable")]
    [InlineData(EngineHealth.Error, "SMC driver is not available.", "SMC driver not running")]
    public void Problems(EngineHealth health, string? error, string title)
    {
        var v = StatusText.For(Base with { Health = health, Error = error, State = null }, true);
        Assert.Equal((title, Tone.Idle, false), (v.Title, v.Tone, v.Guarded));
    }

    [Fact]
    public void Unplugged_and_no_service()
    {
        Assert.Equal("On battery, 61%", StatusText.For(Base, false).Title);
        Assert.Equal("Protection is off", StatusText.For(Base with { State = GuardState.Off }, false).Title);
        Assert.False(StatusText.For(null, true).CanEdit);
    }

    [Theory]
    [InlineData("limit 55 65", "{\"cmd\":\"set\",\"stopAt\":65,\"resumeAt\":55}")]
    [InlineData("  LIMIT  60%  80% ", "{\"cmd\":\"set\",\"stopAt\":80,\"resumeAt\":60}")]
    [InlineData("heat off", "{\"cmd\":\"heat\",\"enabled\":false}")]
    [InlineData("full", "{\"cmd\":\"mode\",\"mode\":\"fullOnce\"}")]
    [InlineData("on", "{\"cmd\":\"mode\",\"mode\":\"protect\"}")]
    [InlineData("off", "{\"cmd\":\"mode\",\"mode\":\"off\"}")]
    public void Commands_that_send(string text, string json)
    {
        var c = UiCommand.Parse(text);
        Assert.Equal((UiAction.Send, json), (c.Action, c.RequestJson));
    }

    [Theory]
    [InlineData("history", UiAction.ShowDay)]
    [InlineData("history 7", UiAction.ShowWeek)]
    [InlineData("now", UiAction.ShowNow)]
    [InlineData("", UiAction.None)]
    public void Commands_that_stay_local(string text, UiAction action) => Assert.Equal(action, UiCommand.Parse(text).Action);

    [Theory]
    [InlineData("limit")]
    [InlineData("limit 65 55")]
    [InlineData("limit 40 60")]
    [InlineData("limit -55 65")]
    [InlineData("heat")]
    [InlineData("history 30")]
    [InlineData("reboot")]
    public void Wrong_commands_get_a_hint(string text)
    {
        var c = UiCommand.Parse(text);
        Assert.Equal(UiAction.None, c.Action);
        Assert.True(c.Reply.Length > 0);
    }

    [Fact]
    public void Limits_always_stay_valid()
    {
        Assert.Equal((61, 66), UiLogic.MoveStart(60, 65, 1));
        Assert.Equal((59, 64), UiLogic.MoveStop(60, 65, -1));
        Assert.Equal((95, 100), UiLogic.MoveStart(94, 100, 5));
        Assert.Equal((50, 55), UiLogic.MoveStop(50, 56, -5));
        Assert.Equal((50, 65), UiLogic.MoveStart(50, 65, -1));
    }

    [Fact]
    public void Gauge_has_one_cell_per_percent()
    {
        var g = UiLogic.Gauge(61, 55, 65, true);
        Assert.Equal((61, 4, 35), (g.Count(c => c == GaugeCell.Full), g.Count(c => c == GaugeCell.Band), g.Count(c => c == GaugeCell.Empty)));
        Assert.True(UiLogic.Gauge(61, 55, 65, false).All(c => c != GaugeCell.Band));
    }

    [Fact]
    public void History_averages_skips_bad_lines_and_keeps_gaps()
    {
        string dir = Path.Combine(Path.GetTempPath(), "bg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllLines(Path.Combine(dir, "2026-12-22.csv"), ["time,soc,currentMa,tempC,limit,state", "23:59:00,70,0,30.0,55,Holding", "01:00:00,10,0,30.0,55,Holding"]);
        File.WriteAllLines(Path.Combine(dir, "2026-12-23.csv"), ["time,soc,currentMa,tempC,limit,state", "11:59:00,60,0,33.0,55,Holding", "11:58:00,62,0,,55,Holding", "garbage", "11:57:00,999,0,35.0,55,Holding"]);
        var bars = HistoryReader.Read(dir, new DateTime(2026, 12, 23, 12, 0, 0), 24);
        Assert.Equal(HistoryReader.Bars, bars.Length);
        Assert.Equal(new HistoryBar(61, 34), bars[^1]);
        Assert.Equal(2, bars.Count(b => b.Soc is not null));
        var (low, high) = HistoryReader.SocRange(bars, 55, 65);
        Assert.Equal((45.0, 75.0), (low, high));
        Assert.True(HistoryReader.Read(Path.Combine(dir, "none"), DateTime.Now, 168).All(b => b.Soc is null));
    }
}
