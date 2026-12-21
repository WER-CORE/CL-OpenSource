namespace CL_CLegendary_Launcher_.Avalonia.Input.Gamepad;

public readonly struct GamepadSnapshot
{
    public GamepadSnapshot(
        bool isConnected,
        uint activeDeviceId,
        GamepadButtonMask buttons,
        float leftStickX,
        float leftStickY,
        GamepadGlyphStyle glyphStyle,
        float rightStickX = 0f,
        float rightStickY = 0f,
        GamepadDeviceInfo? deviceInfo = null,
        float leftTrigger = 0f,
        float rightTrigger = 0f)
    {
        IsConnected = isConnected;
        ActiveDeviceId = activeDeviceId;
        Buttons = buttons;
        LeftStickX = leftStickX;
        LeftStickY = leftStickY;
        GlyphStyle = glyphStyle;
        RightStickX = rightStickX;
        RightStickY = rightStickY;
        DeviceInfo = deviceInfo;
        LeftTrigger = leftTrigger;
        RightTrigger = rightTrigger;
    }

    public bool IsConnected { get; }
    public uint ActiveDeviceId { get; }
    public GamepadButtonMask Buttons { get; }
    public float LeftStickX { get; }
    public float LeftStickY { get; }
    public float RightStickX { get; }
    public float RightStickY { get; }
    public float LeftTrigger { get; }
    public float RightTrigger { get; }
    public GamepadGlyphStyle GlyphStyle { get; }
    public GamepadDeviceInfo? DeviceInfo { get; }

    public static GamepadSnapshot Disconnected => default;
}
