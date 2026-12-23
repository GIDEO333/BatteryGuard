using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace BatteryGuard.Tray;

/// <summary>Windows 10 blur-behind backdrop via the undocumented SetWindowCompositionAttribute API.</summary>
public static class Backdrop
{
    private const int WcaAccentPolicy = 19;
    private const int AccentEnableBlurBehind = 3;
    private const int UlwAlpha = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public int GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point32 { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Size32 { public int X, Y; }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct BlendFunction
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ClrUsed;
        public uint ClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public BitmapInfoHeader Header;
        public uint Colors;
    }

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref Point32 pptDst, ref Size32 psize,
        IntPtr hdcSrc, ref Point32 pptSrc, int crKey, ref BlendFunction pblend, int dwFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr obj);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BitmapInfo info, uint usage,
        out IntPtr bits, IntPtr section, uint offset);

    [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory")]
    private static extern void CopyMemory(IntPtr destination, IntPtr source, UIntPtr length);

    /// <summary>False when Windows asks for solid colours instead of transparency.</summary>
    public static bool CanUseTransparency()
    {
        try
        {
            if (System.Windows.Forms.SystemInformation.HighContrast) return false;
            if (System.Windows.Forms.SystemInformation.TerminalServerSession) return false;
            if (System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus != System.Windows.Forms.PowerLineStatus.Online)
                return false;
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("EnableTransparency") is int enabled && enabled == 0) return false;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return true;
        }
    }

    /// <summary>Enables blur behind the window. False means use GroundSolid without an error message.</summary>
    public static bool EnableBlur(IntPtr hwnd)
    {
        try
        {
            var accent = new AccentPolicy
            {
                AccentState = AccentEnableBlurBehind,
                AccentFlags = 2,
                GradientColor = 0,
                AnimationId = 0,
            };
            int size = Marshal.SizeOf(accent);
            IntPtr pointer = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(accent, pointer, false);
                var data = new WindowCompositionAttributeData
                {
                    Attribute = WcaAccentPolicy,
                    Data = pointer,
                    SizeOfData = size,
                };
                return SetWindowCompositionAttribute(hwnd, ref data) != 0;
            }
            finally
            {
                Marshal.FreeHGlobal(pointer);
            }
        }
        catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException or System.Runtime.InteropServices.SEHException)
        {
            return false;
        }
    }

    /// <summary>Reusable 32-bit DIB surface for single-call layered window updates.</summary>
    public sealed class LayeredSurface : IDisposable
    {
        private IntPtr _memDc;
        private IntPtr _bitmap;
        private IntPtr _oldBitmap;
        private IntPtr _bits;
        private readonly int _width;
        private readonly int _height;
        private readonly int _rowBytes;
        private bool _disposed;

        public int Width => _width;
        public int Height => _height;

        public LayeredSurface(int width, int height)
        {
            _width = width;
            _height = height;
            _rowBytes = width * 4;
            IntPtr screenDc = GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero) return;
            try
            {
                _memDc = CreateCompatibleDC(screenDc);
                if (_memDc == IntPtr.Zero) return;
                var info = new BitmapInfo
                {
                    Header = new BitmapInfoHeader
                    {
                        Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                        Width = width,
                        Height = -height,
                        Planes = 1,
                        BitCount = 32,
                        Compression = 0,
                    },
                };
                _bitmap = CreateDIBSection(screenDc, ref info, 0, out _bits, IntPtr.Zero, 0);
                if (_bitmap == IntPtr.Zero) return;
                _oldBitmap = SelectObject(_memDc, _bitmap);
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        public bool Update(IntPtr hwnd, Point location, Bitmap bitmap)
        {
            if (_disposed || _memDc == IntPtr.Zero || _bits == IntPtr.Zero) return false;
            if (bitmap.Width != _width || bitmap.Height != _height) return false;
            BitmapData data;
            try
            {
                data = bitmap.LockBits(new Rectangle(0, 0, _width, _height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            }
            catch (Exception e) when (e is ExternalException or ArgumentException)
            {
                return false;
            }
            try
            {
                if (data.Stride == _rowBytes)
                {
                    CopyMemory(_bits, data.Scan0, (UIntPtr)(_rowBytes * _height));
                }
                else
                {
                    byte[] row = new byte[_rowBytes];
                    for (int y = 0; y < _height; y++)
                    {
                        Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, _rowBytes);
                        Marshal.Copy(row, 0, IntPtr.Add(_bits, y * _rowBytes), _rowBytes);
                    }
                }
            }
            finally
            {
                bitmap.UnlockBits(data);
            }
            var size = new Size32 { X = _width, Y = _height };
            var destination = new Point32 { X = location.X, Y = location.Y };
            var source = new Point32 { X = 0, Y = 0 };
            var blend = new BlendFunction { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
            return UpdateLayeredWindow(hwnd, IntPtr.Zero, ref destination, ref size, _memDc, ref source, 0, ref blend, UlwAlpha);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_memDc != IntPtr.Zero && _oldBitmap != IntPtr.Zero)
                SelectObject(_memDc, _oldBitmap);
            if (_bitmap != IntPtr.Zero) DeleteObject(_bitmap);
            if (_memDc != IntPtr.Zero) DeleteDC(_memDc);
            _memDc = IntPtr.Zero;
            _bitmap = IntPtr.Zero;
            _bits = IntPtr.Zero;
            _oldBitmap = IntPtr.Zero;
        }
    }
}
