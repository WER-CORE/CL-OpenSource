using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using CL.Core.Services;

namespace CL.Core.Input;

public readonly record struct LinuxInputEvent(ushort Type, ushort Code, int Value);

public static class LinuxInputHelpers
{
    public const ushort EvSyn = 0x00;
    public const ushort EvRel = 0x02;
    public const ushort SynReport = 0x00;
    public const ushort RelWheel = 0x08;
    public const ushort RelWheelHiRes = 0x0b;
    public const int WheelHiResStep = 120;

    public static bool ShouldSendRelativeMouseMove(int dx, int dy) => dx != 0 || dy != 0;

    public static int NormalizePortalDiscreteWheelStep(int delta) => delta == 0 ? 0 : -Math.Sign(delta);

    public static LinuxInputEvent[] BuildUInputWheelEvents(int delta)
    {
        if (delta == 0)
        {
            return Array.Empty<LinuxInputEvent>();
        }

        int sign = Math.Sign(delta);
        int steps = Math.Abs(delta);
        var events = new LinuxInputEvent[steps * 3];
        int idx = 0;

        for (int i = 0; i < steps; i++)
        {
            events[idx++] = new LinuxInputEvent(EvRel, RelWheel, sign);
            events[idx++] = new LinuxInputEvent(EvRel, RelWheelHiRes, sign * WheelHiResStep);
            events[idx++] = new LinuxInputEvent(EvSyn, SynReport, 0);
        }

        return events;
    }

    public static (float RightX, float RightY, float LeftTrigger, float RightTrigger) ResolveRawJoystickRightStickAndTriggers(
        float[] rawAxes,
        float[]? baselineAxes)
    {
        int numAxes = rawAxes.Length;
        if (numAxes >= 6 &&
            baselineAxes != null &&
            baselineAxes.Length >= 6 &&
            baselineAxes[2] <= -0.85f &&
            baselineAxes[5] <= -0.85f)
        {
            float evdevRx = rawAxes[3];
            float evdevRy = rawAxes[4];
            if (MathF.Abs(baselineAxes[3]) > 0.85f) evdevRx = 0f;
            if (MathF.Abs(baselineAxes[4]) > 0.85f) evdevRy = 0f;

            float evdevLt = Math.Clamp((rawAxes[2] + 1f) * 0.5f, 0f, 1f);
            float evdevRt = Math.Clamp((rawAxes[5] + 1f) * 0.5f, 0f, 1f);
            return (evdevRx, evdevRy, evdevLt, evdevRt);
        }

        float rx = numAxes > 2 ? rawAxes[2] : 0f;
        float ry = numAxes > 3 ? rawAxes[3] : 0f;
        if (baselineAxes != null)
        {
            if (numAxes > 2 && baselineAxes.Length > 2 && MathF.Abs(baselineAxes[2]) > 0.85f) rx = 0f;
            if (numAxes > 3 && baselineAxes.Length > 3 && MathF.Abs(baselineAxes[3]) > 0.85f) ry = 0f;
        }

        float lt = numAxes > 4 ? Math.Clamp((rawAxes[4] + 1f) * 0.5f, 0f, 1f) : 0f;
        float rt = numAxes > 5 ? Math.Clamp((rawAxes[5] + 1f) * 0.5f, 0f, 1f) : 0f;
        return (rx, ry, lt, rt);
    }
}

public static class PlatformInputInjectorFactory
{
    public static IInputInjector Create()
    {
        if (OperatingSystem.IsWindows())
        {
            return new WindowsInputInjector();
        }

        if (OperatingSystem.IsLinux())
        {
            return new LinuxCompositeInputInjector();
        }

        if (OperatingSystem.IsMacOS())
        {
            return new MacInputInjector();
        }

        return new NoOpInputInjector();
    }
}

public sealed class LinuxCompositeInputInjector : IInputInjector, IDisposable
{
    private static readonly NoOpInputInjector PendingNoOp = new();

    private readonly bool _preferPortal;
    private readonly WaylandPortalInputInjector? _portal;
    private LinuxInputInjector? _x11;
    private bool _loggedSelection;
    private bool _loggedFallback;

    public LinuxCompositeInputInjector()
    {
        _preferPortal = ShouldPreferWaylandPortal();
        _portal = _preferPortal ? new WaylandPortalInputInjector() : null;
        if (!_preferPortal)
        {
            _x11 = new LinuxInputInjector();
        }
    }

    public static bool ShouldPreferWaylandPortal()
    {
        return ShouldPreferWaylandPortal(
            OperatingSystem.IsLinux(),
            File.Exists("/.flatpak-info"),
            Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"),
            Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"),
            Environment.GetEnvironmentVariable("FLATPAK_ID"));
    }

    public static bool ShouldPreferWaylandPortal(
        bool isLinux,
        bool isFlatpak,
        string? xdgSessionType,
        string? waylandDisplay,
        string? flatpakId = null)
    {
        if (!isLinux) return false;
        return isFlatpak ||
               !string.IsNullOrWhiteSpace(flatpakId) ||
               string.Equals(xdgSessionType?.Trim(), "wayland", StringComparison.OrdinalIgnoreCase) ||
               !string.IsNullOrWhiteSpace(waylandDisplay);
    }

    public static string[] ResolvePreferredInjectorOrder(
        bool isLinux,
        bool isFlatpak,
        string? xdgSessionType,
        string? waylandDisplay,
        string? x11Display,
        string? flatpakId = null)
    {
        if (!isLinux)
        {
            return Array.Empty<string>();
        }

        if (ShouldPreferWaylandPortal(isLinux, isFlatpak, xdgSessionType, waylandDisplay, flatpakId))
        {
            return !string.IsNullOrWhiteSpace(x11Display)
                ? new[] { "WaylandPortal", "X11" }
                : new[] { "WaylandPortal" };
        }

        return new[] { "X11" };
    }

    private LinuxInputInjector GetOrCreateX11() => _x11 ??= new LinuxInputInjector();

    public string InjectorName
    {
        get
        {
            if (_preferPortal && _portal != null)
            {
                if (_portal.IsAvailable || !_portal.HasFailed)
                {
                    return _portal.InjectorName;
                }

                LinuxInputInjector x11Fallback = GetOrCreateX11();
                return x11Fallback.IsAvailable ? x11Fallback.InjectorName : "None";
            }

            LinuxInputInjector x11 = GetOrCreateX11();
            return x11.IsAvailable ? x11.InjectorName : "None";
        }
    }

    public bool IsAvailable
    {
        get
        {
            if (_preferPortal && _portal != null)
            {
                return _portal.IsAvailable || (_portal.HasFailed && GetOrCreateX11().IsAvailable);
            }

            return GetOrCreateX11().IsAvailable;
        }
    }

    public void WarmUp()
    {
        if (_preferPortal && _portal != null)
        {
            PreviewConsoleLogger.Info("[Gamepad][Linux] Selecting WaylandPortal input injector (Wayland/Flatpak session)");
            _portal.WarmUp();
            return;
        }

        LinuxInputInjector x11 = GetOrCreateX11();
        PreviewConsoleLogger.Info($"[Gamepad][Linux] Selecting {x11.InjectorName} input injector (WaylandPortal not preferred)");
        x11.WarmUp();
    }

    private IInputInjector ResolveActiveInjector()
    {
        if (_preferPortal && _portal != null)
        {
            if (_portal.IsAvailable)
            {
                if (!_loggedSelection)
                {
                    _loggedSelection = true;
                    PreviewConsoleLogger.Info("[Gamepad][Linux] Active input injector: WaylandPortal");
                }
                return _portal;
            }

            if (!_portal.HasFailed)
            {
                _portal.WarmUp();
                return PendingNoOp;
            }

            LinuxInputInjector x11Fallback = GetOrCreateX11();
            if (!_loggedFallback)
            {
                _loggedFallback = true;
                string reason = string.IsNullOrWhiteSpace(_portal.LastFailureReason)
                    ? "session initialization failed"
                    : _portal.LastFailureReason;
                PreviewConsoleLogger.Warn($"[Gamepad][Linux] WaylandPortal unavailable ({reason}); falling back to {(x11Fallback.IsAvailable ? x11Fallback.InjectorName : "None")}");
            }

            return x11Fallback.IsAvailable ? x11Fallback : PendingNoOp;
        }

        LinuxInputInjector x11 = GetOrCreateX11();
        if (!_loggedSelection && x11.IsAvailable)
        {
            _loggedSelection = true;
            PreviewConsoleLogger.Info($"[Gamepad][Linux] Active input injector: {x11.InjectorName}");
        }

        return x11;
    }

    public void KeyDown(VirtualKey key) => ResolveActiveInjector().KeyDown(key);

    public void KeyUp(VirtualKey key) => ResolveActiveInjector().KeyUp(key);

    public void MouseMoveRelative(int dx, int dy) => ResolveActiveInjector().MouseMoveRelative(dx, dy);

    public void MouseDown(MouseButton button) => ResolveActiveInjector().MouseDown(button);

    public void MouseUp(MouseButton button) => ResolveActiveInjector().MouseUp(button);

    public void MouseWheel(int delta) => ResolveActiveInjector().MouseWheel(delta);

    public void Dispose()
    {
        _portal?.Dispose();
        _x11?.Dispose();
    }
}

public sealed class NoOpInputInjector : IInputInjector
{
    public bool IsAvailable => false;
    public void KeyDown(VirtualKey key) { }
    public void KeyUp(VirtualKey key) { }
    public void MouseMoveRelative(int dx, int dy) { }
    public void MouseDown(MouseButton button) { }
    public void MouseUp(MouseButton button) { }
    public void MouseWheel(int delta) { }
}

public sealed class WindowsInputInjector : IInputInjector
{
    private const uint INPUT_MOUSE = 0;
    private const uint INPUT_KEYBOARD = 1;

    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_SCANCODE = 0x0008;

    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const uint MOUSEEVENTF_WHEEL = 0x0800;

    private const uint MAPVK_VK_TO_VSC = 0;
    private const int WHEEL_DELTA = 120;

    public string InjectorName => "Windows";
    public bool IsAvailable => OperatingSystem.IsWindows();

    public void KeyDown(VirtualKey key) => SendKey(key, isKeyUp: false);

    public void KeyUp(VirtualKey key) => SendKey(key, isKeyUp: true);

    public void MouseMoveRelative(int dx, int dy)
    {
        if (!IsAvailable || !LinuxInputHelpers.ShouldSendRelativeMouseMove(dx, dy)) return;
        SendMouse(dx, dy, 0, MOUSEEVENTF_MOVE);
    }

    public void MouseDown(MouseButton button)
    {
        if (!IsAvailable) return;
        uint flag = button == MouseButton.Left ? MOUSEEVENTF_LEFTDOWN : MOUSEEVENTF_RIGHTDOWN;
        SendMouse(0, 0, 0, flag);
    }

    public void MouseUp(MouseButton button)
    {
        if (!IsAvailable) return;
        uint flag = button == MouseButton.Left ? MOUSEEVENTF_LEFTUP : MOUSEEVENTF_RIGHTUP;
        SendMouse(0, 0, 0, flag);
    }

    public void MouseWheel(int delta)
    {
        if (!IsAvailable || delta == 0) return;
        SendMouse(0, 0, unchecked((uint)(delta * WHEEL_DELTA)), MOUSEEVENTF_WHEEL);
    }

    private void SendKey(VirtualKey key, bool isKeyUp)
    {
        if (!IsAvailable) return;
        try
        {
            (ushort vk, bool isExtended) = ToWindowsVk(key);
            ushort scanCode = (ushort)MapVirtualKeyW(vk, MAPVK_VK_TO_VSC);
            uint flags = KEYEVENTF_SCANCODE;
            if (isExtended) flags |= KEYEVENTF_EXTENDEDKEY;
            if (isKeyUp) flags |= KEYEVENTF_KEYUP;

            var input = new INPUT
            {
                type = INPUT_KEYBOARD,
                U = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = vk,
                        wScan = scanCode,
                        dwFlags = flags,
                        time = 0,
                        dwExtraInfo = IntPtr.Zero
                    }
                }
            };

            SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Gamepad][WinInput] SendKey failed: {ex.Message}");
        }
    }

    private static void SendMouse(int dx, int dy, uint mouseData, uint flags)
    {
        try
        {
            var input = new INPUT
            {
                type = INPUT_MOUSE,
                U = new InputUnion
                {
                    mi = new MOUSEINPUT
                    {
                        dx = dx,
                        dy = dy,
                        mouseData = mouseData,
                        dwFlags = flags,
                        time = 0,
                        dwExtraInfo = IntPtr.Zero
                    }
                }
            };

            SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Gamepad][WinInput] SendMouse failed: {ex.Message}");
        }
    }

    private static (ushort Vk, bool IsExtended) ToWindowsVk(VirtualKey key) => key switch
    {
        VirtualKey.W => (0x57, false),
        VirtualKey.A => (0x41, false),
        VirtualKey.S => (0x53, false),
        VirtualKey.D => (0x44, false),
        VirtualKey.Space => (0x20, false),
        VirtualKey.LeftShift => (0xA0, false),
        VirtualKey.E => (0x45, false),
        VirtualKey.Q => (0x51, false),
        VirtualKey.Escape => (0x1B, false),
        VirtualKey.Tab => (0x09, false),
        VirtualKey.F5 => (0x74, false),
        VirtualKey.Up => (0x26, true),
        VirtualKey.Down => (0x28, true),
        VirtualKey.Left => (0x25, true),
        VirtualKey.Right => (0x27, true),
        _ => (0, false)
    };

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKeyW(uint uCode, uint uMapType);

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public MOUSEINPUT mi;
        [FieldOffset(0)]
        public KEYBDINPUT ki;
        [FieldOffset(0)]
        public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }
}

public sealed class LinuxInputInjector : IInputInjector, IDisposable
{
    private IntPtr _display;
    private bool _available;
    private bool _disposed;
    private bool _loggedUnavailable;

    public LinuxInputInjector()
    {
        EnsureDisplayInitialized();
    }

    public string InjectorName => "X11";
    public bool IsAvailable => EnsureDisplayInitialized();

    private bool EnsureDisplayInitialized()
    {
        if (_disposed || !OperatingSystem.IsLinux()) return false;
        if (_display != IntPtr.Zero && _available) return true;

        try
        {
            if (TryOpenDisplayCandidate(null) ||
                TryOpenDisplayCandidate(":0") ||
                TryOpenDisplayCandidate(":1"))
            {
                return true;
            }

            if (!_loggedUnavailable)
            {
                _loggedUnavailable = true;
                PreviewConsoleLogger.Warn("[Gamepad][X11] Unable to open X11 display or XTest extension unavailable");
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Gamepad][LinuxInput] X11/XTest unavailable: {ex.Message}");
            if (!_loggedUnavailable)
            {
                _loggedUnavailable = true;
                PreviewConsoleLogger.Warn($"[Gamepad][X11] X11/XTest unavailable: {ex.Message}");
            }
            if (_display != IntPtr.Zero)
            {
                try { XCloseDisplay(_display); } catch { }
                _display = IntPtr.Zero;
            }
            _available = false;
        }

        return false;
    }

    private bool TryOpenDisplayCandidate(string? displayName)
    {
        IntPtr candidate = string.IsNullOrWhiteSpace(displayName)
            ? XOpenDisplay(IntPtr.Zero)
            : XOpenDisplayByName(displayName);

        if (candidate == IntPtr.Zero) return false;

        if (XTestQueryExtension(candidate, out _, out _, out _, out _) == 0)
        {
            XCloseDisplay(candidate);
            return false;
        }

        _display = candidate;
        _available = true;
        _loggedUnavailable = false;
        string resolvedDisplay = displayName ?? Environment.GetEnvironmentVariable("DISPLAY") ?? "default";
        PreviewConsoleLogger.Info($"[Gamepad][X11] Initialized X11/XTest display '{resolvedDisplay}'");
        return true;
    }

    public void WarmUp()
    {
        EnsureDisplayInitialized();
    }

    public void KeyDown(VirtualKey key) => SendKey(key, true);

    public void KeyUp(VirtualKey key) => SendKey(key, false);

    public void MouseMoveRelative(int dx, int dy)
    {
        if (!LinuxInputHelpers.ShouldSendRelativeMouseMove(dx, dy) || !EnsureDisplayInitialized()) return;
        try
        {
            XTestFakeRelativeMotionEvent(_display, dx, dy, 0);
            XFlush(_display);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Gamepad][LinuxInput] MouseMoveRelative failed: {ex.Message}");
        }
    }

    public void MouseDown(MouseButton button)
    {
        if (!IsAvailable) return;
        SendMouseButton(button == MouseButton.Left ? 1u : 3u, true);
    }

    public void MouseUp(MouseButton button)
    {
        if (!IsAvailable) return;
        SendMouseButton(button == MouseButton.Left ? 1u : 3u, false);
    }

    public void MouseWheel(int delta)
    {
        if (!IsAvailable || delta == 0) return;
        uint btn = delta > 0 ? 4u : 5u;
        int steps = Math.Abs(delta);
        for (int i = 0; i < steps; i++)
        {
            SendMouseButton(btn, true);
            SendMouseButton(btn, false);
        }
    }

    private void SendKey(VirtualKey key, bool isPress)
    {
        if (!IsAvailable) return;
        try
        {
            ulong keysym = ToX11Keysym(key);
            if (keysym == 0) return;
            uint keycode = XKeysymToKeycode(_display, keysym);
            if (keycode == 0) return;
            XTestFakeKeyEvent(_display, keycode, isPress ? 1 : 0, 0);
            XFlush(_display);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Gamepad][LinuxInput] SendKey failed: {ex.Message}");
        }
    }

    private void SendMouseButton(uint button, bool isPress)
    {
        try
        {
            XTestFakeButtonEvent(_display, button, isPress ? 1 : 0, 0);
            XFlush(_display);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Gamepad][LinuxInput] SendMouseButton failed: {ex.Message}");
        }
    }

    private static ulong ToX11Keysym(VirtualKey key) => key switch
    {
        VirtualKey.W => 0x0077,
        VirtualKey.A => 0x0061,
        VirtualKey.S => 0x0073,
        VirtualKey.D => 0x0064,
        VirtualKey.Space => 0x0020,
        VirtualKey.LeftShift => 0xFFE1,
        VirtualKey.E => 0x0065,
        VirtualKey.Q => 0x0071,
        VirtualKey.Escape => 0xFF1B,
        VirtualKey.Tab => 0xFF09,
        VirtualKey.F5 => 0xFFC2,
        VirtualKey.Up => 0xFF52,
        VirtualKey.Down => 0xFF54,
        VirtualKey.Left => 0xFF51,
        VirtualKey.Right => 0xFF53,
        _ => 0
    };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _available = false;
        if (_display != IntPtr.Zero)
        {
            try { XCloseDisplay(_display); } catch { }
            _display = IntPtr.Zero;
        }
    }

    [DllImport("libX11.so.6")]
    private static extern IntPtr XOpenDisplay(IntPtr displayName);

    [DllImport("libX11.so.6", EntryPoint = "XOpenDisplay", CharSet = CharSet.Ansi)]
    private static extern IntPtr XOpenDisplayByName(string? displayName);

    [DllImport("libX11.so.6")]
    private static extern int XCloseDisplay(IntPtr display);

    [DllImport("libX11.so.6")]
    private static extern int XFlush(IntPtr display);

    [DllImport("libX11.so.6")]
    private static extern uint XKeysymToKeycode(IntPtr display, ulong keysym);

    [DllImport("libXtst.so.6")]
    private static extern int XTestQueryExtension(IntPtr display, out int eventBase, out int errorBase, out int major, out int minor);

    [DllImport("libXtst.so.6")]
    private static extern int XTestFakeKeyEvent(IntPtr display, uint keycode, int isPress, nuint delay);

    [DllImport("libXtst.so.6")]
    private static extern int XTestFakeButtonEvent(IntPtr display, uint button, int isPress, nuint delay);

    [DllImport("libXtst.so.6")]
    private static extern int XTestFakeRelativeMotionEvent(IntPtr display, int x, int y, nuint delay);
}

public sealed class MacInputInjector : IInputInjector
{
    public string InjectorName => "macOS";
    private const uint kCGHIDEventTap = 0;
    private const uint kCGEventLeftMouseDown = 1;
    private const uint kCGEventLeftMouseUp = 2;
    private const uint kCGEventRightMouseDown = 3;
    private const uint kCGEventRightMouseUp = 4;
    private const uint kCGEventMouseMoved = 5;
    private const uint kCGMouseButtonLeft = 0;
    private const uint kCGMouseButtonRight = 1;
    private const uint kCGScrollEventUnitLine = 1;
    private const uint kCGMouseEventDeltaX = 4;
    private const uint kCGMouseEventDeltaY = 5;

    public bool IsAvailable => OperatingSystem.IsMacOS();

    public void KeyDown(VirtualKey key) => SendKey(key, true);

    public void KeyUp(VirtualKey key) => SendKey(key, false);

    public void MouseMoveRelative(int dx, int dy)
    {
        if (!IsAvailable || (dx == 0 && dy == 0)) return;
        try
        {
            CGPoint currentPos = GetCurrentMouseLocation();
            var nextPos = new CGPoint { X = currentPos.X + dx, Y = currentPos.Y + dy };
            IntPtr evt = CGEventCreateMouseEvent(IntPtr.Zero, kCGEventMouseMoved, nextPos, kCGMouseButtonLeft);
            if (evt == IntPtr.Zero) return;
            try
            {
                CGEventSetIntegerValueField(evt, kCGMouseEventDeltaX, dx);
                CGEventSetIntegerValueField(evt, kCGMouseEventDeltaY, dy);
                CGEventPost(kCGHIDEventTap, evt);
            }
            finally
            {
                CFRelease(evt);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Gamepad][MacInput] MouseMoveRelative failed: {ex.Message}");
        }
    }

    public void MouseDown(MouseButton button) => SendMouseButton(button, true);

    public void MouseUp(MouseButton button) => SendMouseButton(button, false);

    public void MouseWheel(int delta)
    {
        if (!IsAvailable || delta == 0) return;
        try
        {
            IntPtr evt = CGEventCreateScrollWheelEvent(IntPtr.Zero, kCGScrollEventUnitLine, 1, delta);
            if (evt == IntPtr.Zero) return;
            try
            {
                CGEventPost(kCGHIDEventTap, evt);
            }
            finally
            {
                CFRelease(evt);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Gamepad][MacInput] MouseWheel failed: {ex.Message}");
        }
    }

    private void SendKey(VirtualKey key, bool isDown)
    {
        if (!IsAvailable) return;
        try
        {
            ushort keyCode = ToMacKeyCode(key);
            IntPtr evt = CGEventCreateKeyboardEvent(IntPtr.Zero, keyCode, isDown);
            if (evt == IntPtr.Zero) return;
            try
            {
                CGEventPost(kCGHIDEventTap, evt);
            }
            finally
            {
                CFRelease(evt);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Gamepad][MacInput] SendKey failed: {ex.Message}");
        }
    }

    private void SendMouseButton(MouseButton button, bool isDown)
    {
        if (!IsAvailable) return;
        try
        {
            uint eventType = button == MouseButton.Left
                ? (isDown ? kCGEventLeftMouseDown : kCGEventLeftMouseUp)
                : (isDown ? kCGEventRightMouseDown : kCGEventRightMouseUp);
            uint cgBtn = button == MouseButton.Left ? kCGMouseButtonLeft : kCGMouseButtonRight;
            CGPoint pos = GetCurrentMouseLocation();
            IntPtr evt = CGEventCreateMouseEvent(IntPtr.Zero, eventType, pos, cgBtn);
            if (evt == IntPtr.Zero) return;
            try
            {
                CGEventPost(kCGHIDEventTap, evt);
            }
            finally
            {
                CFRelease(evt);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Gamepad][MacInput] SendMouseButton failed: {ex.Message}");
        }
    }

    private static CGPoint GetCurrentMouseLocation()
    {
        IntPtr evt = CGEventCreate(IntPtr.Zero);
        if (evt == IntPtr.Zero) return default;
        try
        {
            return CGEventGetLocation(evt);
        }
        finally
        {
            CFRelease(evt);
        }
    }

    private static ushort ToMacKeyCode(VirtualKey key) => key switch
    {
        VirtualKey.W => 13,
        VirtualKey.A => 0,
        VirtualKey.S => 1,
        VirtualKey.D => 2,
        VirtualKey.Space => 49,
        VirtualKey.LeftShift => 56,
        VirtualKey.E => 14,
        VirtualKey.Q => 12,
        VirtualKey.Escape => 53,
        VirtualKey.Tab => 48,
        VirtualKey.F5 => 96,
        VirtualKey.Up => 126,
        VirtualKey.Down => 125,
        VirtualKey.Left => 123,
        VirtualKey.Right => 124,
        _ => 0
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct CGPoint
    {
        public double X;
        public double Y;
    }

    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static extern IntPtr CGEventCreate(IntPtr source);

    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static extern CGPoint CGEventGetLocation(IntPtr evt);

    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static extern IntPtr CGEventCreateKeyboardEvent(IntPtr source, ushort virtualKey, [MarshalAs(UnmanagedType.I1)] bool keyDown);

    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static extern IntPtr CGEventCreateMouseEvent(IntPtr source, uint mouseType, CGPoint mouseCursorPosition, uint mouseButton);

    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static extern IntPtr CGEventCreateScrollWheelEvent(IntPtr source, uint units, uint wheelCount, int wheel1);

    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static extern void CGEventSetIntegerValueField(IntPtr evt, uint field, long value);

    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static extern void CGEventPost(uint tap, IntPtr evt);

    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static extern void CFRelease(IntPtr cf);
}
