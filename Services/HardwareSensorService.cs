using System.Runtime.InteropServices;
using System.Text;

namespace PulseBoost.Services;

public sealed class GpuMetrics
{
    public bool IsAvailable { get; init; }
    public string Name { get; init; } = string.Empty;
    public double UsagePercent { get; init; }
    public double TemperatureC { get; init; }
    public double VramUsedGb { get; init; }
    public double VramTotalGb { get; init; }
}

public sealed class HardwareSensorService : IDisposable
{
    private const uint NVML_TEMPERATURE_GPU = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct NvmlUtilization
    {
        public uint Gpu;
        public uint Memory;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NvmlMemory
    {
        public ulong Total;
        public ulong Free;
        public ulong Used;
    }

    [DllImport("nvml.dll", EntryPoint = "nvmlInit_v2")]
    private static extern int NvmlInit();

    [DllImport("nvml.dll", EntryPoint = "nvmlShutdown")]
    private static extern int NvmlShutdown();

    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByIndex_v2")]
    private static extern int NvmlDeviceGetHandleByIndex(uint index, out IntPtr device);

    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetName")]
    private static extern int NvmlDeviceGetName(IntPtr device, StringBuilder name, uint length);

    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetUtilizationRates")]
    private static extern int NvmlDeviceGetUtilizationRates(IntPtr device, out NvmlUtilization utilization);

    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetTemperature")]
    private static extern int NvmlDeviceGetTemperature(IntPtr device, uint sensorType, out uint temp);

    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetMemoryInfo")]
    private static extern int NvmlDeviceGetMemoryInfo(IntPtr device, out NvmlMemory memory);

    private bool _nvmlInitialized;
    private IntPtr _deviceHandle = IntPtr.Zero;
    private string _gpuName = string.Empty;
    private bool _disposed;

    public HardwareSensorService()
    {
        TryInitNvml();
    }

    private void TryInitNvml()
    {
        try
        {
            if (NvmlInit() == 0)
            {
                _nvmlInitialized = true;
                if (NvmlDeviceGetHandleByIndex(0, out var handle) == 0 && handle != IntPtr.Zero)
                {
                    _deviceHandle = handle;
                    var sb = new StringBuilder(96);
                    if (NvmlDeviceGetName(handle, sb, (uint)sb.Capacity) == 0)
                        _gpuName = sb.ToString().Trim();
                }
            }
        }
        catch
        {
            // Non-NVIDIA GPU or nvml.dll unavailable
            _nvmlInitialized = false;
            _deviceHandle = IntPtr.Zero;
        }
    }

    public GpuMetrics ReadGpuMetrics()
    {
        if (!_nvmlInitialized || _deviceHandle == IntPtr.Zero)
            return new GpuMetrics { IsAvailable = false };

        try
        {
            double usage = 0;
            double temp = 0;
            double vramUsed = 0;
            double vramTotal = 0;

            if (NvmlDeviceGetUtilizationRates(_deviceHandle, out var util) == 0)
                usage = Math.Clamp(util.Gpu, 0, 100);

            if (NvmlDeviceGetTemperature(_deviceHandle, NVML_TEMPERATURE_GPU, out var t) == 0)
                temp = t;

            if (NvmlDeviceGetMemoryInfo(_deviceHandle, out var mem) == 0)
            {
                vramUsed = mem.Used / (1024.0 * 1024.0 * 1024.0);
                vramTotal = mem.Total / (1024.0 * 1024.0 * 1024.0);
            }

            return new GpuMetrics
            {
                IsAvailable = true,
                Name = _gpuName,
                UsagePercent = usage,
                TemperatureC = temp,
                VramUsedGb = vramUsed,
                VramTotalGb = vramTotal
            };
        }
        catch
        {
            return new GpuMetrics { IsAvailable = false };
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_nvmlInitialized)
        {
            try { NvmlShutdown(); } catch { }
            _nvmlInitialized = false;
        }
    }
}
