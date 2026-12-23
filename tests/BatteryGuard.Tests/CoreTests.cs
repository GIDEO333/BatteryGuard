using System.Buffers.Binary;
using BatteryGuard.Core;
using Xunit;

namespace BatteryGuard.Tests;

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

public class CoreTests
{
    private static readonly GuardSettings S = new();

    [Theory]
    [InlineData(40, 65, GuardState.Charging)]
    [InlineData(55, 65, GuardState.Charging)]
    [InlineData(60, 55, GuardState.Holding)]   // first call between levels: hold
    [InlineData(65, 55, GuardState.Holding)]
    [InlineData(100, 55, GuardState.Holding)]
    public void First_decision(int soc, int limit, GuardState state) =>
        Assert.Equal(new GuardDecision(limit, state), new ChargePolicy().Decide(S, soc, 30));

    [Fact]
    public void Sailing_has_two_levels()
    {
        var p = new ChargePolicy();
        Assert.Equal(65, p.Decide(S, 55, 30).Limit);
        Assert.Equal(65, p.Decide(S, 64, 30).Limit);
        Assert.Equal(55, p.Decide(S, 65, 30).Limit);
        Assert.Equal(55, p.Decide(S, 56, 30).Limit);
        Assert.Equal(65, p.Decide(S, 55, 30).Limit);
    }

    [Fact]
    public void Heat_pauses_and_resumes_with_a_gap()
    {
        var p = new ChargePolicy();
        Assert.Equal(GuardState.Charging, p.Decide(S, 54, 39.9).State);
        Assert.Equal(new GuardDecision(50, GuardState.HeatPause), p.Decide(S, 54, 40));
        Assert.Equal(GuardState.HeatPause, p.Decide(S, 54, 38).State);
        Assert.Equal(GuardState.Charging, p.Decide(S, 54, 37).State);
        Assert.Equal(GuardState.HeatPause, p.Decide(S, 54, 45).State);
        Assert.Equal(GuardState.Charging, p.Decide(S, 54, null).State);
    }

    [Fact]
    public void Full_once_finishes_then_protects()
    {
        var p = new ChargePolicy();
        var full = S with { Mode = GuardMode.FullOnce };
        Assert.Equal(new GuardDecision(100, GuardState.FullOnce), p.Decide(full, 99, 30));
        Assert.Equal(new GuardDecision(55, GuardState.Holding, true), p.Decide(full, 100, 30));
        Assert.Equal(new GuardDecision(55, GuardState.Holding), p.Decide(S, 100, 30));
    }

    [Fact]
    public void Off_means_100() => Assert.Equal(100, new ChargePolicy().Decide(S with { Mode = GuardMode.Off }, 80, 50).Limit);

    [Theory]
    [InlineData(54, 50)]
    [InlineData(101, 60)]
    [InlineData(60, 49)]
    [InlineData(60, 56)]
    public void Bad_settings_are_rejected(int stop, int resume)
    {
        Assert.NotNull((S with { StopAt = stop, ResumeAt = resume }).Validate());
        Assert.Throws<ArgumentException>(() => new ChargePolicy().Decide(S with { StopAt = stop, ResumeAt = resume }, 60, 30));
    }

    [Theory]
    [InlineData(49)]
    [InlineData(101)]
    public void Limit_outside_50_100_never_reaches_the_smc(int percent)
    {
        var smc = new SimulatedSmc();
        Assert.Throws<ArgumentOutOfRangeException>(() => new SmcBattery(smc).EnsureLimit(percent));
        Assert.Empty(smc.Writes);
    }

    [Fact]
    public void Same_limit_is_not_written_again()
    {
        var smc = new SimulatedSmc { Limit = 65 };
        Assert.False(new SmcBattery(smc).EnsureLimit(65));
        Assert.Empty(smc.Writes);
    }

    [Fact]
    public void Ignored_write_is_reported() =>
        Assert.Throws<SmcException>(() => new SmcBattery(new SimulatedSmc { RejectWrites = true }).EnsureLimit(65));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reading_is_decoded(bool asFloat)
    {
        var r = new SmcBattery(new SimulatedSmc { Soc = 60, Limit = 55, TempC = 33.5, TempAsFloat = asFloat }).ReadBattery();
        Assert.Equal((60, -100, 33.5, 312, 91), (r.Soc, r.CurrentMa, r.TempC, r.CycleCount, r.HealthPercent));
    }

    [Fact]
    public void Long_run_stays_in_range_with_few_writes()
    {
        var smc = new SimulatedSmc { Soc = 40 };
        var battery = new SmcBattery(smc);
        var policy = new ChargePolicy();
        double min = 100, max = 0;
        for (int i = 0; i < 2000; i++)
        {
            var r = battery.ReadBattery();
            battery.EnsureLimit(policy.Decide(S, r.Soc, r.TempC).Limit);
            smc.Step();
            if (i > 50) { min = Math.Min(min, smc.Soc); max = Math.Max(max, smc.Soc); }
        }
        Assert.InRange(min, 54, 56);
        Assert.InRange(max, 64, 66);
        Assert.All(smc.Writes, w => Assert.StartsWith("BCLM=", w));
        Assert.InRange(smc.Writes.Count, 10, 80);
    }
}
