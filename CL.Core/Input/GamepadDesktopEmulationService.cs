using System;
using System.Collections.Generic;
using System.Diagnostics;
using CL.Core.Models;
using CL.Core.Services;

namespace CL.Core.Input;

public readonly struct GamepadEmulationInput
{
    public GamepadEmulationInput(
        bool isConnected,
        float leftStickX,
        float leftStickY,
        float rightStickX,
        float rightStickY,
        float leftTrigger,
        float rightTrigger,
        bool buttonA,
        bool buttonB,
        bool buttonX,
        bool buttonY,
        bool leftBumper,
        bool rightBumper,
        bool start,
        bool back,
        bool rightStickClick,
        bool dpadUp,
        bool dpadDown,
        bool dpadLeft,
        bool dpadRight)
    {
        IsConnected = isConnected;
        LeftStickX = leftStickX;
        LeftStickY = leftStickY;
        RightStickX = rightStickX;
        RightStickY = rightStickY;
        LeftTrigger = leftTrigger;
        RightTrigger = rightTrigger;
        ButtonA = buttonA;
        ButtonB = buttonB;
        ButtonX = buttonX;
        ButtonY = buttonY;
        LeftBumper = leftBumper;
        RightBumper = rightBumper;
        Start = start;
        Back = back;
        RightStickClick = rightStickClick;
        DpadUp = dpadUp;
        DpadDown = dpadDown;
        DpadLeft = dpadLeft;
        DpadRight = dpadRight;
    }

    public bool IsConnected { get; }
    public float LeftStickX { get; }
    public float LeftStickY { get; }
    public float RightStickX { get; }
    public float RightStickY { get; }
    public float LeftTrigger { get; }
    public float RightTrigger { get; }
    public bool ButtonA { get; }
    public bool ButtonB { get; }
    public bool ButtonX { get; }
    public bool ButtonY { get; }
    public bool LeftBumper { get; }
    public bool RightBumper { get; }
    public bool Start { get; }
    public bool Back { get; }
    public bool RightStickClick { get; }
    public bool DpadUp { get; }
    public bool DpadDown { get; }
    public bool DpadLeft { get; }
    public bool DpadRight { get; }
}

public sealed class GamepadDesktopEmulationService : IDisposable
{
    private const float TriggerThreshold = 0.5f;
    private const float RightStickDeadzone = 0.15f;
    private const double InnerZoneBoundary = 0.70;
    private const double InnerZoneMaxOutput = 0.2695;
    private const double EmaTimeConstantSeconds = 0.025;
    private const double BaseLookSpeedPixelsPerSecond = 950.0;

    private readonly IInputInjector _injector;
    private readonly IGameWindowFocusProvider? _focusProvider;
    private readonly HashSet<VirtualKey> _heldKeys = new();
    private readonly HashSet<MouseButton> _heldMouseButtons = new();
    private readonly Stopwatch _frameStopwatch = new();

    private bool _prevLeftBumper;
    private bool _prevRightBumper;
    private double _smoothedVelX;
    private double _smoothedVelY;
    private float _mouseRemainderX;
    private float _mouseRemainderY;

    public GamepadDesktopEmulationService(IInputInjector injector, IGameWindowFocusProvider? focusProvider = null)
    {
        _injector = injector ?? throw new ArgumentNullException(nameof(injector));
        _focusProvider = focusProvider;
    }

    public GamepadEmulationMode Mode { get; set; } = GamepadEmulationMode.VanillaAndHistorical;
    public float StickDeadzone { get; set; } = 0.25f;
    public float LookSensitivity { get; set; } = 1.0f;
    public bool InvertLookY { get; set; }
    public bool IsEmulationActive { get; private set; }
    public string ActiveInjectorName => _injector.InjectorName;

    public void WarmUp() => _injector.WarmUp();

    public bool IsProcessFocused(int processId) =>
        _focusProvider?.IsProcessWindowFocused(processId) ?? false;

    public static bool ShouldEmulateForVersion(GamepadEmulationMode mode, LoaderType loaderType, string? minecraftVersion)
    {
        return mode switch
        {
            GamepadEmulationMode.Disabled => false,
            GamepadEmulationMode.AllVersions => true,
            GamepadEmulationMode.VanillaAndHistorical => loaderType == LoaderType.Vanilla || IsHistoricalVersion(minecraftVersion),
            _ => false
        };
    }

    public static bool IsHistoricalVersion(string? minecraftVersion)
    {
        if (string.IsNullOrWhiteSpace(minecraftVersion)) return false;
        string v = minecraftVersion.Trim();
        return v.StartsWith("rd-", StringComparison.OrdinalIgnoreCase) ||
               v.StartsWith("c0.", StringComparison.OrdinalIgnoreCase) ||
               v.StartsWith("in-", StringComparison.OrdinalIgnoreCase) ||
               v.StartsWith("inf-", StringComparison.OrdinalIgnoreCase) ||
               v.StartsWith("a1.", StringComparison.OrdinalIgnoreCase) ||
               v.StartsWith("b1.", StringComparison.OrdinalIgnoreCase) ||
               v.Contains("alpha", StringComparison.OrdinalIgnoreCase) ||
               v.Contains("beta", StringComparison.OrdinalIgnoreCase) ||
               v.Contains("indev", StringComparison.OrdinalIgnoreCase) ||
               v.Contains("infdev", StringComparison.OrdinalIgnoreCase) ||
               v.Contains("classic", StringComparison.OrdinalIgnoreCase);
    }

    public bool Update(
        in GamepadEmulationInput input,
        bool isGameRunning,
        bool isGameWindowFocused,
        LoaderType activeLoader,
        string? activeMinecraftVersion)
    {
        double deltaSeconds = _frameStopwatch.IsRunning
            ? _frameStopwatch.Elapsed.TotalSeconds
            : 0.008;
        _frameStopwatch.Restart();
        return UpdateWithDeltaSeconds(in input, deltaSeconds, isGameRunning, isGameWindowFocused, activeLoader, activeMinecraftVersion);
    }

    public bool Update(
        in GamepadEmulationInput input,
        double deltaMs,
        bool isGameRunning,
        bool isGameWindowFocused,
        LoaderType activeLoader,
        string? activeMinecraftVersion)
    {
        return UpdateWithDeltaSeconds(in input, deltaMs / 1000.0, isGameRunning, isGameWindowFocused, activeLoader, activeMinecraftVersion);
    }

    public bool UpdateWithDeltaSeconds(
        in GamepadEmulationInput input,
        double deltaSeconds,
        bool isGameRunning,
        bool isGameWindowFocused,
        LoaderType activeLoader,
        string? activeMinecraftVersion)
    {
        bool shouldRun =
            _injector.IsAvailable &&
            isGameRunning &&
            isGameWindowFocused &&
            input.IsConnected &&
            ShouldEmulateForVersion(Mode, activeLoader, activeMinecraftVersion);

        if (!shouldRun)
        {
            if (IsEmulationActive || _heldKeys.Count > 0 || _heldMouseButtons.Count > 0)
            {
                ReleaseAllInputs();
            }
            IsEmulationActive = false;
            return false;
        }

        IsEmulationActive = true;

        float deadzone = Math.Clamp(StickDeadzone, 0.05f, 0.8f);
        SetKeyState(VirtualKey.W, input.LeftStickY < -deadzone);
        SetKeyState(VirtualKey.S, input.LeftStickY > deadzone);
        SetKeyState(VirtualKey.A, input.LeftStickX < -deadzone);
        SetKeyState(VirtualKey.D, input.LeftStickX > deadzone);

        UpdateRightStickLook(input.RightStickX, input.RightStickY, deltaSeconds);

        SetMouseButtonState(MouseButton.Left, input.RightTrigger > TriggerThreshold);
        SetMouseButtonState(MouseButton.Right, input.LeftTrigger > TriggerThreshold);

        if (input.RightBumper && !_prevRightBumper)
        {
            _injector.MouseWheel(-1);
        }
        if (input.LeftBumper && !_prevLeftBumper)
        {
            _injector.MouseWheel(1);
        }
        _prevRightBumper = input.RightBumper;
        _prevLeftBumper = input.LeftBumper;

        SetKeyState(VirtualKey.Space, input.ButtonA);
        SetKeyState(VirtualKey.LeftShift, input.ButtonB);
        SetKeyState(VirtualKey.E, input.ButtonX);
        SetKeyState(VirtualKey.Q, input.ButtonY);

        SetKeyState(VirtualKey.Escape, input.Start);
        SetKeyState(VirtualKey.Tab, input.Back);
        SetKeyState(VirtualKey.F5, input.RightStickClick);

        SetKeyState(VirtualKey.Up, input.DpadUp);
        SetKeyState(VirtualKey.Down, input.DpadDown);
        SetKeyState(VirtualKey.Left, input.DpadLeft);
        SetKeyState(VirtualKey.Right, input.DpadRight);

        return true;
    }

    public void ReleaseAllInputs()
    {
        if (_heldKeys.Count > 0)
        {
            var keysToRelease = new VirtualKey[_heldKeys.Count];
            _heldKeys.CopyTo(keysToRelease);
            _heldKeys.Clear();
            for (int i = 0; i < keysToRelease.Length; i++)
            {
                _injector.KeyUp(keysToRelease[i]);
            }
        }

        if (_heldMouseButtons.Count > 0)
        {
            var buttonsToRelease = new MouseButton[_heldMouseButtons.Count];
            _heldMouseButtons.CopyTo(buttonsToRelease);
            _heldMouseButtons.Clear();
            for (int i = 0; i < buttonsToRelease.Length; i++)
            {
                _injector.MouseUp(buttonsToRelease[i]);
            }
        }

        _prevLeftBumper = false;
        _prevRightBumper = false;
        _smoothedVelX = 0;
        _smoothedVelY = 0;
        _mouseRemainderX = 0f;
        _mouseRemainderY = 0f;
        _frameStopwatch.Reset();
        IsEmulationActive = false;
    }

    public static double EvaluateLookResponseCurve(double normalizedMagnitude)
    {
        double t = Math.Clamp(normalizedMagnitude, 0.0, 1.0);
        if (t <= InnerZoneBoundary)
        {
            return 0.55 * t * t;
        }

        double u = (t - InnerZoneBoundary) / (1.0 - InnerZoneBoundary);
        return InnerZoneMaxOutput + (1.0 - InnerZoneMaxOutput) * (0.45 * u + 0.55 * u * u);
    }

    private void UpdateRightStickLook(float stickX, float stickY, double deltaSeconds)
    {
        if (deltaSeconds <= 0) return;

        if (!float.IsFinite(stickX) || !float.IsFinite(stickY))
        {
            _smoothedVelX = 0;
            _smoothedVelY = 0;
            _mouseRemainderX = 0f;
            _mouseRemainderY = 0f;
            return;
        }

        double clampedDt = Math.Clamp(deltaSeconds, 0.001, 0.100);
        float magnitude = MathF.Sqrt(stickX * stickX + stickY * stickY);
        if (magnitude <= RightStickDeadzone)
        {
            _smoothedVelX = 0;
            _smoothedVelY = 0;
            _mouseRemainderX = 0f;
            _mouseRemainderY = 0f;
            return;
        }

        double normalizedMag = Math.Clamp((magnitude - RightStickDeadzone) / (1.0 - RightStickDeadzone), 0.0, 1.0);
        double curvedMag = EvaluateLookResponseCurve(normalizedMag);
        double sensitivity = Math.Clamp(LookSensitivity, 0.2f, 3.0f);
        double targetSpeed = BaseLookSpeedPixelsPerSecond * sensitivity * curvedMag;

        double dirX = stickX / magnitude;
        double dirY = (InvertLookY ? -stickY : stickY) / magnitude;

        double targetVelX = dirX * targetSpeed;
        double targetVelY = dirY * targetSpeed;

        double alpha = 1.0 - Math.Exp(-clampedDt / EmaTimeConstantSeconds);
        _smoothedVelX += (targetVelX - _smoothedVelX) * alpha;
        _smoothedVelY += (targetVelY - _smoothedVelY) * alpha;

        _mouseRemainderX += (float)(_smoothedVelX * clampedDt);
        _mouseRemainderY += (float)(_smoothedVelY * clampedDt);

        int dx = (int)MathF.Truncate(_mouseRemainderX);
        int dy = (int)MathF.Truncate(_mouseRemainderY);

        if (LinuxInputHelpers.ShouldSendRelativeMouseMove(dx, dy))
        {
            _mouseRemainderX -= dx;
            _mouseRemainderY -= dy;
            _injector.MouseMoveRelative(dx, dy);
        }
    }

    private void SetKeyState(VirtualKey key, bool isPressed)
    {
        if (isPressed)
        {
            if (_heldKeys.Add(key))
            {
                _injector.KeyDown(key);
            }
        }
        else
        {
            if (_heldKeys.Remove(key))
            {
                _injector.KeyUp(key);
            }
        }
    }

    private void SetMouseButtonState(MouseButton button, bool isPressed)
    {
        if (isPressed)
        {
            if (_heldMouseButtons.Add(button))
            {
                _injector.MouseDown(button);
            }
        }
        else
        {
            if (_heldMouseButtons.Remove(button))
            {
                _injector.MouseUp(button);
            }
        }
    }

    public void Dispose()
    {
        ReleaseAllInputs();
        if (_injector is IDisposable disposableInjector)
        {
            disposableInjector.Dispose();
        }
    }
}
