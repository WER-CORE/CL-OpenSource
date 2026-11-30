using System;
using System.Diagnostics;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using CL.Core.Services;

namespace CL_CLegendary_Launcher_.Avalonia.Input.Gamepad;

public sealed class GamepadInputService : IDisposable
{
    private static readonly TimeSpan ActivePollInterval = TimeSpan.FromMilliseconds(16);
    private static readonly TimeSpan IdlePollInterval = TimeSpan.FromMilliseconds(250);

    private readonly IGamepadBackend _backend;
    private readonly GamepadNavigationRouter _router;
    private readonly GamepadRepeatState _repeatState = new();
    private readonly GamepadInputGate _gate = new();
    private readonly UiNavAction[] _actionBuffer = new UiNavAction[8];
    private readonly Stopwatch _stopwatch = new();

    private GamepadSnapshot _snapshot;
    private DispatcherTimer? _timer;
    private bool _isStarted;
    private bool _disposed;
    private bool? _lastGateAllowed;

    public GamepadInputService(IGamepadBackend backend, GamepadNavigationRouter router)
    {
        _backend = backend;
        _router = router;
        MappingConfig = GamepadMappingConfig.LoadFromFile(MappingConfigPath);
        _backend.MappingConfig = MappingConfig;
        _backend.DeviceConnected += OnBackendDeviceConnected;
        _backend.DeviceDisconnected += OnBackendDeviceDisconnected;
        _backend.RawInputCaptured += OnBackendRawInputCaptured;
        CurrentGlyphStyle = MappingConfig.ResolveGlyphStyle(GamepadGlyphStyle.Xbox);
    }

    public static string MappingConfigPath => Path.Combine(SettingsManager.FolderPath, "GamepadMapping.json");

    public bool IsRunning => _isStarted && !_disposed;
    public GamepadMappingConfig MappingConfig { get; private set; }
    public GamepadDeviceInfo? ActiveDevice => _backend.ActiveDevice ?? _snapshot.DeviceInfo;
    public bool IsCapturingInput => _backend.IsCapturingInput;
    public GamepadGlyphStyle CurrentGlyphStyle { get; private set; } = GamepadGlyphStyle.Xbox;
    public event Action<GamepadGlyphStyle>? GlyphStyleChanged;
    public event Action<GamepadDeviceInfo>? GamepadConnected;
    public event Action<GamepadDeviceInfo>? GamepadDisconnected;
    public event Action<GamepadInputBinding>? RawInputCaptured;

    public void SaveMappingConfig()
    {
        MappingConfig.Normalize();
        _backend.MappingConfig = MappingConfig;
        MappingConfig.SaveToFile(MappingConfigPath);
        RefreshResolvedGlyphStyle(_snapshot.IsConnected ? _snapshot.GlyphStyle : GamepadGlyphStyle.Xbox);
    }

    public void BeginInputCapture() => _backend.BeginInputCapture();
    public void CancelInputCapture() => _backend.CancelInputCapture();

    public void Start()
    {
        if (_disposed || _isStarted) return;

        bool ok = _backend.Initialize();
        Debug.WriteLine($"[Gamepad][Input] Start: backendInit={ok} hasDevices={_backend.HasConnectedDevices}");
        if (!ok) return;

        _isStarted = true;
        _stopwatch.Restart();

        _timer = new DispatcherTimer(IdlePollInterval, DispatcherPriority.Input, OnTick);
        _timer.Start();
    }

    public void Stop()
    {
        if (!_isStarted) return;
        _isStarted = false;

        if (_timer != null)
        {
            _timer.Stop();
            _timer.Tick -= OnTick;
            _timer = null;
        }

        _repeatState.Reset();
        _lastGateAllowed = null;
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (_disposed || !_isStarted) return;

        double deltaMs = _stopwatch.Elapsed.TotalMilliseconds;
        _stopwatch.Restart();

        Window? activeWindow = ResolveActiveWindow();
        bool isWindowActive = activeWindow is { IsActive: true, IsVisible: true } || IsAnyDesktopWindowActive();
        bool isMinimized = activeWindow?.WindowState == WindowState.Minimized;
        bool isGameRunning = IsGameProcessRunning();

        bool allowed = _gate.Evaluate(isWindowActive, isMinimized, isGameRunning, _repeatState);
        if (_lastGateAllowed != allowed)
        {
            _lastGateAllowed = allowed;
            Debug.WriteLine($"[Gamepad][Input] Gate allowed={allowed} (active={isWindowActive}, minimized={isMinimized}, gameRunning={isGameRunning}, win={activeWindow?.GetType().Name ?? "null"})");
        }

        if (!allowed)
        {
            SetTimerInterval(IdlePollInterval);
            return;
        }

        _backend.Poll(ref _snapshot);
        SetTimerInterval(_backend.HasConnectedDevices ? ActivePollInterval : IdlePollInterval);

        if (_snapshot.IsConnected)
        {
            RefreshResolvedGlyphStyle(_snapshot.GlyphStyle);
        }

        if (_snapshot.IsConnected && !_backend.IsCapturingInput && Math.Abs(_snapshot.RightStickY) >= 0.2f)
        {
            _router.HandleRightStickScroll(_snapshot.RightStickY, deltaMs, activeWindow, MappingConfig.RightStickScrollSpeed);
        }

        if (_backend.IsCapturingInput)
        {
            return;
        }

        int count = _repeatState.Update(in _snapshot, deltaMs, _actionBuffer);
        for (int i = 0; i < count; i++)
        {
            UiNavAction action = _actionBuffer[i];
            Debug.WriteLine($"[Gamepad][Input] Dispatch action={action} device={_snapshot.ActiveDeviceId}");
            _router.HandleAction(action, activeWindow);
        }
    }

    private void SetTimerInterval(TimeSpan interval)
    {
        if (_timer != null && _timer.Interval != interval)
        {
            _timer.Interval = interval;
        }
    }

    private Window? ResolveActiveWindow()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
        {
            return null;
        }

        Window? tracked = _router.ResolveTargetWindow(desktop);
        if (tracked != null)
        {
            return tracked;
        }

        var windows = desktop.Windows;
        for (int i = windows.Count - 1; i >= 0; i--)
        {
            Window w = windows[i];
            if (w.IsVisible && w.IsActive && !string.Equals(w.GetType().Name, "LoadScreenWindow", StringComparison.Ordinal))
            {
                return w;
            }
        }

        return desktop.MainWindow;
    }

    private static bool IsAnyDesktopWindowActive()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
        {
            return false;
        }

        var windows = desktop.Windows;
        for (int i = 0; i < windows.Count; i++)
        {
            Window w = windows[i];
            if (w.IsVisible && w.IsActive && !string.Equals(w.GetType().Name, "LoadScreenWindow", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsGameProcessRunning()
    {
        try
        {
            Process? proc = GameLaunchService.ActiveProcess;
            return proc != null && !proc.HasExited;
        }
        catch
        {
            return false;
        }
    }

    private void RefreshResolvedGlyphStyle(GamepadGlyphStyle detectedStyle)
    {
        GamepadGlyphStyle resolvedStyle = MappingConfig.ResolveGlyphStyle(detectedStyle);
        if (resolvedStyle != CurrentGlyphStyle)
        {
            CurrentGlyphStyle = resolvedStyle;
            GlyphStyleChanged?.Invoke(resolvedStyle);
        }
    }

    private void OnBackendDeviceConnected(GamepadDeviceInfo info)
    {
        RefreshResolvedGlyphStyle(info.GlyphStyle);
        GamepadConnected?.Invoke(info);
    }

    private void OnBackendDeviceDisconnected(GamepadDeviceInfo info)
    {
        if (!_backend.HasConnectedDevices)
        {
            Dispatcher.UIThread.Post(() => _router.OnAllGamepadsDisconnected());
        }
        GamepadDisconnected?.Invoke(info);
    }

    private void OnBackendRawInputCaptured(GamepadInputBinding binding)
    {
        RawInputCaptured?.Invoke(binding);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _backend.DeviceConnected -= OnBackendDeviceConnected;
        _backend.DeviceDisconnected -= OnBackendDeviceDisconnected;
        _backend.RawInputCaptured -= OnBackendRawInputCaptured;
        Stop();
        _backend.Dispose();
    }
}
