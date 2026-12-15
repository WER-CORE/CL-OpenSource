using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using CL.Core.Input;
using SDL3;

namespace CL_CLegendary_Launcher_.Avalonia.Input.Gamepad;

public sealed class Sdl3GamepadBackend : IGamepadBackend
{
    private const float CaptureAxisThreshold = 0.65f;

    private readonly Dictionary<uint, DeviceEntry> _openDevices = new();
    private uint _activeDeviceId;
    private bool _ownsSubsystem;
    private bool _disposed;

    private bool _isCapturingInput;
    private bool _captureBaselineReady;
    private GamepadButtonMask _captureBaselineButtons;
    private bool[] _captureBaselineRawButtons = Array.Empty<bool>();
    private byte[] _captureBaselineRawHats = Array.Empty<byte>();
    private float[] _captureBaselineRawAxes = Array.Empty<float>();

    private sealed class DeviceEntry
    {
        public DeviceEntry(IntPtr handle, bool isRawJoystick, GamepadDeviceInfo info)
        {
            Handle = handle;
            IsRawJoystick = isRawJoystick;
            Info = info;
        }

        public IntPtr Handle { get; }
        public bool IsRawJoystick { get; }
        public GamepadDeviceInfo Info { get; }
        public float[]? InitialRawAxes { get; set; }
    }

    public bool IsInitialized { get; private set; }
    public bool HasConnectedDevices => _openDevices.Count > 0;
    public string? LastError { get; private set; }
    public GamepadMappingConfig? MappingConfig { get; set; }
    public bool IsCapturingInput => _isCapturingInput;

    public GamepadDeviceInfo? ActiveDevice =>
        _activeDeviceId != 0 && _openDevices.TryGetValue(_activeDeviceId, out DeviceEntry? entry)
            ? entry.Info
            : null;

    public event Action<GamepadDeviceInfo>? DeviceConnected;
    public event Action<GamepadDeviceInfo>? DeviceDisconnected;
    public event Action<GamepadInputBinding>? RawInputCaptured;

    public void BeginInputCapture()
    {
        _isCapturingInput = true;
        _captureBaselineReady = false;
    }

    public void CancelInputCapture()
    {
        _isCapturingInput = false;
        _captureBaselineReady = false;
    }

    public bool Initialize()
    {
        if (_disposed) return false;
        if (IsInitialized) return true;

        try
        {
            SDL.SetHint(SDL.Hints.JoystickAllowBackgroundEvents, "1");

            if (!SDL.InitSubSystem(SDL.InitFlags.Gamepad | SDL.InitFlags.Joystick))
            {
                LastError = SDL.GetError();
                Debug.WriteLine($"[Gamepad][SDL3] InitSubSystem(Gamepad|Joystick) FAILED: {LastError}");
                return false;
            }

            _ownsSubsystem = true;
            IsInitialized = true;
            LastError = null;

            SDL.UpdateGamepads();
            SDL.UpdateJoysticks();
            int opened = ScanConnectedDevices();
            Debug.WriteLine($"[Gamepad][SDL3] Initialized ok=True, initialDevices={opened}");

            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            Debug.WriteLine($"[Gamepad][SDL3] Initialize EXCEPTION: {ex}");
            return false;
        }
    }

    public void Poll(ref GamepadSnapshot snapshot)
    {
        if (_disposed || !IsInitialized)
        {
            snapshot = GamepadSnapshot.Disconnected;
            return;
        }

        while (SDL.PollEvent(out SDL.Event ev))
        {
            switch ((SDL.EventType)ev.Type)
            {
                case SDL.EventType.GamepadAdded:
                    TryOpenDevice(ev.GDevice.Which);
                    break;

                case SDL.EventType.GamepadRemoved:
                    CloseDeviceById(ev.GDevice.Which);
                    break;

                case SDL.EventType.JoystickAdded:
                    TryOpenDevice(ev.JDevice.Which);
                    break;

                case SDL.EventType.JoystickRemoved:
                    CloseDeviceById(ev.JDevice.Which);
                    break;

                case SDL.EventType.GamepadButtonDown:
                    if (_openDevices.ContainsKey(ev.GButton.Which))
                    {
                        _activeDeviceId = ev.GButton.Which;
                    }
                    break;

                case SDL.EventType.GamepadAxisMotion:
                    if (Math.Abs((int)ev.GAxis.Value) > 8192 && _openDevices.ContainsKey(ev.GAxis.Which))
                    {
                        _activeDeviceId = ev.GAxis.Which;
                    }
                    break;

                case SDL.EventType.JoystickButtonDown:
                    if (_openDevices.ContainsKey(ev.JButton.Which))
                    {
                        _activeDeviceId = ev.JButton.Which;
                    }
                    break;

                case SDL.EventType.JoystickHatMotion:
                    if (ev.JHat.Value != 0 && _openDevices.ContainsKey(ev.JHat.Which))
                    {
                        _activeDeviceId = ev.JHat.Which;
                    }
                    break;

                case SDL.EventType.JoystickAxisMotion:
                    if (Math.Abs((int)ev.JAxis.Value) > 8192 && _openDevices.ContainsKey(ev.JAxis.Which))
                    {
                        _activeDeviceId = ev.JAxis.Which;
                    }
                    break;
            }
        }

        SDL.UpdateGamepads();
        SDL.UpdateJoysticks();

        if (_openDevices.Count == 0)
        {
            ScanConnectedDevices();
        }

        if (_activeDeviceId == 0 || !_openDevices.TryGetValue(_activeDeviceId, out DeviceEntry? entry))
        {
            snapshot = GamepadSnapshot.Disconnected;
            return;
        }

        GamepadRawInputState rawState = ReadRawInputState(entry);

        if (_isCapturingInput)
        {
            TryProcessInputCapture(entry, rawState);
            snapshot = new GamepadSnapshot(
                isConnected: true,
                activeDeviceId: _activeDeviceId,
                buttons: GamepadButtonMask.None,
                leftStickX: 0f,
                leftStickY: 0f,
                glyphStyle: entry.Info.GlyphStyle,
                rightStickX: 0f,
                rightStickY: 0f,
                deviceInfo: entry.Info);
            return;
        }

        GamepadMappingConfig? config = MappingConfig;
        GamepadProfile? profile = config?.FindProfile(entry.Info.Guid, entry.Info.Name);
        float deadzone = config?.StickDeadzone ?? 0.25f;

        var mapped = GamepadMappingEvaluator.ApplyProfile(in rawState, profile, deadzone);

        snapshot = new GamepadSnapshot(
            isConnected: true,
            activeDeviceId: _activeDeviceId,
            buttons: mapped.Buttons,
            leftStickX: mapped.LeftX,
            leftStickY: mapped.LeftY,
            glyphStyle: entry.Info.GlyphStyle,
            rightStickX: mapped.RightX,
            rightStickY: mapped.RightY,
            deviceInfo: entry.Info,
            leftTrigger: rawState.LeftTrigger,
            rightTrigger: rawState.RightTrigger);
    }

    private GamepadRawInputState ReadRawInputState(DeviceEntry entry)
    {
        if (!entry.IsRawJoystick)
        {
            GamepadButtonMask buttons = GamepadButtonMask.None;
            if (SDL.GetGamepadButton(entry.Handle, SDL.GamepadButton.DPadUp)) buttons |= GamepadButtonMask.DpadUp;
            if (SDL.GetGamepadButton(entry.Handle, SDL.GamepadButton.DPadDown)) buttons |= GamepadButtonMask.DpadDown;
            if (SDL.GetGamepadButton(entry.Handle, SDL.GamepadButton.DPadLeft)) buttons |= GamepadButtonMask.DpadLeft;
            if (SDL.GetGamepadButton(entry.Handle, SDL.GamepadButton.DPadRight)) buttons |= GamepadButtonMask.DpadRight;
            if (SDL.GetGamepadButton(entry.Handle, SDL.GamepadButton.South)) buttons |= GamepadButtonMask.South;
            if (SDL.GetGamepadButton(entry.Handle, SDL.GamepadButton.East)) buttons |= GamepadButtonMask.East;
            if (SDL.GetGamepadButton(entry.Handle, SDL.GamepadButton.LeftShoulder)) buttons |= GamepadButtonMask.LeftShoulder;
            if (SDL.GetGamepadButton(entry.Handle, SDL.GamepadButton.RightShoulder)) buttons |= GamepadButtonMask.RightShoulder;
            if (SDL.GetGamepadButton(entry.Handle, SDL.GamepadButton.West)) buttons |= GamepadButtonMask.West;
            if (SDL.GetGamepadButton(entry.Handle, SDL.GamepadButton.North)) buttons |= GamepadButtonMask.North;
            if (SDL.GetGamepadButton(entry.Handle, SDL.GamepadButton.Start)) buttons |= GamepadButtonMask.Start;
            if (SDL.GetGamepadButton(entry.Handle, SDL.GamepadButton.Back)) buttons |= GamepadButtonMask.Back;
            if (SDL.GetGamepadButton(entry.Handle, SDL.GamepadButton.RightStick)) buttons |= GamepadButtonMask.RightStick;

            float leftX = NormalizeAxis(SDL.GetGamepadAxis(entry.Handle, SDL.GamepadAxis.LeftX));
            float leftY = NormalizeAxis(SDL.GetGamepadAxis(entry.Handle, SDL.GamepadAxis.LeftY));
            float rightX = NormalizeAxis(SDL.GetGamepadAxis(entry.Handle, SDL.GamepadAxis.RightX));
            float rightY = NormalizeAxis(SDL.GetGamepadAxis(entry.Handle, SDL.GamepadAxis.RightY));
            float leftTrigger = NormalizeTrigger(SDL.GetGamepadAxis(entry.Handle, SDL.GamepadAxis.LeftTrigger));
            float rightTrigger = NormalizeTrigger(SDL.GetGamepadAxis(entry.Handle, SDL.GamepadAxis.RightTrigger));

            return new GamepadRawInputState(
                isRawJoystick: false,
                standardButtons: buttons,
                leftStickX: leftX,
                leftStickY: leftY,
                rightStickX: rightX,
                rightStickY: rightY,
                leftTrigger: leftTrigger,
                rightTrigger: rightTrigger);
        }

        int numButtons = Math.Max(0, SDL.GetNumJoystickButtons(entry.Handle));
        bool[] rawButtons = new bool[numButtons];
        for (int i = 0; i < numButtons; i++)
        {
            rawButtons[i] = SDL.GetJoystickButton(entry.Handle, i);
        }

        int numHats = Math.Max(0, SDL.GetNumJoystickHats(entry.Handle));
        byte[] rawHats = new byte[numHats];
        for (int i = 0; i < numHats; i++)
        {
            rawHats[i] = (byte)SDL.GetJoystickHat(entry.Handle, i);
        }

        int numAxes = Math.Max(0, SDL.GetNumJoystickAxes(entry.Handle));
        float[] rawAxes = new float[numAxes];
        for (int i = 0; i < numAxes; i++)
        {
            rawAxes[i] = NormalizeAxis(SDL.GetJoystickAxis(entry.Handle, i));
        }

        if (entry.InitialRawAxes == null && rawAxes.Length > 0)
        {
            entry.InitialRawAxes = (float[])rawAxes.Clone();
        }

        float lx = numAxes > 0 ? rawAxes[0] : 0f;
        float ly = numAxes > 1 ? rawAxes[1] : 0f;
        var (rx, ry, lt, rt) = LinuxInputHelpers.ResolveRawJoystickRightStickAndTriggers(rawAxes, entry.InitialRawAxes);

        return new GamepadRawInputState(
            isRawJoystick: true,
            standardButtons: GamepadButtonMask.None,
            leftStickX: lx,
            leftStickY: ly,
            rightStickX: rx,
            rightStickY: ry,
            rawButtons: rawButtons,
            rawHats: rawHats,
            rawAxes: rawAxes,
            leftTrigger: lt,
            rightTrigger: rt);
    }

    private static float NormalizeTrigger(short raw)
    {
        return Math.Clamp(raw / 32767f, 0f, 1f);
    }

    private void TryProcessInputCapture(DeviceEntry entry, in GamepadRawInputState raw)
    {
        if (!_captureBaselineReady)
        {
            _captureBaselineReady = true;
            _captureBaselineButtons = raw.StandardButtons;
            _captureBaselineRawButtons = raw.RawButtons != null ? (bool[])raw.RawButtons.Clone() : Array.Empty<bool>();
            _captureBaselineRawHats = raw.RawHats != null ? (byte[])raw.RawHats.Clone() : Array.Empty<byte>();
            _captureBaselineRawAxes = raw.RawAxes != null ? (float[])raw.RawAxes.Clone() : Array.Empty<float>();
            return;
        }

        GamepadInputBinding? captured = null;

        if (!entry.IsRawJoystick)
        {
            GamepadButtonMask newlyPressed = raw.StandardButtons & ~_captureBaselineButtons;
            if (newlyPressed != GamepadButtonMask.None)
            {
                int rawBits = (int)newlyPressed;
                int lowestBit = rawBits & -rawBits;
                captured = new GamepadInputBinding(GamepadInputBindingKind.GamepadButton, lowestBit);
            }
            _captureBaselineButtons = raw.StandardButtons;
        }
        else
        {
            if (raw.RawButtons != null)
            {
                for (int i = 0; i < raw.RawButtons.Length; i++)
                {
                    bool prev = i < _captureBaselineRawButtons.Length && _captureBaselineRawButtons[i];
                    if (raw.RawButtons[i] && !prev)
                    {
                        captured = new GamepadInputBinding(GamepadInputBindingKind.RawButton, i);
                        break;
                    }
                }
                _captureBaselineRawButtons = (bool[])raw.RawButtons.Clone();
            }

            if (captured == null && raw.RawHats != null)
            {
                for (int i = 0; i < raw.RawHats.Length; i++)
                {
                    byte prev = i < _captureBaselineRawHats.Length ? _captureBaselineRawHats[i] : (byte)0;
                    byte newlySet = (byte)(raw.RawHats[i] & ~prev);
                    if (newlySet != 0)
                    {
                        byte dir = (newlySet & 1) != 0 ? (byte)1
                            : (newlySet & 2) != 0 ? (byte)2
                            : (newlySet & 4) != 0 ? (byte)4
                            : (byte)8;
                        captured = new GamepadInputBinding(
                            GamepadInputBindingKind.RawHat,
                            GamepadInputBinding.PackHatCode(i, dir));
                        break;
                    }
                }
                _captureBaselineRawHats = (byte[])raw.RawHats.Clone();
            }

            if (captured == null && raw.RawAxes != null)
            {
                for (int i = 0; i < raw.RawAxes.Length; i++)
                {
                    float prev = i < _captureBaselineRawAxes.Length ? _captureBaselineRawAxes[i] : 0f;
                    float cur = raw.RawAxes[i];
                    if (cur >= CaptureAxisThreshold && prev < CaptureAxisThreshold)
                    {
                        captured = new GamepadInputBinding(GamepadInputBindingKind.RawAxisPositive, i);
                        break;
                    }
                    if (cur <= -CaptureAxisThreshold && prev > -CaptureAxisThreshold)
                    {
                        captured = new GamepadInputBinding(GamepadInputBindingKind.RawAxisNegative, i);
                        break;
                    }
                }
                _captureBaselineRawAxes = (float[])raw.RawAxes.Clone();
            }
        }

        if (captured != null)
        {
            _isCapturingInput = false;
            _captureBaselineReady = false;
            RawInputCaptured?.Invoke(captured);
        }
    }

    private int ScanConnectedDevices()
    {
        uint[]? joystickIds = SDL.GetJoysticks(out _);
        if (joystickIds != null)
        {
            for (int i = 0; i < joystickIds.Length; i++)
            {
                TryOpenDevice(joystickIds[i]);
            }
        }

        uint[]? gamepadIds = SDL.GetGamepads(out _);
        if (gamepadIds != null)
        {
            for (int i = 0; i < gamepadIds.Length; i++)
            {
                TryOpenDevice(gamepadIds[i]);
            }
        }

        return _openDevices.Count;
    }

    private void TryOpenDevice(uint instanceId)
    {
        if (instanceId == 0 || _openDevices.ContainsKey(instanceId)) return;

        bool isGamepad = SDL.IsGamepad(instanceId);
        if (isGamepad)
        {
            IntPtr handle = SDL.OpenGamepad(instanceId);
            if (handle == IntPtr.Zero)
            {
                Debug.WriteLine($"[Gamepad][SDL3] OpenGamepad({instanceId}) failed: {SDL.GetError()}");
                return;
            }

            string name = SDL.GetGamepadName(handle) ?? $"Gamepad #{instanceId}";
            IntPtr joyHandle = SDL.GetGamepadJoystick(handle);
            string guid = joyHandle != IntPtr.Zero ? ReadJoystickGuid(joyHandle) : string.Empty;
            GamepadGlyphStyle glyphStyle = DetectGlyphStyle(handle, name, out bool isUnknown);

            var info = new GamepadDeviceInfo(instanceId, name, guid, glyphStyle, isUnknown);
            _openDevices[instanceId] = new DeviceEntry(handle, isRawJoystick: false, info);
            if (_activeDeviceId == 0)
            {
                _activeDeviceId = instanceId;
            }

            Debug.WriteLine($"[Gamepad][SDL3] Opened Gamepad id={instanceId} name='{name}' guid='{guid}' glyph={glyphStyle} unknown={isUnknown}");
            DeviceConnected?.Invoke(info);
            return;
        }

        IntPtr joystick = SDL.OpenJoystick(instanceId);
        if (joystick == IntPtr.Zero)
        {
            Debug.WriteLine($"[Gamepad][SDL3] OpenJoystick({instanceId}) failed: {SDL.GetError()}");
            return;
        }

        string joyName = SDL.GetJoystickName(joystick) ?? $"Joystick #{instanceId}";
        string joyGuid = ReadJoystickGuid(joystick);
        var rawInfo = new GamepadDeviceInfo(instanceId, joyName, joyGuid, GamepadGlyphStyle.Generic, isUnknownGamepad: true);
        _openDevices[instanceId] = new DeviceEntry(joystick, isRawJoystick: true, rawInfo);
        if (_activeDeviceId == 0)
        {
            _activeDeviceId = instanceId;
        }

        Debug.WriteLine($"[Gamepad][SDL3] Opened Raw Joystick id={instanceId} name='{joyName}' guid='{joyGuid}'");
        DeviceConnected?.Invoke(rawInfo);
    }

    private void CloseDeviceById(uint instanceId)
    {
        if (!_openDevices.Remove(instanceId, out DeviceEntry? entry))
        {
            return;
        }

        if (entry.Handle != IntPtr.Zero)
        {
            if (entry.IsRawJoystick)
            {
                SDL.CloseJoystick(entry.Handle);
            }
            else
            {
                SDL.CloseGamepad(entry.Handle);
            }
        }

        if (_activeDeviceId == instanceId)
        {
            _activeDeviceId = 0;
            foreach (uint remainingId in _openDevices.Keys)
            {
                _activeDeviceId = remainingId;
                break;
            }
        }

        Debug.WriteLine($"[Gamepad][SDL3] Removed id={instanceId} newActive={_activeDeviceId}");
        DeviceDisconnected?.Invoke(entry.Info);
    }

    private static string ReadJoystickGuid(IntPtr joystickHandle)
    {
        try
        {
            SDL.GUID guid = SDL.GetJoystickGUID(joystickHandle);
            ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref guid, 1));
            return Convert.ToHexString(bytes).ToLowerInvariant();
        }
        catch
        {
            return string.Empty;
        }
    }

    private static GamepadGlyphStyle DetectGlyphStyle(IntPtr handle, string? deviceName, out bool isUnknownGamepad)
    {
        SDL.GamepadType gamepadType = SDL.GetGamepadType(handle);
        switch (gamepadType)
        {
            case SDL.GamepadType.PS3:
            case SDL.GamepadType.PS4:
            case SDL.GamepadType.PS5:
                isUnknownGamepad = false;
                return GamepadGlyphStyle.PlayStation;

            case SDL.GamepadType.NintendoSwitchPro:
            case SDL.GamepadType.NintendoSwitchJoyconLeft:
            case SDL.GamepadType.NintendoSwitchJoyconRight:
            case SDL.GamepadType.NintendoSwitchJoyconPair:
                isUnknownGamepad = false;
                return GamepadGlyphStyle.Nintendo;

            case SDL.GamepadType.Xbox360:
            case SDL.GamepadType.XboxOne:
                isUnknownGamepad = false;
                return GamepadGlyphStyle.Xbox;

            default:
                GamepadGlyphStyle byName = GamepadGlyphMapper.MapDeviceNameFallback(deviceName);
                if (byName != GamepadGlyphStyle.Xbox)
                {
                    isUnknownGamepad = false;
                    return byName;
                }

                SDL.GamepadButtonLabel southLabel = SDL.GetGamepadButtonLabel(handle, SDL.GamepadButton.South);
                switch (southLabel)
                {
                    case SDL.GamepadButtonLabel.Cross:
                        isUnknownGamepad = false;
                        return GamepadGlyphStyle.PlayStation;
                    case SDL.GamepadButtonLabel.B:
                        isUnknownGamepad = false;
                        return GamepadGlyphStyle.Nintendo;
                    case SDL.GamepadButtonLabel.A:
                        isUnknownGamepad = false;
                        return GamepadGlyphStyle.Xbox;
                    default:
                        isUnknownGamepad = gamepadType == SDL.GamepadType.Unknown;
                        return isUnknownGamepad ? GamepadGlyphStyle.Generic : GamepadGlyphStyle.Xbox;
                }
        }
    }

    private static float NormalizeAxis(short rawValue)
    {
        return Math.Clamp(rawValue / 32767f, -1f, 1f);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        foreach (DeviceEntry entry in _openDevices.Values)
        {
            if (entry.Handle != IntPtr.Zero)
            {
                if (entry.IsRawJoystick)
                {
                    SDL.CloseJoystick(entry.Handle);
                }
                else
                {
                    SDL.CloseGamepad(entry.Handle);
                }
            }
        }
        _openDevices.Clear();
        _activeDeviceId = 0;

        if (_ownsSubsystem)
        {
            _ownsSubsystem = false;
            IsInitialized = false;
            try
            {
                SDL.QuitSubSystem(SDL.InitFlags.Gamepad | SDL.InitFlags.Joystick);
                SDL.Quit();
                Debug.WriteLine("[Gamepad][SDL3] Disposed and quit SDL3");
            }
            catch
            {
            }
        }
    }
}
