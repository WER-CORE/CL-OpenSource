using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace CL.Core.Platform;

internal static class DiscreteGpuPreference
{
    public static async Task<IDisposable?> ApplyAsync(ProcessStartInfo startInfo, bool enabled, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!enabled) return null;

        try
        {
            if (OperatingSystem.IsLinux())
                await LinuxDiscreteGpu.ApplyAsync(startInfo, token);
            else if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17134))
                return WindowsGpuPreference.Acquire(startInfo.FileName);
            else if (OperatingSystem.IsMacOS() && RuntimeInformation.OSArchitecture == Architecture.X64)
                return MacGraphicsRequest.Acquire();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.TraceWarning("Could not request the discrete GPU: {0}", ex.Message);
        }

        return null;
    }

    private sealed class MacGraphicsRequest : SafeHandleZeroOrMinusOneIsInvalid
    {
        private const string OpenGl = "/System/Library/Frameworks/OpenGL.framework/OpenGL";

        private MacGraphicsRequest(nint pixelFormat) : base(ownsHandle: true) => SetHandle(pixelFormat);

        public static MacGraphicsRequest? Acquire()
        {
            // A pixel format without automatic graphics switching requests the high-performance GPU.
            // Retain it while Minecraft is running so macOS keeps that GPU active.
            int error = CGLChoosePixelFormat(new uint[] { 0 }, out nint pixelFormat, out _);
            return error == 0 && pixelFormat != 0 ? new MacGraphicsRequest(pixelFormat) : null;
        }

        protected override bool ReleaseHandle()
        {
            CGLReleasePixelFormat(handle);
            return true;
        }

        [DllImport(OpenGl)]
        private static extern int CGLChoosePixelFormat(uint[] attributes, out nint pixelFormat, out int count);

        [DllImport(OpenGl)]
        private static extern void CGLReleasePixelFormat(nint pixelFormat);
    }
}
