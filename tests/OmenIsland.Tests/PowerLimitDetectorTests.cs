using OmenIsland.App.Presentation;
using OmenIsland.Hardware.Models;
using OmenIsland.Hardware.Power;

namespace OmenIsland.Tests;

public sealed class PowerLimitDetectorTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch;

    // Values recorded on the Victus 16-e with every core loaded.
    [Theory]
    [InlineData(PerformanceProfile.Performance, false, 75, 118, false)]
    [InlineData(PerformanceProfile.Default, false, 60, 117, false)]
    [InlineData(PerformanceProfile.Eco, false, 30, 97, false)]
    [InlineData(PerformanceProfile.Quiet, false, 30, 97, false)]
    [InlineData(PerformanceProfile.Performance, true, 30, 94, true)]
    [InlineData(PerformanceProfile.Performance, false, 30, 118, true)]
    [InlineData(PerformanceProfile.Default, false, 30, 118, true)]
    public void GpuLimitIsJudgedAgainstTheProfile(
        PerformanceProfile profile, bool onBattery, float limit, double speed, bool limited)
    {
        var state = Settle(new PowerLimitDetector(), Readings(limit, speed, onBattery), profile);

        Assert.Equal(limited, state.Gpu);
        Assert.False(state.Cpu);
    }

    [Fact]
    public void ShortDropIsIgnoredAndRecoveryIsImmediate()
    {
        var detector = new PowerLimitDetector();
        var low = Readings(30, 118);

        Assert.False(detector.Update(low, PerformanceProfile.Default, Start).IsLimited);
        Assert.False(detector.Update(low, PerformanceProfile.Default, Start.AddSeconds(4)).IsLimited);
        Assert.True(detector.Update(low, PerformanceProfile.Default, Start.AddSeconds(5)).IsLimited);
        Assert.False(detector.Update(Readings(60, 118), PerformanceProfile.Default, Start.AddSeconds(6)).IsLimited);
    }

    [Fact]
    public void ProfileOrChargerChangeRestartsTheWait()
    {
        var detector = new PowerLimitDetector();
        Assert.True(Settle(detector, Readings(30, 97), PerformanceProfile.Performance).IsLimited);

        Assert.False(detector.Update(
            Readings(30, 97), PerformanceProfile.Default, Start.AddSeconds(6)).IsLimited);
        Assert.False(detector.Update(
            Readings(30, 97, onBattery: true), PerformanceProfile.Default, Start.AddSeconds(12)).IsLimited);
    }

    [Fact]
    public void UnknownReadingsOrProfileNeverAlert()
    {
        var unreadable = new PowerReadings(true, null, null, false, null, null);

        Assert.False(Settle(new PowerLimitDetector(), unreadable, PerformanceProfile.Performance).IsLimited);
        Assert.False(Settle(new PowerLimitDetector(), Readings(30, 40), null).IsLimited);
        Assert.False(new PowerLimitDetector().Update(null, PerformanceProfile.Performance, Start).IsLimited);
    }

    [Fact]
    public void SlowCpuNeedsLoadToAlertAndStaysUntilItSpeedsUp()
    {
        var detector = new PowerLimitDetector();
        Assert.False(Settle(detector, Readings(75, 45, busy: 10), PerformanceProfile.Performance).Cpu);

        detector = new PowerLimitDetector();
        Assert.True(Settle(detector, Readings(75, 45), PerformanceProfile.Performance).Cpu);
        Assert.True(detector.Update(
            Readings(75, 45, busy: 10), PerformanceProfile.Performance, Start.AddSeconds(6)).Cpu);
        Assert.False(detector.Update(
            Readings(75, 120, busy: 10), PerformanceProfile.Performance, Start.AddSeconds(7)).Cpu);
    }

    [Fact]
    public void TextNamesTheCauseAndTheRemedy()
    {
        var battery = PowerAlertText.Describe(
            new PowerLimitState(true, false, Readings(30, 94, onBattery: true)), 70);
        Assert.Equal("Potenza ridotta a batteria", battery.Title);
        Assert.Equal("GPU a 30 W su 60 W. Collega l'alimentatore.", battery.Detail);

        var stuck = PowerAlertText.Describe(new PowerLimitState(true, false, Readings(30, 118)), 70);
        Assert.Equal("Potenza della GPU limitata", stuck.Title);
        Assert.Contains("riavvia il PC", stuck.Detail);

        var hot = PowerAlertText.Describe(new PowerLimitState(false, true, Readings(75, 60)), 98);
        Assert.Equal("CPU rallentata dal calore", hot.Title);
        Assert.DoesNotContain("riavvia", hot.Detail);
    }

    [Fact]
    public void ReaderNeverThrows()
    {
        using var reader = new PowerStatusReader();
        reader.Read();
        Thread.Sleep(200);
        var readings = reader.Read();

        Assert.True(readings.GpuLimitWatts is null or > 0);
        Assert.True(readings.CpuPerformancePercent is null or >= 0);
    }

    private static PowerLimitState Settle(
        PowerLimitDetector detector, PowerReadings readings, PerformanceProfile? profile)
    {
        detector.Update(readings, profile, Start);
        return detector.Update(readings, profile, Start + PowerLimitDetector.Persistence);
    }

    private static PowerReadings Readings(
        float limit, double speed, bool onBattery = false, double busy = 100) =>
        new(onBattery, limit, 60, false, busy, speed);
}
