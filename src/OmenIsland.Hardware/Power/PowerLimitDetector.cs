using OmenIsland.Hardware.Models;

namespace OmenIsland.Hardware.Power;

/// <summary>
/// Decides whether the CPU or GPU gets less power than the selected profile should give.
/// Measured on the Victus 16-e (RTX 3050, 60 W default):
/// Performance 75 W, Default 60 W, Eco and Quiet 30 W, battery 30 W whatever the profile.
/// Loaded CPU speed is 116-123% in Performance/Default and 93-99% in Eco, Quiet and on battery.
/// </summary>
public sealed class PowerLimitDetector
{
    // Firmware needs 2-4 s to apply a profile or charger change; wait it out.
    public static readonly TimeSpan Persistence = TimeSpan.FromSeconds(5);

    private const float LimitTolerance = 0.9f;
    private const double CpuLoadedPercent = 50;
    private const double CpuSlowPercent = 80;

    private (PerformanceProfile? Profile, bool OnBattery)? _context;
    private DateTimeOffset? _gpuSince;
    private DateTimeOffset? _cpuSince;
    private bool _cpuLatched;

    public PowerLimitState Update(
        PowerReadings? readings,
        PerformanceProfile? profile,
        DateTimeOffset now)
    {
        if (readings is null)
        {
            Reset();
            return PowerLimitState.None;
        }

        if (_context != (profile, readings.OnBattery))
        {
            Reset();
            _context = (profile, readings.OnBattery);
        }

        var gpu = Persisted(ref _gpuSince, IsGpuLimited(readings, profile), now);
        var cpu = UpdateCpu(readings, profile, now);
        return gpu || cpu
            ? new PowerLimitState(gpu, cpu, readings)
            : PowerLimitState.None;
    }

    /// <summary>Eco and Quiet lower the limit on purpose, so they never count as limited.</summary>
    public static bool IsGpuLimited(PowerReadings readings, PerformanceProfile? profile)
    {
        if (!ExpectsFullPower(profile))
        {
            return false;
        }

        return readings.GpuPowerBrake ||
               (readings.GpuLimitWatts is { } limit &&
                readings.GpuDefaultWatts is { } normal &&
                normal > 0 &&
                limit < normal * LimitTolerance);
    }

    private static bool ExpectsFullPower(PerformanceProfile? profile) =>
        profile is PerformanceProfile.Default or PerformanceProfile.Performance;

    private bool UpdateCpu(PowerReadings readings, PerformanceProfile? profile, DateTimeOffset now)
    {
        if (!ExpectsFullPower(profile) ||
            readings.CpuPerformancePercent is not { } speed ||
            speed >= CpuSlowPercent)
        {
            _cpuSince = null;
            _cpuLatched = false;
            return false;
        }

        // A slow clock only means something under load. Once seen, it stays until the CPU speeds up.
        var loaded = readings.CpuBusyPercent >= CpuLoadedPercent;
        _cpuLatched |= Persisted(ref _cpuSince, loaded, now);
        return _cpuLatched;
    }

    private static bool Persisted(ref DateTimeOffset? since, bool active, DateTimeOffset now)
    {
        if (!active)
        {
            since = null;
            return false;
        }

        since ??= now;
        return now - since >= Persistence;
    }

    private void Reset()
    {
        _context = null;
        _gpuSince = null;
        _cpuSince = null;
        _cpuLatched = false;
    }
}
