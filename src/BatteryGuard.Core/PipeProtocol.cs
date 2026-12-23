using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BatteryGuard.Core;

/// <summary>One reply line. Used by the service to answer and by the CLI and tray to read answers.</summary>
public sealed record GuardReply
{
    public bool Ok { get; init; }
    public string? Error { get; init; }
    public EngineHealth? Health { get; init; }
    public GuardState? State { get; init; }
    public int? Soc { get; init; }
    public int? Limit { get; init; }
    public int? CurrentMa { get; init; }
    public double? TempC { get; init; }
    public int? Cycles { get; init; }
    public int? HealthPercent { get; init; }
    public int? StopAt { get; init; }
    public int? ResumeAt { get; init; }
    public bool? Heat { get; init; }
    public double? HeatPauseC { get; init; }
    public double? HeatResumeC { get; init; }
    public GuardMode? Mode { get; init; }

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>Null when the text is not a valid reply.</summary>
    public static GuardReply? Parse(string text)
    {
        try { return JsonSerializer.Deserialize<GuardReply>(text, Json); }
        catch (JsonException) { return null; }
    }

    public static GuardReply Failure(string error) => new() { Error = error };

    /// <summary>Ok means "the request was handled"; SMC trouble is in Health and Error.</summary>
    public static GuardReply From(EngineStatus s) => new()
    {
        Ok = true, Error = s.Error, Health = s.Health, State = s.State, Limit = s.Limit,
        Soc = s.Battery?.Soc, CurrentMa = s.Battery?.CurrentMa, Cycles = s.Battery?.CycleCount,
        TempC = s.Battery?.TempC is { } t ? Math.Round(t, 1) : null, HealthPercent = s.Battery?.HealthPercent,
        StopAt = s.Settings.StopAt, ResumeAt = s.Settings.ResumeAt, Mode = s.Settings.Mode,
        Heat = s.Settings.HeatProtection, HeatPauseC = s.Settings.HeatPauseC, HeatResumeC = s.Settings.HeatResumeC,
    };
}

/// <summary>Turns one request line into one reply line. Never throws for bad input.</summary>
public static class PipeProtocol
{
    public const int MaxBytes = 4096;

    public static string Handle(string line, GuardEngine engine)
    {
        try
        {
            using var doc = JsonDocument.Parse(line, new JsonDocumentOptions { MaxDepth = 4 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Fail("Request must be a JSON object.");
            var now = engine.Status.Settings;
            GuardSettings? next = Text(root, "cmd") switch
            {
                "status" => null,
                "set" => now with { StopAt = Whole(root, "stopAt"), ResumeAt = Whole(root, "resumeAt") },
                "heat" => now with
                {
                    HeatProtection = Flag(root, "enabled"),
                    HeatPauseC = Number(root, "pauseC") ?? now.HeatPauseC,
                    HeatResumeC = Number(root, "resumeC") ?? now.HeatResumeC,
                },
                "mode" => now with { Mode = Mode(Text(root, "mode")) },
                _ => throw new FormatException("Unknown command."),
            };
            return GuardReply.From(next is null ? engine.Status : engine.Update(next)).ToJson();
        }
        catch (JsonException) { return Fail("Invalid JSON."); }
        catch (FormatException e) { return Fail(e.Message); }
        catch (ArgumentException e) { return Fail(e.Message.Split(" (Parameter")[0]); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Fail("Could not save settings."); }
    }

    private static string Fail(string error) => GuardReply.Failure(error).ToJson();

    private static string Text(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : throw new FormatException($"\"{name}\" must be text.");

    private static int Whole(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i) ? i : throw new FormatException($"\"{name}\" must be a whole number.");

    private static bool Flag(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : throw new FormatException($"\"{name}\" must be true or false.");

    private static double? Number(JsonElement o, string name) =>
        !o.TryGetProperty(name, out var v) ? null : v.ValueKind == JsonValueKind.Number ? v.GetDouble() : throw new FormatException($"\"{name}\" must be a number.");

    private static GuardMode Mode(string text) => text switch
    {
        "protect" => GuardMode.Protect,
        "fullOnce" => GuardMode.FullOnce,
        "off" => GuardMode.Off,
        _ => throw new FormatException("\"mode\" must be protect, fullOnce or off."),
    };
}
