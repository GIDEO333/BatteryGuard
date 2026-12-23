using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using BatteryGuard.Core;

Console.OutputEncoding = new UTF8Encoding(false);

CliCommand cmd = CliCommand.Parse(args);
if (cmd.Error is not null)
{
    WriteError(cmd.Error, cmd.JsonOutput);
    return 2;
}
if (cmd.RequestJson is null)
{
    Console.WriteLine("Usage: batteryguard status [--json] [--pipe <name>]");
    Console.WriteLine("       batteryguard limit <start> <stop> | heat on|off | full | on | off | help");
    return 0;
}

string pipe = cmd.Pipe ?? PipeClient.DefaultPipe;
GuardReply? reply = await PipeClient.SendAsync(cmd.RequestJson, pipe);
if (reply is null)
{
    WriteError($"BatteryGuard service is not running (pipe '{pipe}').", cmd.JsonOutput);
    return 3;
}

if (cmd.JsonOutput) Console.WriteLine(reply.ToJson());

if (!reply.Ok)
{
    string error = reply.Error ?? "Request failed.";
    Console.Error.WriteLine("Error: " + error);
    return 1;
}

if (!cmd.JsonOutput) WriteHuman(reply);
return reply.Health is EngineHealth.Error or EngineHealth.Conflict ? 4 : 0;

static void WriteHuman(GuardReply r)
{
    string soc = r.Soc?.ToString(CultureInfo.InvariantCulture) ?? "?";
    string start = r.ResumeAt?.ToString(CultureInfo.InvariantCulture) ?? "?";
    string stop = r.StopAt?.ToString(CultureInfo.InvariantCulture) ?? "?";
    string range = $" (limit {start}-{stop}%)";
    string title = r.State switch
    {
        GuardState.Holding => $"Holding at {soc}%{range}",
        GuardState.Charging => $"Charging to {stop}%{range}",
        GuardState.HeatPause => $"Charging paused: too hot{range}",
        GuardState.FullOnce => $"Charging to 100% once{range}",
        GuardState.Off => $"Protection is off{range}",
        _ => $"Service health: {r.Health?.ToString().ToLowerInvariant() ?? "unknown"}",
    };
    Console.WriteLine(title);

    var parts = new List<string>();
    if (r.TempC is double t) parts.Add(t.ToString("0.0", CultureInfo.InvariantCulture) + "°C");
    if (r.HealthPercent is int h) parts.Add($"health {h}%");
    if (r.Cycles is int c) parts.Add($"{c} cycles");
    if (parts.Count > 0) Console.WriteLine(string.Join(", ", parts));

    if (r.Health is EngineHealth.Error or EngineHealth.Conflict)
        Console.WriteLine(r.Error ?? $"SMC health is {r.Health.Value.ToString().ToLowerInvariant()}.");
}

static void WriteError(string message, bool json)
{
    Console.Error.WriteLine("Error: " + message);
    if (json) Console.WriteLine(JsonSerializer.Serialize(new { ok = false, error = message },
        new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
}
