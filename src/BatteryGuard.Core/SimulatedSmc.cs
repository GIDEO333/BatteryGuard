using System.Buffers.Binary;

namespace BatteryGuard.Core;

/// <summary>Fake SMC: charges while SoC is below BCLM on AC power, otherwise loses 0.2 % per step.</summary>
public sealed class SimulatedSmc : ISmcTransport
{
    public double Soc = 60, TempC = 32;
    public bool OnAc = true, TempAsFloat, RejectWrites;
    public byte Limit = 100;
    public List<string> Writes { get; } = [];
    public bool IsCharging => OnAc && Soc < Limit;

    public void Step() => Soc = Math.Clamp(Soc + (IsCharging ? 1 : -0.2), 0, 100);

    public byte[] Read(string key) => key switch
    {
        "BCLM" => [Limit],
        "BRSC" => U16((int)Soc),
        "B0AC" => U16(IsCharging ? 2000 : -100),
        "TB0T" when TempAsFloat => BitConverter.GetBytes((float)TempC),
        "TB0T" => U16((int)(TempC * 256)),
        "B0CT" => U16(312),
        "B0FC" => U16(8000),
        "B0DC" => [0x56, 0x22],   // 8790, little-endian on real hardware
        _ => throw new SmcException("no key " + key, 0x84),
    };

    public void Write(string key, byte[] data)
    {
        Writes.Add($"{key}={data[0]}");
        if (key == "BCLM" && !RejectWrites) Limit = data[0];
    }

    private static byte[] U16(int v)
    {
        var b = new byte[2];
        BinaryPrimitives.WriteInt16BigEndian(b, (short)v);
        return b;
    }
}
