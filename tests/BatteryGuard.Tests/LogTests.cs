using System.Globalization;
using BatteryGuard.Core;
using Xunit;

namespace BatteryGuard.Tests;

public class LogTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "bg-log-" + Guid.NewGuid().ToString("N"));
        public TempDir() => Directory.CreateDirectory(Path);
        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static EngineStatus Status(int soc = 60, int current = -100, double? temp = 33.5, int? limit = 55,
        GuardState? state = GuardState.Holding, BatteryReading? battery = null) =>
        new(EngineHealth.Ok, state, battery ?? new BatteryReading(soc, current, temp, 312, 8000, 8790), limit,
            new GuardSettings(), null, DateTimeOffset.UnixEpoch);

    [Fact]
    public void Same_minute_is_one_row_then_next_minute_adds_a_row()
    {
        using var dir = new TempDir();
        var clock = new Clock();
        var log = new HistoryLog(dir.Path, clock);
        Assert.True(log.Append(Status()));
        clock.Now = clock.Now.AddSeconds(30);
        Assert.True(log.Append(Status()));
        string file = Path.Combine(dir.Path, "2026-12-23.csv");
        Assert.Equal(2, File.ReadAllLines(file).Length);
        clock.Now = clock.Now.AddSeconds(30);
        Assert.True(log.Append(Status()));
        Assert.Equal(3, File.ReadAllLines(file).Length);
    }

    [Fact]
    public void Header_is_written_only_once()
    {
        using var dir = new TempDir();
        var clock = new Clock();
        var log = new HistoryLog(dir.Path, clock);
        log.Append(Status());
        clock.Now = clock.Now.AddMinutes(1);
        log.Append(Status());
        clock.Now = clock.Now.AddMinutes(1);
        new HistoryLog(dir.Path, clock).Append(Status());
        string[] lines = File.ReadAllLines(Path.Combine(dir.Path, "2026-12-23.csv"));
        Assert.Equal("time,soc,currentMa,tempC,limit,state", lines[0]);
        Assert.Equal(1, lines.Count(l => l == "time,soc,currentMa,tempC,limit,state"));
        Assert.Equal(4, lines.Length);
    }

    [Fact]
    public void Numbers_use_invariant_format_under_id_ID()
    {
        using var dir = new TempDir();
        CultureInfo oldCulture = CultureInfo.CurrentCulture;
        CultureInfo oldUi = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("id-ID");
            var log = new HistoryLog(dir.Path, new Clock());
            Assert.True(log.Append(Status(soc: 60, current: -100, temp: 33.5, limit: 55, state: GuardState.Holding)));
            string line = File.ReadAllLines(Path.Combine(dir.Path, "2026-12-23.csv"))[1];
            Assert.Equal("09:00:00,60,-100,33.5,55,Holding", line);
        }
        finally
        {
            CultureInfo.CurrentCulture = oldCulture;
            CultureInfo.CurrentUICulture = oldUi;
        }
    }

    [Fact]
    public void Files_older_than_90_days_are_deleted_on_a_new_day()
    {
        using var dir = new TempDir();
        var clock = new Clock();
        var today = new DateOnly(2026, 12, 23);
        string old = Path.Combine(dir.Path, today.AddDays(-91).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".csv");
        string recent = Path.Combine(dir.Path, today.AddDays(-89).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".csv");
        string notes = Path.Combine(dir.Path, "notes.txt");
        File.WriteAllText(old, "old");
        File.WriteAllText(recent, "recent");
        File.WriteAllText(notes, "notes");
        Assert.True(new HistoryLog(dir.Path, clock).Append(Status()));
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(recent));
        Assert.True(File.Exists(notes));
    }

    [Fact]
    public void Unwritable_folder_returns_false_without_throwing()
    {
        using var dir = new TempDir();
        string blocker = Path.Combine(dir.Path, "blocker");
        File.WriteAllText(blocker, "x");
        var log = new HistoryLog(Path.Combine(blocker, "history"), new Clock());
        Assert.False(log.Append(Status()));
    }

    [Fact]
    public void FileLog_rotates_above_1MB_and_keeps_one_old_file()
    {
        using var dir = new TempDir();
        string path = Path.Combine(dir.Path, "batteryguard.log");
        var log = new FileLog(path, new Clock());
        string message = new('x', 1000);
        for (int i = 0; i < 3200; i++) log.Write(message);
        Assert.True(File.Exists(path + ".old"));
        Assert.True(new FileInfo(path + ".old").Length > 1024 * 1024);
        Assert.Single(Directory.GetFiles(dir.Path, "*.old"));
        Assert.True(File.Exists(path));
    }
}
