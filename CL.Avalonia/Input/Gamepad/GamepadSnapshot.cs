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
        GamepadDeviceInfo? deviceInfo = null)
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
    }

    public bool IsConnected { get; }
    public uint ActiveDeviceId { get; }
    public GamepadButtonMask Buttons { get; }
    public float LeftStickX { get; }
    public float LeftStickY { get; }
    public float RightStickX { get; }
    public float RightStickY { get; }
    public GamepadGlyphStyle GlyphStyle { get; }
    public GamepadDeviceInfo? DeviceInfo { get; }

    public static GamepadSnapshot Disconnected => default;
}
