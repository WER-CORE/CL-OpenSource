using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Tmds.DBus.Protocol;

namespace CL.Core.Platform;

internal static class LinuxDiscreteGpu
{
    private const string Service = "net.hadess.SwitcherooControl";
    private static readonly TimeSpan BusTimeout = TimeSpan.FromSeconds(1);

    private static readonly string[] OffloadVariables =
    {
        "DRI_PRIME", "__NV_PRIME_RENDER_OFFLOAD", "__NV_PRIME_RENDER_OFFLOAD_PROVIDER",
        "__GLX_VENDOR_LIBRARY_NAME", "__VK_LAYER_NV_optimus", "VK_LOADER_DRIVERS_SELECT"
    };

    public static async Task ApplyAsync(ProcessStartInfo startInfo, CancellationToken token)
    {
        string[]? variables = await ReadSwitcherooEnvironmentAsync(token) ?? GetPrimeFallback();
        token.ThrowIfCancellationRequested();
        if (variables.Length == 0) return;

        startInfo.UseShellExecute = false;
        foreach (string name in OffloadVariables)
            startInfo.Environment.Remove(name);

        for (int i = 0; i < variables.Length; i += 2)
            startInfo.Environment[variables[i]] = variables[i + 1];
    }

    private static async Task<string[]?> ReadSwitcherooEnvironmentAsync(CancellationToken token)
    {
        string? address = DBusAddress.System;
        if (string.IsNullOrEmpty(address)) return null;

        try
        {
            using var connection = new DBusConnection(address);
            await connection.ConnectAsync().AsTask().WaitAsync(BusTimeout, token);
            var gpus = await connection.CallMethodAsync(CreateGpuQuery(connection),
                static (message, _) => message.GetBodyReader().ReadVariantValue().GetArray<VariantValue>())
                .WaitAsync(BusTimeout, token);

            return SelectEnvironment(gpus);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Debug.WriteLine($"Could not query switcheroo-control: {ex.Message}");
            return null;
        }
    }

    private static MessageBuffer CreateGpuQuery(DBusConnection connection)
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(destination: Service, path: "/net/hadess/SwitcherooControl",
            @interface: "org.freedesktop.DBus.Properties", member: "Get", signature: "ss");
        writer.WriteString(Service);
        writer.WriteString("GPUs");
        return writer.CreateMessage();
    }

    internal static string[]? SelectEnvironment(VariantValue[] devices)
    {
        if (devices.Length == 0) return null;

        string[]? discreteEnvironment = null;
        string[]? nonDefaultEnvironment = null;
        bool hasDiscreteInfo = false;
        foreach (var device in devices)
        {
            var gpu = device.GetDictionary<string, VariantValue>();
            bool isDefault = gpu.TryGetValue("Default", out var defaultValue) && defaultValue.GetBool();
            bool knowsDiscrete = gpu.TryGetValue("Discrete", out var discreteValue);
            hasDiscreteInfo |= knowsDiscrete;
            if (!gpu.TryGetValue("Environment", out var environment)) continue;

            var variables = environment.GetArray<string>();
            if (variables.Length == 0 || variables.Length % 2 != 0) continue;

            if (knowsDiscrete && discreteValue.GetBool())
            {
                if (isDefault) return variables;
                discreteEnvironment ??= variables;
            }
            else if (!isDefault)
            {
                nonDefaultEnvironment ??= variables;
            }
        }

        // Older switcheroo-control versions only identify the default adapter.
        return discreteEnvironment ?? (!hasDiscreteInfo ? nonDefaultEnvironment : null) ?? Array.Empty<string>();
    }

    private static string[] GetPrimeFallback()
    {
        const string drmPath = "/sys/class/drm";
        if (!Directory.Exists(drmPath)) return Array.Empty<string>();

        var renderNodes = Directory.GetDirectories(drmPath, "renderD*");
        if (renderNodes.Length < 2) return Array.Empty<string>();

        if (renderNodes.Any(node => Path.GetFileName(new DirectoryInfo(Path.Combine(node, "device", "driver")).LinkTarget) == "nvidia"))
            return new[] { "__NV_PRIME_RENDER_OFFLOAD", "1", "__GLX_VENDOR_LIBRARY_NAME", "nvidia", "__VK_LAYER_NV_optimus", "NVIDIA_only" };

        return new[] { "DRI_PRIME", "1" };
    }
}
