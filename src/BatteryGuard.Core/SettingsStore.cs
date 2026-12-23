using System.Text.Json;
using System.Text.Json.Serialization;

namespace BatteryGuard.Core;

/// <summary>settings.json. A missing, damaged or invalid file gives the defaults; saving is atomic.</summary>
public sealed class SettingsStore(string path)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    /// <summary>Warning is null when the file was fine or did not exist yet.</summary>
    public (GuardSettings Settings, string? Warning) Load()
    {
        try
        {
            if (!File.Exists(path)) return (new GuardSettings(), null);
            var s = JsonSerializer.Deserialize<GuardSettings>(File.ReadAllText(path), Json);
            string? error = s is null ? "File is empty." : s.Validate();
            return error is null ? (s!, null) : (new GuardSettings(), $"Settings ignored: {error}");
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return (new GuardSettings(), $"Settings ignored: {e.Message}");
        }
    }

    public void Save(GuardSettings settings)
    {
        if (settings.Validate() is { } error) throw new ArgumentException(error, nameof(settings));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, Json));
        File.Move(temp, path, overwrite: true);
    }
}
