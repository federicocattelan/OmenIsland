namespace OmenIsland.Hardware.Power;

/// <summary>Raw power signals. A null value means the signal could not be read.</summary>
/// <param name="OnBattery">Windows reports the charger as disconnected.</param>
/// <param name="GpuLimitWatts">Power limit the firmware currently enforces on the NVIDIA GPU.</param>
/// <param name="GpuDefaultWatts">Power limit the GPU was built for.</param>
/// <param name="GpuPowerBrake">The GPU reports that the power supply circuit is slowing it down.</param>
/// <param name="CpuBusyPercent">Total CPU utilisation.</param>
/// <param name="CpuPerformancePercent">Real CPU speed relative to the base clock; above 100 with boost.</param>
public sealed record PowerReadings(
    bool OnBattery,
    float? GpuLimitWatts,
    float? GpuDefaultWatts,
    bool GpuPowerBrake,
    double? CpuBusyPercent,
    double? CpuPerformancePercent);

public sealed record PowerLimitState(bool Gpu, bool Cpu, PowerReadings? Readings)
{
    public static PowerLimitState None { get; } = new(false, false, null);

    public bool IsLimited => Gpu || Cpu;
}
