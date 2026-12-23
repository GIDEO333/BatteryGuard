using System.Globalization;
using System.Text.Json;

namespace BatteryGuard.Core;

/// <summary>Turns CLI arguments into a pipe request, a help marker (both null), or an error message.</summary>
public sealed record CliCommand(string? RequestJson, bool JsonOutput, string? Error, string? Pipe)
{
    public static CliCommand Parse(string[] args)
    {
        bool json = false;
        string? pipe = null;
        var positional = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg == "--json")
            {
                json = true;
            }
            else if (arg == "--pipe")
            {
                if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]))
                    return Fail("Missing value for --pipe.", json, pipe);
                pipe = args[++i];
            }
            else if (arg.StartsWith("--", StringComparison.Ordinal))
            {
                return Fail($"Unknown option: {arg}", json, pipe);
            }
            else
            {
                positional.Add(arg);
            }
        }

        if (positional.Count == 0) return Fail("Missing command. Try 'batteryguard help'.", json, pipe);
        string command = positional[0];
        switch (command)
        {
            case "help":
                if (positional.Count != 1) return Fail("help takes no arguments.", json, pipe);
                return new CliCommand(null, json, null, pipe);

            case "status":
                if (positional.Count != 1) return Fail("status takes no arguments.", json, pipe);
                return Request(JsonSerializer.Serialize(new { cmd = "status" }), json, pipe);

            case "limit":
                if (positional.Count != 3) return Fail("Usage: batteryguard limit <start> <stop>", json, pipe);
                if (!TryInt(positional[1], out int start) || !TryInt(positional[2], out int stop))
                    return Fail("limit needs two whole numbers.", json, pipe);
                return Request(JsonSerializer.Serialize(new { cmd = "set", stopAt = stop, resumeAt = start }),
                    json, pipe);

            case "heat":
                if (positional.Count != 2 || positional[1] is not ("on" or "off"))
                    return Fail("Usage: batteryguard heat on|off", json, pipe);
                return Request(JsonSerializer.Serialize(new { cmd = "heat", enabled = positional[1] == "on" }),
                    json, pipe);

            case "full":
                if (positional.Count != 1) return Fail("full takes no arguments.", json, pipe);
                return Request(Mode("fullOnce"), json, pipe);

            case "on":
                if (positional.Count != 1) return Fail("on takes no arguments.", json, pipe);
                return Request(Mode("protect"), json, pipe);

            case "off":
                if (positional.Count != 1) return Fail("off takes no arguments.", json, pipe);
                return Request(Mode("off"), json, pipe);

            default:
                return Fail($"Unknown command: {command}. Try 'batteryguard help'.", json, pipe);
        }
    }

    private static bool TryInt(string text, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);

    private static string Mode(string mode) => JsonSerializer.Serialize(new { cmd = "mode", mode });

    private static CliCommand Request(string json, bool jsonOutput, string? pipe) =>
        new(json, jsonOutput, null, pipe);

    private static CliCommand Fail(string error, bool jsonOutput, string? pipe) =>
        new(null, jsonOutput, error, pipe);
}
