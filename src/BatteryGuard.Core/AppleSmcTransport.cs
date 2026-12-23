using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace BatteryGuard.Core;

/// <summary>
/// Talks to the signed AppleSMC driver (\\.\APPLESMC). The driver allows ONE open handle at a time,
/// so every call opens, works and closes; error 5 means "busy" and is retried.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class AppleSmcTransport : ISmcTransport
{
    private const uint IoctlRead = 0x220000, IoctlWrite = 0x220004;

    public byte[] Read(string key)
    {
        using SafeFileHandle h = Open();
        var output = new byte[48];
        if (!DeviceIoControl(h, IoctlRead, Key(key), 4, output, (uint)output.Length, out uint n, IntPtr.Zero))
            throw new SmcException($"Read {key} failed.", Marshal.GetLastWin32Error());
        if (n is < 1 or > 32) throw new SmcException($"Read {key}: invalid length {n}.");
        return output[..(int)n];
    }

    public void Write(string key, byte[] data)
    {
        using SafeFileHandle h = Open();
        byte[] input = [.. Key(key), (byte)data.Length, .. data];
        var output = new byte[4];
        if (!DeviceIoControl(h, IoctlWrite, input, (uint)input.Length, output, 4, out _, IntPtr.Zero))
            throw new SmcException($"Write {key} failed.", Marshal.GetLastWin32Error());
    }

    private static byte[] Key(string key) => key.Length == 4
        ? Encoding.ASCII.GetBytes(key) : throw new ArgumentException("SMC keys have 4 characters.", nameof(key));

    private static SafeFileHandle Open()
    {
        for (int attempt = 0; ; attempt++)
        {
            SafeFileHandle h = CreateFile(@"\\.\APPLESMC", 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (!h.IsInvalid) return h;
            int error = Marshal.GetLastWin32Error();
            h.Dispose();
            if (error != 5 || attempt >= 40)
                throw new SmcException(error == 5 ? "SMC driver is busy (another SMC app is open)."
                                                  : "SMC driver is not available.", error);
            Thread.Sleep(50);
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[] input, uint inputSize,
        [Out] byte[] output, uint outputSize, out uint returned, IntPtr overlapped);
}
