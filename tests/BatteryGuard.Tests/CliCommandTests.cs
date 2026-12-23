using System.Text.Json;
using BatteryGuard.Core;
using Xunit;

namespace BatteryGuard.Tests;

public class CliCommandTests
{
    private static JsonElement ParseJson(CliCommand c)
    {
        Assert.Null(c.Error);
        Assert.NotNull(c.RequestJson);
        return JsonDocument.Parse(c.RequestJson!).RootElement;
    }

    [Fact]
    public void Status_is_a_request()
    {
        var c = CliCommand.Parse(["status"]);
        Assert.Null(c.Error);
        Assert.False(c.JsonOutput);
        Assert.Null(c.Pipe);
        Assert.Equal("status", ParseJson(c).GetProperty("cmd").GetString());
    }

    [Fact]
    public void Limit_uses_start_then_stop()
    {
        var json = ParseJson(CliCommand.Parse(["limit", "55", "65"]));
        Assert.Equal("set", json.GetProperty("cmd").GetString());
        Assert.Equal(65, json.GetProperty("stopAt").GetInt32());
        Assert.Equal(55, json.GetProperty("resumeAt").GetInt32());
    }

    [Theory]
    [InlineData("on", true)]
    [InlineData("off", false)]
    public void Heat_sends_enabled(string arg, bool expected)
    {
        var json = ParseJson(CliCommand.Parse(["heat", arg]));
        Assert.Equal("heat", json.GetProperty("cmd").GetString());
        Assert.Equal(expected, json.GetProperty("enabled").GetBoolean());
    }

    [Theory]
    [InlineData("full", "fullOnce")]
    [InlineData("on", "protect")]
    [InlineData("off", "off")]
    public void Mode_commands_map_to_mode(string command, string expected)
    {
        var json = ParseJson(CliCommand.Parse([command]));
        Assert.Equal("mode", json.GetProperty("cmd").GetString());
        Assert.Equal(expected, json.GetProperty("mode").GetString());
    }

    [Fact]
    public void Help_is_marked_by_no_request_and_no_error()
    {
        var c = CliCommand.Parse(["help"]);
        Assert.Null(c.RequestJson);
        Assert.Null(c.Error);
    }

    [Fact]
    public void Options_work_before_and_after_the_command()
    {
        var c = CliCommand.Parse(["--json", "status", "--pipe", "BatteryGuard-test"]);
        Assert.True(c.JsonOutput);
        Assert.Equal("BatteryGuard-test", c.Pipe);
        Assert.Equal("status", ParseJson(c).GetProperty("cmd").GetString());
    }

    [Theory]
    [InlineData(new string[] { }, "Missing command")]
    [InlineData(new[] { "bogus" }, "Unknown command")]
    [InlineData(new[] { "limit" }, "Usage: batteryguard limit")]
    [InlineData(new[] { "limit", "55" }, "Usage: batteryguard limit")]
    [InlineData(new[] { "limit", "abc", "65" }, "whole numbers")]
    [InlineData(new[] { "limit", "55", "65", "70" }, "Usage: batteryguard limit")]
    [InlineData(new[] { "heat" }, "heat on|off")]
    [InlineData(new[] { "heat", "maybe" }, "heat on|off")]
    [InlineData(new[] { "full", "extra" }, "full takes no arguments")]
    [InlineData(new[] { "status", "extra" }, "status takes no arguments")]
    [InlineData(new[] { "status", "--pipe" }, "Missing value for --pipe")]
    [InlineData(new[] { "status", "--verbose" }, "Unknown option")]
    public void Bad_input_gives_an_error(string[] args, string fragment)
    {
        var c = CliCommand.Parse(args);
        Assert.Null(c.RequestJson);
        Assert.NotNull(c.Error);
        Assert.Contains(fragment, c.Error);
    }

    [Fact]
    public void Bad_input_keeps_json_flag_for_the_error_output()
    {
        var c = CliCommand.Parse(["--json", "bogus"]);
        Assert.True(c.JsonOutput);
        Assert.NotNull(c.Error);
    }
}
