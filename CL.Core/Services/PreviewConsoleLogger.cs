using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;

namespace CL.Core.Services;

public static class PreviewConsoleLogger
{
    private static readonly object Sync = new();
    private static bool _initialized;
    private static bool _enabled;
    private static bool _traceAttached;
    private static StreamWriter? _fileWriter;

    public static bool IsPreviewOrDebug { get; } = DetectPreviewOrDebug();

    public static bool IsEnabled => _enabled;

    public static string? LogFilePath { get; private set; }

    public static string? ActivationSource { get; private set; }

    public static string? ResolveActivationSource(
        bool forceEnable,
        bool isPreviewOrDebug,
        string? clLogEnv,
        string[]? commandLineArgs)
    {
        if (forceEnable || isPreviewOrDebug)
        {
            return "Preview/Debug";
        }

        if (!string.IsNullOrWhiteSpace(clLogEnv))
        {
            string trimmed = clLogEnv.Trim();
            if (string.Equals(trimmed, "1", StringComparison.Ordinal) ||
                string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase))
            {
                return "CL_LOG";
            }
        }

        if (commandLineArgs != null)
        {
            for (int i = 0; i < commandLineArgs.Length; i++)
            {
                if (string.Equals(commandLineArgs[i]?.Trim(), "--log", StringComparison.OrdinalIgnoreCase))
                {
                    return "--log";
                }
            }
        }

        return null;
    }

    private static string[] SafeGetCommandLineArgs()
    {
        try
        {
            return Environment.GetCommandLineArgs();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    public static string GetDefaultLogFilePath()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = Path.GetTempPath();
        }

        return Path.Combine(localAppData, "CL-Launcher", "logs", "preview-latest.log");
    }

    public static void Initialize(bool forceEnable = false, string? logFilePathOverride = null)
    {
        string? activationSource = ResolveActivationSource(
            forceEnable,
            IsPreviewOrDebug,
            Environment.GetEnvironmentVariable("CL_LOG"),
            SafeGetCommandLineArgs());

        lock (Sync)
        {
            _enabled = _enabled || activationSource != null;
            if (!_enabled)
            {
                return;
            }

            ActivationSource ??= activationSource;

            if (_initialized && (string.IsNullOrWhiteSpace(logFilePathOverride) || string.Equals(LogFilePath, logFilePathOverride, StringComparison.Ordinal)))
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

            try
            {
                string targetPath = string.IsNullOrWhiteSpace(logFilePathOverride)
                    ? GetDefaultLogFilePath()
                    : logFilePathOverride;

                string? dir = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                _fileWriter?.Dispose();
                _fileWriter = null;

                var stream = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
                _fileWriter = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
                {
                    AutoFlush = true
                };
                LogFilePath = targetPath;
            }
            catch
            {
                _fileWriter = null;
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

        string sessionType = Environment.GetEnvironmentVariable("XDG_SESSION_TYPE") ?? string.Empty;
        string currentDesktop = Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? string.Empty;
        string appImage = Environment.GetEnvironmentVariable("APPIMAGE") ?? string.Empty;
        Info($"Session environment | Activation={ActivationSource ?? "unknown"} | XDG_SESSION_TYPE={sessionType} | XDG_CURRENT_DESKTOP={currentDesktop} | APPIMAGE={appImage} | IsAppImage={!string.IsNullOrWhiteSpace(appImage)} | LogFile={LogFilePath ?? "none"}");
    }

    internal static void ResetForTesting()
    {
        lock (Sync)
        {
            try
            {
                _fileWriter?.Flush();
                _fileWriter?.Dispose();
            }
            catch
            {
            }

            _fileWriter = null;
            LogFilePath = null;
            ActivationSource = null;
            _initialized = false;
            _enabled = false;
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

                if (_fileWriter != null)
                {
                    try
                    {
                        _fileWriter.WriteLine(formatted);
                    }
                    catch
                    {
                    }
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
