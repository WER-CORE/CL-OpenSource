using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Win32;

namespace CL.Core.Platform;

internal static class WindowsGpuPreference
{
    private const string PreferencesKey = @"Software\Microsoft\DirectX\UserGpuPreferences";
    private const string HighPerformance = "GpuPreference=2";
    private static readonly object Sync = new();
    private static readonly Dictionary<string, RegistryPreference> Active = new(StringComparer.OrdinalIgnoreCase);

    static WindowsGpuPreference()
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            lock (Sync)
            {
                foreach (var (path, preference) in Active)
                    Restore(path, preference);
                Active.Clear();
            }
        };
    }

    public static IDisposable? Acquire(string executable)
    {
        string path = Path.GetFullPath(executable);
        if (!File.Exists(path)) return null;

        lock (Sync)
        {
            if (Active.TryGetValue(path, out var preference))
            {
                preference.Users++;
                return new RegistryRequest(path);
            }

            using var key = Registry.CurrentUser.CreateSubKey(PreferencesKey);
            var existing = key.GetValue(path, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (existing is not null && (existing is not string || key.GetValueKind(path) != RegistryValueKind.String))
                return null;

            string? originalValue = existing as string;
            string appliedValue = PreferHighPerformance(originalValue);
            if (string.Equals(originalValue, appliedValue, StringComparison.Ordinal)) return null;

            key.SetValue(path, appliedValue, RegistryValueKind.String);
            Active.Add(path, new RegistryPreference(originalValue, appliedValue));
            return new RegistryRequest(path);
        }
    }

    internal static string PreferHighPerformance(string? originalValue)
    {
        var otherOptions = (originalValue ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Where(option => !option.TrimStart().StartsWith("GpuPreference=", StringComparison.OrdinalIgnoreCase));
        return string.Join(';', otherOptions.Prepend(HighPerformance)) + ";";
    }

    private static void Restore(string path, RegistryPreference preference)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PreferencesKey, writable: true);
            if (key?.GetValue(path) is not string current || current != preference.AppliedValue) return;

            // Keep any change made in Windows Graphics Settings while the game was running.
            if (preference.OriginalValue is null)
                key.DeleteValue(path, throwOnMissingValue: false);
            else
                key.SetValue(path, preference.OriginalValue, RegistryValueKind.String);
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("Could not restore the Windows GPU preference: {0}", ex.Message);
        }
    }

    private sealed class RegistryPreference(string? originalValue, string appliedValue)
    {
        public string? OriginalValue { get; } = originalValue;
        public string AppliedValue { get; } = appliedValue;
        public int Users { get; set; } = 1;
    }

    private sealed class RegistryRequest(string executable) : IDisposable
    {
        private string? _executable = executable;

        public void Dispose()
        {
            string? path = Interlocked.Exchange(ref _executable, null);
            if (path is null) return;

            lock (Sync)
            {
                if (!Active.TryGetValue(path, out var preference) || --preference.Users != 0) return;

                Restore(path, preference);
                Active.Remove(path);
            }
        }
    }
}
