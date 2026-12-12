using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CL.Core.Platform;
using Microsoft.Win32;
using Tmds.DBus.Protocol;
using Xunit;

namespace CL.Core.Tests;

public class DiscreteGpuPreferenceTests
{
    [Fact]
    public async Task Disabled_PreservesTheChildProcessEnvironment()
    {
        var startInfo = new ProcessStartInfo("java") { UseShellExecute = true };
        startInfo.Environment["DRI_PRIME"] = "pci-0000_01_00_0";

        Assert.Null(await DiscreteGpuPreference.ApplyAsync(startInfo, false, CancellationToken.None));
        Assert.True(startInfo.UseShellExecute);
        Assert.Equal("pci-0000_01_00_0", startInfo.Environment["DRI_PRIME"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Switcheroo_UsesADiscreteAdapterRegardlessOfWhichIsDefault(bool discreteIsDefault)
    {
        var integrated = CreateGpu(!discreteIsDefault, false, "pci-integrated");
        var discrete = CreateGpu(discreteIsDefault, true, "pci-discrete");

        Assert.Equal(new[] { "DRI_PRIME", "pci-discrete" }, LinuxDiscreteGpu.SelectEnvironment(new[] { integrated, discrete }));
    }

    [Fact]
    public void Switcheroo_SupportsOlderVersionsWithoutTheDiscreteFlag()
    {
        var primary = CreateGpu(true, null, "pci-primary");
        var secondary = CreateGpu(false, null, "pci-secondary");

        Assert.Equal(new[] { "DRI_PRIME", "pci-secondary" }, LinuxDiscreteGpu.SelectEnvironment(new[] { primary, secondary }));
    }

    [Fact]
    public void Switcheroo_KeepsSystemSelectionWhenAllAdaptersAreIntegrated()
    {
        var primary = CreateGpu(true, false, "pci-primary");
        var secondary = CreateGpu(false, false, "pci-secondary");

        Assert.Empty(LinuxDiscreteGpu.SelectEnvironment(new[] { primary, secondary })!);
    }

    [Fact]
    public void Windows_RestoresTheOriginalPreferenceAfterTheLastRequestEnds()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17134)) return;

        string executable = Path.GetTempFileName();
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\DirectX\UserGpuPreferences");
        const string original = "GpuPreference=1;AutoHDREnable=1;";
        const string highPerformance = "GpuPreference=2;AutoHDREnable=1;";
        try
        {
            key.SetValue(executable, original);
            using (var first = WindowsGpuPreference.Acquire(executable))
            {
                using (WindowsGpuPreference.Acquire(executable))
                    Assert.Equal(highPerformance, key.GetValue(executable));

                Assert.Equal(highPerformance, key.GetValue(executable));
            }
            Assert.Equal(original, key.GetValue(executable));
        }
        finally
        {
            key.DeleteValue(executable, throwOnMissingValue: false);
            File.Delete(executable);
        }
    }

    private static VariantValue CreateGpu(bool isDefault, bool? discrete, string address)
    {
        var values = new Dict<string, VariantValue>
        {
            { "Default", VariantValue.Bool(isDefault) },
            { "Environment", VariantValue.Array(new[] { "DRI_PRIME", address }) }
        };
        if (discrete.HasValue) values.Add("Discrete", VariantValue.Bool(discrete.Value));
        return values;
    }
}
