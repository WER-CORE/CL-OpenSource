namespace CL_CLegendary_Launcher_.Avalonia.Input.Gamepad;

public sealed class GamepadDeviceInfo
{
    public GamepadDeviceInfo(
        uint instanceId,
        string name,
        string guid,
        GamepadGlyphStyle glyphStyle,
        bool isUnknownGamepad)
    {
        InstanceId = instanceId;
        Name = string.IsNullOrWhiteSpace(name) ? $"Gamepad #{instanceId}" : name;
        Guid = guid ?? string.Empty;
        GlyphStyle = glyphStyle;
        IsUnknownGamepad = isUnknownGamepad;
    }

    public uint InstanceId { get; }
    public string Name { get; }
    public string Guid { get; }
    public GamepadGlyphStyle GlyphStyle { get; }
    public bool IsUnknownGamepad { get; }
    public string ProfileKey => !string.IsNullOrWhiteSpace(Guid) ? Guid : Name;
}
