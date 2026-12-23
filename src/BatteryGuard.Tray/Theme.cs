using System.Drawing;
using System.Drawing.Text;
using System.Reflection;
using System.Runtime.InteropServices;
using BatteryGuard.Core.Ui;

namespace BatteryGuard.Tray;

/// <summary>Design tokens and embedded JetBrains Mono fonts.</summary>
public static class Theme
{
    public static readonly Color Ground = Color.FromArgb(204, 11, 14, 18);
    public static readonly Color GroundSolid = Color.FromArgb(255, 18, 22, 27);
    public static readonly Color Ink = Color.FromArgb(255, 237, 239, 241);
    public static readonly Color InkSoft = Color.FromArgb(255, 195, 201, 207);
    public static readonly Color Line = Color.FromArgb(36, 255, 255, 255);
    public static readonly Color Select = Color.FromArgb(26, 255, 255, 255);
    public static readonly Color TabActive = Color.FromArgb(36, 255, 255, 255);
    public static readonly Color CommandBg = Color.FromArgb(23, 255, 255, 255);
    public static readonly Color HoverBg = Color.FromArgb(15, 255, 255, 255);
    public static readonly Color Charge = Color.FromArgb(255, 143, 214, 189);
    public static readonly Color Band = Color.FromArgb(255, 243, 183, 94);
    public static readonly Color BandBar = Color.FromArgb(158, 243, 183, 94);
    public static readonly Color BandFill = Color.FromArgb(66, 243, 183, 94);
    public static readonly Color Heat = Color.FromArgb(255, 255, 144, 104);
    public static readonly Color Idle = Color.FromArgb(255, 174, 182, 189);
    public static readonly Color EmptyBar = Color.FromArgb(41, 255, 255, 255);
    public static readonly Color Border = Color.FromArgb(56, 255, 255, 255);

    // Solid colours only for the tray menu (no alpha blending over the desktop).
    public static readonly Color MenuSelect = Color.FromArgb(255, 42, 46, 52);
    public static readonly Color MenuBorder = Color.FromArgb(255, 52, 57, 64);

    private static readonly List<PrivateFontCollection> Collections = [];
    private static readonly List<GCHandle> Pins = [];
    private static readonly FontFamily Family = LoadFamily();

    public static Color ToneColor(Tone tone) => tone switch
    {
        Tone.Charge => Charge,
        Tone.Heat => Heat,
        _ => Idle,
    };

    public static Font Regular(float pixelSize) => new(Family, pixelSize, FontStyle.Regular, GraphicsUnit.Pixel);

    public static Font Bold(float pixelSize)
    {
        FontStyle style = Family.IsStyleAvailable(FontStyle.Bold) ? FontStyle.Bold : FontStyle.Regular;
        return new Font(Family, pixelSize, style, GraphicsUnit.Pixel);
    }

    private static FontFamily LoadFamily()
    {
        try
        {
            var collection = new PrivateFontCollection();
            var pins = new List<GCHandle>();
            foreach (string name in new[]
            {
                "BatteryGuard.Tray.Fonts.JetBrainsMono-Regular.ttf",
                "BatteryGuard.Tray.Fonts.JetBrainsMono-Bold.ttf",
            })
            {
                using Stream? stream = typeof(Theme).Assembly.GetManifestResourceStream(name);
                if (stream is null) throw new InvalidOperationException("Missing font resource " + name);
                byte[] bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);
                var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                pins.Add(pin);
                collection.AddMemoryFont(pin.AddrOfPinnedObject(), bytes.Length);
            }
            if (collection.Families.Length == 0) throw new InvalidOperationException("No font family loaded.");
            Collections.Add(collection);
            Pins.AddRange(pins);
            return collection.Families.FirstOrDefault(f => f.Name.Contains("JetBrains", StringComparison.OrdinalIgnoreCase))
                ?? collection.Families[0];
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or ExternalException or ArgumentException)
        {
            foreach (var pin in Pins) pin.Free();
            Pins.Clear();
            try { return new FontFamily("Consolas"); }
            catch (ArgumentException) { return FontFamily.GenericMonospace; }
        }
    }
}
