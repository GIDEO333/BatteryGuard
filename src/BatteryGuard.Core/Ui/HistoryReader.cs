using System.Globalization;

namespace BatteryGuard.Core.Ui;

/// <summary>Average of one bar; null = no data in that period (draw nothing).</summary>
public readonly record struct HistoryBar(double? Soc, double? TempC);

public static class HistoryReader
{
    public const int Bars = 78;

    /// <summary>Reads the CSV files of the period that ends at <paramref name="now"/> (local time). Damaged lines are skipped.</summary>
    public static HistoryBar[] Read(string directory, DateTime now, int hours)
    {
        DateTime from = now.AddHours(-hours);
        double seconds = hours * 3600.0;
        var soc = new (double Sum, int N)[Bars];
        var temp = new (double Sum, int N)[Bars];
        for (DateTime day = from.Date; day <= now.Date; day = day.AddDays(1))
        {
            foreach (string line in Lines(Path.Combine(directory, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".csv")))
            {
                string[] c = line.Split(',');
                if (c.Length < 4 || !TimeSpan.TryParseExact(c[0], @"hh\:mm\:ss", CultureInfo.InvariantCulture, out var time)) continue;
                DateTime at = day + time;
                if (at <= from || at > now) continue;
                int i = Math.Clamp((int)((at - from).TotalSeconds / seconds * Bars), 0, Bars - 1);
                if (Value(c[1], 0, 100) is { } s) soc[i] = (soc[i].Sum + s, soc[i].N + 1);
                if (Value(c[3], 0, 90) is { } t) temp[i] = (temp[i].Sum + t, temp[i].N + 1);
            }
        }
        var bars = new HistoryBar[Bars];
        for (int i = 0; i < Bars; i++) bars[i] = new(Average(soc[i]), Average(temp[i]));
        return bars;
    }

    /// <summary>Axis range that always shows the data and the 55-65 band.</summary>
    public static (double Low, double High) SocRange(HistoryBar[] bars, int start, int stop)
    {
        double low = start, high = stop;
        foreach (var b in bars) if (b.Soc is { } v) { low = Math.Min(low, v); high = Math.Max(high, v); }
        return (Math.Max(0, low - 10), Math.Min(100, high + 5));
    }

    public static (double Low, double High) TempRange(HistoryBar[] bars, double pauseC)
    {
        double low = 25, high = pauseC;
        foreach (var b in bars) if (b.TempC is { } v) { low = Math.Min(low, v - 2); high = Math.Max(high, v); }
        return (low, high + 3);
    }

    private static List<string> Lines(string path)
    {
        var lines = new List<string>();
        try
        {
            using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            while (reader.ReadLine() is { } line) lines.Add(line);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return lines;
    }

    private static double? Value(string s, double min, double max) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v >= min && v <= max ? v : null;

    private static double? Average((double Sum, int N) x) => x.N == 0 ? null : x.Sum / x.N;
}
