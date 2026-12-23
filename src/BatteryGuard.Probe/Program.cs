using BatteryGuard.Core;

// smcprobe                 read only
// smcprobe set <50-100>    write BCLM, then read it back
// smcprobe watch           print a line every 30 s until Ctrl+C
var smc = new AppleSmcTransport();
var battery = new SmcBattery(smc);
try
{
    if (args is ["set", var text] && int.TryParse(text, out int percent))
    {
        Console.WriteLine($"BCLM before: {battery.ReadLimit()}");
        battery.EnsureLimit(percent);
        Console.WriteLine($"BCLM after:  {battery.ReadLimit()}");
        return 0;
    }
    if (args is ["watch"])
    {
        while (true) { Console.WriteLine($"{DateTime.Now:HH:mm:ss} BCLM={battery.ReadLimit()} {battery.ReadBattery()}"); Thread.Sleep(30_000); }
    }
    if (args.Length != 0) { Console.Error.WriteLine("Usage: smcprobe [set <50-100> | watch]"); return 2; }

    foreach (string key in new[] { "BCLM", "BRSC", "B0AC", "TB0T", "B0CT", "B0FC", "B0DC" })
    {
        try { byte[] d = smc.Read(key); Console.WriteLine($"{key} len={d.Length} hex={Convert.ToHexString(d)}"); }
        catch (SmcException e) { Console.WriteLine($"{key} ERROR {e.Code}: {e.Message}"); }
    }
    Console.WriteLine(battery.ReadBattery());
    return 0;
}
catch (Exception e) when (e is SmcException or ArgumentException)
{
    Console.Error.WriteLine($"FAILED: {e.Message} (code {(e as SmcException)?.Code})");
    return 1;
}
