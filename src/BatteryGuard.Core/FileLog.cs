using System.Globalization;
using System.Text;

namespace BatteryGuard.Core;

/// <summary>Thread-safe timestamped text log with one .old rotation above 1 MB.</summary>
public sealed class FileLog(string path, TimeProvider time)
{
    private const long MaxBytes = 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false);
    private readonly object _gate = new();

    public void Write(string message)
    {
        lock (_gate)
        {
            try
            {
                string stamp = time.GetLocalNow().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                byte[] bytes = Utf8.GetBytes(stamp + " " + message + Environment.NewLine);
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                if (File.Exists(path) && new FileInfo(path).Length > MaxBytes)
                    File.Move(path, path + ".old", overwrite: true);
                using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
                stream.Write(bytes, 0, bytes.Length);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException
                or System.Security.SecurityException or NotSupportedException or ArgumentException)
            {
            }
        }
    }
}
