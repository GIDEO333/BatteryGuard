using BatteryGuard.Core;
using BatteryGuard.Service;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

bool simulate = false;
string? data = null;
string? pipe = null;
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--simulate") simulate = true;
    else if (args[i] == "--data" && i + 1 < args.Length) data = args[++i];
    else if (args[i] == "--pipe" && i + 1 < args.Length) pipe = args[++i];
}

string defaultData = simulate
    ? Path.Combine(Path.GetTempPath(), "BatteryGuard-sim")
    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "BatteryGuard");
string directory = Path.GetFullPath(data ?? defaultData);
Directory.CreateDirectory(directory);

var time = TimeProvider.System;
var log = new FileLog(Path.Combine(directory, "batteryguard.log"), time);
ISmcTransport smc = simulate ? new SimulatedSmc { Soc = 60 } : new AppleSmcTransport();
var store = new SettingsStore(Path.Combine(directory, "settings.json"));
var engine = new GuardEngine(smc, store, time, log.Write);
var history = new HistoryLog(Path.Combine(directory, "history"), time);
var worker = new GuardWorker(engine, history, log, smc as SimulatedSmc,
    simulate ? TimeSpan.FromSeconds(1) : TimeSpan.FromSeconds(30), time);
string pipeName = pipe ?? (simulate ? "BatteryGuard-sim" : PipeClient.DefaultPipe);
var pipeServer = new PipeServer(engine, pipeName, log);

HostApplicationBuilder builder = Host.CreateApplicationBuilder();
builder.Services.AddWindowsService(options => options.ServiceName = "BatteryGuard");
builder.Services.AddHostedService(_ => pipeServer);
builder.Services.AddHostedService(_ => worker);
using IHost host = builder.Build();
await host.RunAsync();
