using System.Buffers.Binary;

namespace BatteryGuard.Core;

/// <summary>Raw access to the SMC. Implementations: AppleSmcTransport (real) and SimulatedSmc (tests).</summary>
public interface ISmcTransport
{
    byte[] Read(string key);
    void Write(string key, byte[] data);
}

public sealed class SmcException(string message, int code = 0) : Exception(message) { public int Code { get; } = code; }

public sealed record BatteryReading(int Soc, int CurrentMa, double? TempC, int? CycleCount, int? FullMah, int? DesignMah)
{
    public int? HealthPercent => FullMah is > 0 && DesignMah is > 0
        ? (int)Math.Round(100.0 * FullMah.Value / DesignMah.Value) : null;
}

/// <summary>The ONLY class that may call ISmcTransport.Write, and only for BCLM.</summary>
public sealed class SmcBattery(ISmcTransport smc)
{
    private const string LimitKey = "BCLM";

    public int ReadLimit()
    {
        byte[] d = smc.Read(LimitKey);
        if (d.Length != 1) throw new SmcException($"BCLM has length {d.Length}, expected 1.");
        return d[0];
    }

    /// <summary>Writes only when the value differs, then reads it back. Returns true when it wrote.</summary>
    public bool EnsureLimit(int percent)
    {
        if (percent is < GuardSettings.MinLimit or > GuardSettings.MaxLimit)
            throw new ArgumentOutOfRangeException(nameof(percent));
        if (ReadLimit() == percent) return false;
        smc.Write(LimitKey, [(byte)percent]);
        int actual = ReadLimit();
        if (actual != percent) throw new SmcException($"SMC kept {actual} instead of {percent}.");
        return true;
    }

    public BatteryReading ReadBattery()
    {
        int soc = U16("BRSC");
        if (soc > 100) throw new SmcException($"BRSC out of range: {soc}.");
        return new BatteryReading(soc, (short)U16("B0AC"), Temperature(), Try("B0CT"), Try("B0FC"), Swap(Try("B0DC")));
    }

    // B0DC is the one exception: little-endian (measured on MacBookPro16,1: 5622 = 8790 mAh).
    private static int? Swap(int? v) => v is null ? null : ((v & 0xFF) << 8) | (v >> 8);

    // Battery values on Intel Macs are big-endian.
    private int U16(string key)
    {
        byte[] d = smc.Read(key);
        if (d.Length != 2) throw new SmcException($"{key} has length {d.Length}, expected 2.");
        return BinaryPrimitives.ReadUInt16BigEndian(d);
    }

    private int? Try(string key) { try { return U16(key); } catch (SmcException) { return null; } }

    // The driver returns no type: 2 bytes = sp78 (big-endian, 1/256), 4 bytes = float (little-endian).
    private double? Temperature()
    {
        try
        {
            byte[] d = smc.Read("TB0T");
            double? c = d.Length switch
            {
                2 => BinaryPrimitives.ReadInt16BigEndian(d) / 256.0,
                4 => BinaryPrimitives.ReadSingleLittleEndian(d),
                _ => null,
            };
            return c is > 0 and < 90 ? c : null;
        }
        catch (SmcException) { return null; }
    }
}
