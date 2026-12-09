using System;
using System.Diagnostics;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using CL.Core.Input;
using CL.Core.Models;
using CL.Core.Services;

namespace CL_CLegendary_Launcher_.Avalonia.Input.Gamepad;

public sealed class GamepadInputService : IDisposable
{
    private static readonly TimeSpan EmulationPollInterval = TimeSpan.FromMilliseconds(8);
    private static readonly TimeSpan ActivePollInterval = TimeSpan.FromMilliseconds(16);
    private static readonly TimeSpan IdlePollInterval = TimeSpan.FromMilliseconds(250);

    private readonly IGamepadBackend _backend;
    private readonly GamepadNavigationRouter _router;
    private readonly GamepadDesktopEmulationService _emulationService;
    private readonly GamepadRepeatState _repeatState = new();
    private readonly GamepadInputGate _gate = new();
    private readonly UiNavAction[] _actionBuffer = new UiNavAction[8];
    private readonly Stopwatch _stopwatch = new();

    private GamepadSnapshot _snapshot;
    private DispatcherTimer? _timer;
    private bool _isStarted;
    private bool _disposed;
    private bool? _lastGateAllowed;
    private int _hintShownForProcessId;
    private int _warmedUpForProcessId;

    public GamepadInputService(
        IGamepadBackend backend,
        GamepadNavigationRouter router,
        GamepadDesktopEmulationService? emulationService = null)
    {
        _backend = backend;
        _router = router;
        _emulationService = emulationService ?? new GamepadDesktopEmulationService(
            PlatformInputInjectorFactory.Create(),
            new PlatformGameWindowFocusProvider());
        MappingConfig = GamepadMappingConfig.LoadFromFile(MappingConfigPath);
        _backend.MappingConfig = MappingConfig;
        _backend.DeviceConnected += OnBackendDeviceConnected;
        _backend.DeviceDisconnected += OnBackendDeviceDisconnected;
        _backend.RawInputCaptured += OnBackendRawInputCaptured;
        _router.GamepadNavigationActiveChanged += OnRouterGamepadNavigationActiveChanged;
        CurrentGlyphStyle = MappingConfig.ResolveGlyphStyle(GamepadGlyphStyle.Xbox);
    }

    public static string MappingConfigPath => Path.Combine(SettingsManager.FolderPath, "GamepadMapping.json");

    public bool IsRunning => _isStarted && !_disposed;
    public bool IsGamepadNavigationActive => _backend.HasConnectedDevices && _router.IsGamepadNavigationActive;
    public GamepadMappingConfig MappingConfig { get; private set; }
    public GamepadDeviceInfo? ActiveDevice => _backend.ActiveDevice ?? _snapshot.DeviceInfo;
    public bool IsCapturingInput => _backend.IsCapturingInput;
    public GamepadGlyphStyle CurrentGlyphStyle { get; private set; } = GamepadGlyphStyle.Xbox;
    public event Action<GamepadGlyphStyle>? GlyphStyleChanged;
    public event Action<bool>? GamepadNavigationActiveChanged;
    public event Action<GamepadDeviceInfo>? GamepadConnected;
    public event Action<GamepadDeviceInfo>? GamepadDisconnected;
    public event Action<GamepadInputBinding>? RawInputCaptured;
    public event Action<GamepadGlyphStyle>? GamepadEmulationHintRequested;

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

        _emulationService.ReleaseAllInputs();
        _router.DeactivateGamepadNavigation();
        _repeatState.Reset();
        _lastGateAllowed = null;
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (_disposed || !_isStarted) return;

        double deltaMs = _stopwatch.Elapsed.TotalMilliseconds;
        _stopwatch.Restart();

        Process? gameProcess = GetRunningGameProcess();
        bool isGameRunning = gameProcess != null;
        if (!isGameRunning)
        {
            _hintShownForProcessId = 0;
            _warmedUpForProcessId = 0;
        }
        else if (_warmedUpForProcessId != gameProcess!.Id)
        {
            SyncEmulationSettings();
            if (GamepadDesktopEmulationService.ShouldEmulateForVersion(
                    _emulationService.Mode,
                    GameLaunchService.ActiveLoaderType,
                    GameLaunchService.ActiveMinecraftVersion))
            {
                _warmedUpForProcessId = gameProcess.Id;
                _emulationService.WarmUp();
            }
        }
        bool isGameFocused = isGameRunning && _emulationService.IsProcessFocused(gameProcess!.Id);

        if (isGameRunning && isGameFocused)
        {
            SyncEmulationSettings();
            if (GamepadDesktopEmulationService.ShouldEmulateForVersion(
                    _emulationService.Mode,
                    GameLaunchService.ActiveLoaderType,
                    GameLaunchService.ActiveMinecraftVersion))
            {
                _router.DeactivateGamepadNavigation();
                _backend.Poll(ref _snapshot);
                SetTimerInterval(_backend.HasConnectedDevices ? EmulationPollInterval : IdlePollInterval);

                if (_snapshot.IsConnected)
                {
                    RefreshResolvedGlyphStyle(_snapshot.GlyphStyle);
                    if (!SettingsManager.Default.HideGamepadEmulationHint && _hintShownForProcessId != gameProcess!.Id)
                    {
                        _hintShownForProcessId = gameProcess.Id;
                        GamepadEmulationHintRequested?.Invoke(CurrentGlyphStyle);
                    }
                }

                GamepadEmulationInput emuInput = BuildEmulationInput(in _snapshot);
                _emulationService.Update(
                    in emuInput,
                    isGameRunning: true,
                    isGameWindowFocused: true,
                    GameLaunchService.ActiveLoaderType,
                    GameLaunchService.ActiveMinecraftVersion);

                _repeatState.Reset();
                return;
            }
        }

        if (_emulationService.IsEmulationActive)
        {
            _emulationService.ReleaseAllInputs();
        }

        Window? activeWindow = ResolveActiveWindow();
        bool isWindowActive = activeWindow is { IsActive: true, IsVisible: true } || IsAnyDesktopWindowActive();
        bool isMinimized = activeWindow?.WindowState == WindowState.Minimized;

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

        if (!_backend.HasConnectedDevices && _router.IsGamepadNavigationActive)
        {
            _router.OnAllGamepadsDisconnected();
        }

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

    private void SyncEmulationSettings()
    {
        AppSettings settings = SettingsManager.Default;
        _emulationService.Mode = settings.GamepadEmulationMode;
        _emulationService.StickDeadzone = MappingConfig.StickDeadzone;
        _emulationService.LookSensitivity = (float)Math.Clamp(settings.GamepadLookSensitivity, 0.2, 3.0);
        _emulationService.InvertLookY = settings.GamepadInvertLookY;
    }

    private static GamepadEmulationInput BuildEmulationInput(in GamepadSnapshot snapshot)
    {
        GamepadButtonMask b = snapshot.Buttons;
        return new GamepadEmulationInput(
            isConnected: snapshot.IsConnected,
            leftStickX: snapshot.LeftStickX,
            leftStickY: snapshot.LeftStickY,
            rightStickX: snapshot.RightStickX,
            rightStickY: snapshot.RightStickY,
            leftTrigger: snapshot.LeftTrigger,
            rightTrigger: snapshot.RightTrigger,
            buttonA: (b & GamepadButtonMask.South) != 0,
            buttonB: (b & GamepadButtonMask.East) != 0,
            buttonX: (b & GamepadButtonMask.West) != 0,
            buttonY: (b & GamepadButtonMask.North) != 0,
            leftBumper: (b & GamepadButtonMask.LeftShoulder) != 0,
            rightBumper: (b & GamepadButtonMask.RightShoulder) != 0,
            start: (b & GamepadButtonMask.Start) != 0,
            back: (b & GamepadButtonMask.Back) != 0,
            rightStickClick: (b & GamepadButtonMask.RightStick) != 0,
            dpadUp: (b & GamepadButtonMask.DpadUp) != 0,
            dpadDown: (b & GamepadButtonMask.DpadDown) != 0,
            dpadLeft: (b & GamepadButtonMask.DpadLeft) != 0,
            dpadRight: (b & GamepadButtonMask.DpadRight) != 0);
    }

    private static Process? GetRunningGameProcess()
    {
        try
        {
            Process? proc = GameLaunchService.ActiveProcess;
            return proc != null && !proc.HasExited ? proc : null;
        }
        catch
        {
            return null;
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

    private void OnRouterGamepadNavigationActiveChanged(bool active)
    {
        GamepadNavigationActiveChanged?.Invoke(active && _backend.HasConnectedDevices);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _backend.DeviceConnected -= OnBackendDeviceConnected;
        _backend.DeviceDisconnected -= OnBackendDeviceDisconnected;
        _backend.RawInputCaptured -= OnBackendRawInputCaptured;
        _router.GamepadNavigationActiveChanged -= OnRouterGamepadNavigationActiveChanged;
        Stop();
        _emulationService.Dispose();
        _backend.Dispose();
    }
}
