using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Skia;
using CL.Core.Services;
using Velopack;

namespace CL_CLegendary_Launcher_.Avalonia
{
    internal static class Program
    {
        public static AppBuilder BuildAvaloniaApp()
            => AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .WithInterFont()
                .With(new SkiaOptions
                {
                    MaxGpuResourceSizeBytes = 32 * 1024 * 1024
                })
                .LogToTrace();

        [STAThread]
        public static int Main(string[] args)
        {
#if DEBUG || PREVIEW_BUILD
            PreviewConsoleLogger.Initialize(forceEnable: true);
#else
            PreviewConsoleLogger.Initialize();
#endif

            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                if (e.ExceptionObject is Exception ex)
                {
                    PreviewConsoleLogger.Error("Unhandled AppDomain exception", ex);
                }
                else
                {
                    PreviewConsoleLogger.Error($"Unhandled AppDomain exception: {e.ExceptionObject}");
                }
            };

            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                PreviewConsoleLogger.Error("Unobserved task exception", e.Exception);
            };

            string version = typeof(Program).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? typeof(Program).Assembly.GetName().Version?.ToString()
                ?? "unknown";

            PreviewConsoleLogger.Info(
                $"Launcher starting | Version={version} | OS={RuntimeInformation.OSDescription} | Arch={RuntimeInformation.ProcessArchitecture}");

            if (OperatingSystem.IsLinux())
            {
                string wayland = Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") ?? string.Empty;
                string display = Environment.GetEnvironmentVariable("DISPLAY") ?? string.Empty;
                string sessionType = Environment.GetEnvironmentVariable("XDG_SESSION_TYPE") ?? string.Empty;
                string currentDesktop = Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? string.Empty;
                string appImage = Environment.GetEnvironmentVariable("APPIMAGE") ?? string.Empty;
                bool isFlatpak = File.Exists("/.flatpak-info");
                PreviewConsoleLogger.Info(
                    $"Linux environment | Activation={PreviewConsoleLogger.ActivationSource ?? "none"} | WAYLAND_DISPLAY={wayland} | DISPLAY={display} | XDG_SESSION_TYPE={sessionType} | XDG_CURRENT_DESKTOP={currentDesktop} | APPIMAGE={appImage} | Flatpak={isFlatpak}");

                try
                {
                    MemoryCleaner.ConfigureLinuxAllocator();
                }
                catch
                {
                }
            }

            VelopackApp.Build().Run();
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
    }
}
