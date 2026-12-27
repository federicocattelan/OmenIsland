using OmenIsland.Hardware.Power;

namespace OmenIsland.App.Presentation;

public static class PowerAlertText
{
    // Above this the CPU slows itself down, so a restart would not help.
    private const float HotCpuCelsius = 95;

    public static (string Title, string Detail) Describe(PowerLimitState state, float? cpuCelsius)
    {
        if (!state.IsLimited || state.Readings is not { } readings)
        {
            return ("", "");
        }

        var facts = new List<string>();
        if (state.Gpu)
        {
            facts.Add(readings is { GpuLimitWatts: { } limit, GpuDefaultWatts: { } normal } && limit < normal
                ? $"GPU a {limit:0} W su {normal:0} W"
                : "GPU frenata dall'alimentazione");
        }

        if (state.Cpu)
        {
            facts.Add($"CPU al {readings.CpuPerformancePercent:0}% della velocità base");
        }

        var fact = string.Join(", ", facts) + ".";
        if (readings.OnBattery)
        {
            return ("Potenza ridotta a batteria", $"{fact} Collega l'alimentatore.");
        }

        if (!state.Gpu && cpuCelsius >= HotCpuCelsius)
        {
            return ("CPU rallentata dal calore", $"{fact} Temperatura a {cpuCelsius:0}°C.");
        }

        var title = (state.Gpu, state.Cpu) switch
        {
            (true, true) => "Potenza di CPU e GPU limitata",
            (true, false) => "Potenza della GPU limitata",
            _ => "Potenza della CPU limitata"
        };
        return (title, $"{fact} Controlla l'alimentatore o riavvia il PC.");
    }
}
