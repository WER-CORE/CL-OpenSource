using System;

namespace CL_CLegendary_Launcher_.Avalonia.Input.Gamepad;

public interface IGamepadBackend : IDisposable
{
    bool IsInitialized { get; }
    bool HasConnectedDevices { get; }

    GamepadDeviceInfo? ActiveDevice => null;
    GamepadMappingConfig? MappingConfig { get => null; set { } }
    bool IsCapturingInput => false;

    event Action<GamepadDeviceInfo>? DeviceConnected { add { } remove { } }
    event Action<GamepadDeviceInfo>? DeviceDisconnected { add { } remove { } }
    event Action<GamepadInputBinding>? RawInputCaptured { add { } remove { } }

    bool Initialize();
    void Poll(ref GamepadSnapshot snapshot);
    void BeginInputCapture() { }
    void CancelInputCapture() { }
}
