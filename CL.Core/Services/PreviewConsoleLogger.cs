using System;
using System.Diagnostics;
using System.Reflection;
using System.Text;

namespace CL.Core.Services;

public static class PreviewConsoleLogger
{
    private static readonly object Sync = new();
    private static bool _initialized;
    private static bool _enabled;
    private static bool _traceAttached;

    public static bool IsPreviewOrDebug { get; } = DetectPreviewOrDebug();

    public static bool IsEnabled => _enabled;

    public static void Initialize(bool forceEnable = false)
    {
        lock (Sync)
        {
            _enabled = _enabled || forceEnable || IsPreviewOrDebug;
            if (!_enabled || _initialized)
            {
                return;
            }

            _initialized = true;

            try
            {
                Console.OutputEncoding = Encoding.UTF8;
                Console.InputEncoding = Encoding.UTF8;
            }
            catch
            {
            }

            try
            {
                if (OperatingSystem.IsWindows())
                {
                    Console.Title = "CL Launcher [Preview Console]";
                }
            }
            catch
            {
            }

            if (!_traceAttached)
            {
                try
                {
                    bool hasConsoleListener = false;
                    foreach (TraceListener listener in Trace.Listeners)
                    {
                        if (listener is ConsoleTraceListener)
                        {
                            hasConsoleListener = true;
                            break;
                        }
                    }

                    if (!hasConsoleListener)
                    {
                        Trace.Listeners.Add(new ConsoleTraceListener());
                    }

                    _traceAttached = true;
                }
                catch
                {
                }
            }
        }
    }

    public static void Info(string message) => Write("INFO", message, null, isError: false);

    public static void Warn(string message) => Write("WARN", message, null, isError: false);

    public static void Error(string message, Exception? ex = null) => Write("ERROR", message, ex, isError: true);

    private static void Write(string level, string message, Exception? ex, bool isError)
    {
        string formatted = ex == null
            ? $"[{DateTime.Now:HH:mm:ss}] [{level}] {message}"
            : $"[{DateTime.Now:HH:mm:ss}] [{level}] {message} | {ex.GetType().Name}: {ex.Message}{Environment.NewLine}{ex}";

        lock (Sync)
        {
            if (_enabled)
            {
                try
                {
                    if (isError)
                    {
                        Console.Error.WriteLine(formatted);
                    }
                    else
                    {
                        Console.Out.WriteLine(formatted);
                    }
                }
                catch
                {
                }
            }

            try
            {
                foreach (TraceListener listener in Trace.Listeners)
                {
                    if (listener is ConsoleTraceListener) continue;
                    listener.WriteLine(formatted);
                    listener.Flush();
                }
            }
            catch
            {
            }
        }
    }

    private static bool DetectPreviewOrDebug()
    {
#if DEBUG
        return true;
#else
        return HasPreviewVersionTag(Assembly.GetEntryAssembly()) ||
               HasPreviewVersionTag(typeof(PreviewConsoleLogger).Assembly);
#endif
    }

    private static bool HasPreviewVersionTag(Assembly? assembly)
    {
        if (assembly == null) return false;
        string? infoVer = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrWhiteSpace(infoVer)) return false;

        return infoVer.Contains("preview", StringComparison.OrdinalIgnoreCase) ||
               infoVer.Contains("alpha", StringComparison.OrdinalIgnoreCase) ||
               infoVer.Contains("beta", StringComparison.OrdinalIgnoreCase) ||
               infoVer.Contains("rc", StringComparison.OrdinalIgnoreCase);
    }
}
