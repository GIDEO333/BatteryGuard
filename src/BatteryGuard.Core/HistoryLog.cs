using System.Globalization;
using System.Text;

namespace BatteryGuard.Core;

/// <summary>Per-day CSV history, at most one row per local minute. Disk failures return false.</summary>
public sealed class HistoryLog(string directory, TimeProvider time)
{
    private const string Header = "time,soc,currentMa,tempC,limit,state";
    private static readonly UTF8Encoding Utf8 = new(false);
    private readonly object _gate = new();
    private DateTime _lastMinute = DateTime.MinValue;
    private DateOnly? _cleanedDay;

    public bool Append(EngineStatus status)
    {
        if (status.Battery is null) return true;
        lock (_gate)
        {
            try
            {
                DateTimeOffset now = time.GetLocalNow();
                var minute = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0);
                if (minute == _lastMinute) return true;

                string date = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                Directory.CreateDirectory(directory);

                var day = DateOnly.FromDateTime(now.DateTime);
                if (_cleanedDay != day)
                {
                    DeleteOld(day);
                    _cleanedDay = day;
                }

                string path = Path.Combine(directory, date + ".csv");
                bool needsHeader = !File.Exists(path) || new FileInfo(path).Length == 0;
                BatteryReading b = status.Battery;
                string temp = b.TempC is { } t ? t.ToString("0.0", CultureInfo.InvariantCulture) : "";
                string limit = status.Limit is { } l ? l.ToString(CultureInfo.InvariantCulture) : "";
                string line = now.ToString("HH:mm:ss", CultureInfo.InvariantCulture)
                    + string.Create(CultureInfo.InvariantCulture, $",{b.Soc},{b.CurrentMa},{temp},{limit},{status.State}");

                using (var writer = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read), Utf8))
                {
                    if (needsHeader) writer.WriteLine(Header);
                    writer.WriteLine(line);
                }
                _lastMinute = minute;
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException
                or System.Security.SecurityException or NotSupportedException or ArgumentException)
            {
                return false;
            }
        }
    }

    private void DeleteOld(DateOnly today)
    {
        try
        {
            if (!Directory.Exists(directory)) return;
            var cutoff = today.AddDays(-90);
            foreach (string file in Directory.EnumerateFiles(directory, "*.csv"))
            {
                string name = Path.GetFileNameWithoutExtension(file);
                if (!DateOnly.TryParseExact(name, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) continue;
                if (date >= cutoff) continue;
                try { File.Delete(file); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
    }
}
