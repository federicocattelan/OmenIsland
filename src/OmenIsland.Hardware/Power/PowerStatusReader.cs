using System.Runtime.InteropServices;

namespace OmenIsland.Hardware.Power;

/// <summary>
/// Reads the charger state, the NVIDIA power limit (NVML) and the CPU speed (PDH).
/// Works without elevation or a kernel driver. Not thread-safe: call it from one refresh at a time.
/// </summary>
public sealed class PowerStatusReader : IDisposable
{
    private readonly NvidiaPower _nvidia = new();
    private readonly CpuCounters _cpu = new();

    public PowerReadings Read()
    {
        var onBattery = GetSystemPowerStatus(out var status) && status.ACLineStatus == 0;
        var (limit, normal, brake) = _nvidia.Read();
        var (busy, speed) = _cpu.Read();
        return new PowerReadings(onBattery, limit, normal, brake, busy, speed);
    }

    public void Dispose()
    {
        _nvidia.Dispose();
        _cpu.Dispose();
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    private sealed class NvidiaPower : IDisposable
    {
        private const string Library = "nvml.dll";
        private const ulong PowerBrakeReason = 0x80;
        private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);

        private IntPtr _device;
        private bool _open;
        private DateTimeOffset _nextAttempt = DateTimeOffset.MinValue;

        public (float? Limit, float? Default, bool PowerBrake) Read()
        {
            try
            {
                if (!_open && !TryOpen())
                {
                    return default;
                }

                // Any failure (driver update, GPU gone) drops the session and retries later.
                if (nvmlDeviceGetEnforcedPowerLimit(_device, out var limit) != 0)
                {
                    Close();
                    return default;
                }

                float? normal = nvmlDeviceGetPowerManagementDefaultLimit(_device, out var value) == 0
                    ? value / 1000f
                    : null;
                var brake = nvmlDeviceGetCurrentClocksThrottleReasons(_device, out var reasons) == 0 &&
                            (reasons & PowerBrakeReason) != 0;
                return (limit / 1000f, normal, brake);
            }
            catch (Exception exception) when (
                exception is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                _open = false;
                _nextAttempt = DateTimeOffset.MaxValue;
                return default;
            }
        }

        public void Dispose()
        {
            if (_open)
            {
                Close();
            }
        }

        private bool TryOpen()
        {
            var now = DateTimeOffset.UtcNow;
            if (now < _nextAttempt)
            {
                return false;
            }

            _nextAttempt = now + RetryDelay;
            if (nvmlInit_v2() != 0)
            {
                return false;
            }

            if (nvmlDeviceGetHandleByIndex_v2(0, out _device) != 0)
            {
                nvmlShutdown();
                return false;
            }

            _open = true;
            return true;
        }

        private void Close()
        {
            _open = false;
            nvmlShutdown();
        }

        // System32 only: this process runs elevated and must not pick up a DLL from elsewhere.
        [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int nvmlInit_v2();

        [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int nvmlShutdown();

        [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);

        [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int nvmlDeviceGetEnforcedPowerLimit(IntPtr device, out uint milliwatts);

        [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int nvmlDeviceGetPowerManagementDefaultLimit(IntPtr device, out uint milliwatts);

        [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int nvmlDeviceGetCurrentClocksThrottleReasons(IntPtr device, out ulong reasons);
    }

    private sealed class CpuCounters : IDisposable
    {
        // Double, and do not cap at 100: boost clocks read above it.
        private const uint FormatDoubleNoCap = 0x00000200 | 0x00008000;

        private IntPtr _query;
        private readonly IntPtr _busy;
        private readonly IntPtr _speed;

        public CpuCounters()
        {
            if (PdhOpenQuery(IntPtr.Zero, IntPtr.Zero, out _query) != 0)
            {
                _query = IntPtr.Zero;
                return;
            }

            // English names, so it also works on a localized Windows.
            if (PdhAddEnglishCounter(_query, @"\Processor Information(_Total)\% Processor Time", IntPtr.Zero, out _busy) != 0 ||
                PdhAddEnglishCounter(_query, @"\Processor Information(_Total)\% Processor Performance", IntPtr.Zero, out _speed) != 0)
            {
                Dispose();
                return;
            }

            PdhCollectQueryData(_query);
        }

        public (double? Busy, double? Speed) Read() =>
            _query == IntPtr.Zero || PdhCollectQueryData(_query) != 0
                ? default
                : (Value(_busy), Value(_speed));

        public void Dispose()
        {
            if (_query != IntPtr.Zero)
            {
                PdhCloseQuery(_query);
                _query = IntPtr.Zero;
            }
        }

        private static double? Value(IntPtr counter) =>
            PdhGetFormattedCounterValue(counter, FormatDoubleNoCap, out _, out var value) == 0 && value.Status <= 1
                ? value.Double
                : null;

        [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhOpenQueryW")]
        private static extern uint PdhOpenQuery(IntPtr dataSource, IntPtr userData, out IntPtr query);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhAddEnglishCounterW")]
        private static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);

        [DllImport("pdh.dll")]
        private static extern uint PdhCollectQueryData(IntPtr query);

        [DllImport("pdh.dll")]
        private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, out uint type, out CounterValue value);

        [DllImport("pdh.dll")]
        private static extern uint PdhCloseQuery(IntPtr query);

        [StructLayout(LayoutKind.Explicit)]
        private struct CounterValue
        {
            [FieldOffset(0)]
            public uint Status;

            [FieldOffset(8)]
            public double Double;
        }
    }
}
