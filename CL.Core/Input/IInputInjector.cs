namespace CL.Core.Input;

public enum VirtualKey
{
    W = 0,
    A,
    S,
    D,
    Space,
    LeftShift,
    E,
    Q,
    Escape,
    Tab,
    F5,
    Up,
    Down,
    Left,
    Right
}

public enum MouseButton
{
    Left = 0,
    Right = 1
}

public interface IInputInjector
{
    bool IsAvailable { get; }
    string InjectorName => GetType().Name;
    void WarmUp() { }
    void KeyDown(VirtualKey key);
    void KeyUp(VirtualKey key);
    void MouseMoveRelative(int dx, int dy);
    void MouseDown(MouseButton button);
    void MouseUp(MouseButton button);
    void MouseWheel(int delta);
}

public interface IGameWindowFocusProvider
{
    bool IsProcessWindowFocused(int processId);
}
