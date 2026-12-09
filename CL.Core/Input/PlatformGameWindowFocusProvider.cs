using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace CL.Core.Input;

public sealed class PlatformGameWindowFocusProvider : IGameWindowFocusProvider
{
    public bool IsProcessWindowFocused(int processId)
    {
        if (processId <= 0) return false;

        try
        {
            if (OperatingSystem.IsWindows())
            {
                return IsWindowsProcessFocused(processId);
            }

            if (OperatingSystem.IsLinux())
            {
                return IsLinuxX11ProcessFocused(processId);
            }

            if (OperatingSystem.IsMacOS())
            {
                return IsMacProcessFocused(processId);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Gamepad][Focus] IsProcessWindowFocused failed: {ex.Message}");
        }

        return false;
    }

    private static bool IsWindowsProcessFocused(int processId)
    {
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return false;
        GetWindowThreadProcessId(hwnd, out uint foregroundPid);
        return foregroundPid == (uint)processId;
    }

    private static bool IsLinuxX11ProcessFocused(int processId)
    {
        string? waylandDisplay = Environment.GetEnvironmentVariable("WAYLAND_DISPLAY");
        string? x11Display = Environment.GetEnvironmentVariable("DISPLAY");
        if (!string.IsNullOrWhiteSpace(waylandDisplay) && string.IsNullOrWhiteSpace(x11Display))
        {
            return false;
        }

        IntPtr display = XOpenDisplay(IntPtr.Zero);
        if (display == IntPtr.Zero) return false;

        try
        {
            IntPtr root = XDefaultRootWindow(display);
            IntPtr activeAtom = XInternAtom(display, "_NET_ACTIVE_WINDOW", true);
            IntPtr pidAtom = XInternAtom(display, "_NET_WM_PID", true);
            if (activeAtom == IntPtr.Zero || pidAtom == IntPtr.Zero) return false;

            if (!TryReadX11PropertyIntPtr(display, root, activeAtom, out IntPtr activeWindow) || activeWindow == IntPtr.Zero)
            {
                return false;
            }

            if (!TryReadX11PropertyUInt32(display, activeWindow, pidAtom, out uint activePid))
            {
                return false;
            }

            return activePid == (uint)processId;
        }
        finally
        {
            XCloseDisplay(display);
        }
    }

    private static bool TryReadX11PropertyIntPtr(IntPtr display, IntPtr window, IntPtr atom, out IntPtr value)
    {
        value = IntPtr.Zero;
        int status = XGetWindowProperty(
            display,
            window,
            atom,
            IntPtr.Zero,
            new IntPtr(1),
            false,
            IntPtr.Zero,
            out _,
            out int actualFormat,
            out IntPtr nitems,
            out _,
            out IntPtr prop);

        if (status != 0 || prop == IntPtr.Zero) return false;

        try
        {
            if (nitems.ToInt64() < 1 || actualFormat != 32) return false;
            value = Marshal.ReadIntPtr(prop);
            return true;
        }
        finally
        {
            XFree(prop);
        }
    }

    private static bool TryReadX11PropertyUInt32(IntPtr display, IntPtr window, IntPtr atom, out uint value)
    {
        value = 0;
        int status = XGetWindowProperty(
            display,
            window,
            atom,
            IntPtr.Zero,
            new IntPtr(1),
            false,
            IntPtr.Zero,
            out _,
            out int actualFormat,
            out IntPtr nitems,
            out _,
            out IntPtr prop);

        if (status != 0 || prop == IntPtr.Zero) return false;

        try
        {
            if (nitems.ToInt64() < 1 || actualFormat != 32) return false;
            value = unchecked((uint)Marshal.ReadIntPtr(prop).ToInt64());
            return true;
        }
        finally
        {
            XFree(prop);
        }
    }

    private static bool IsMacProcessFocused(int processId)
    {
        IntPtr workspaceClass = objc_getClass("NSWorkspace");
        if (workspaceClass == IntPtr.Zero) return false;

        IntPtr sharedSel = sel_registerName("sharedWorkspace");
        IntPtr frontmostSel = sel_registerName("frontmostApplication");
        IntPtr pidSel = sel_registerName("processIdentifier");

        IntPtr workspace = objc_msgSend_IntPtr(workspaceClass, sharedSel);
        if (workspace == IntPtr.Zero) return false;

        IntPtr frontApp = objc_msgSend_IntPtr(workspace, frontmostSel);
        if (frontApp == IntPtr.Zero) return false;

        int frontPid = objc_msgSend_Int32(frontApp, pidSel);
        return frontPid == processId;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("libX11.so.6")]
    private static extern IntPtr XOpenDisplay(IntPtr displayName);

    [DllImport("libX11.so.6")]
    private static extern int XCloseDisplay(IntPtr display);

    [DllImport("libX11.so.6")]
    private static extern IntPtr XDefaultRootWindow(IntPtr display);

    [DllImport("libX11.so.6")]
    private static extern IntPtr XInternAtom(IntPtr display, string atomName, [MarshalAs(UnmanagedType.Bool)] bool onlyIfExists);

    [DllImport("libX11.so.6")]
    private static extern int XGetWindowProperty(
        IntPtr display,
        IntPtr window,
        IntPtr property,
        IntPtr longOffset,
        IntPtr longLength,
        [MarshalAs(UnmanagedType.Bool)] bool delete,
        IntPtr reqType,
        out IntPtr actualTypeReturn,
        out int actualFormatReturn,
        out IntPtr nitemsReturn,
        out IntPtr bytesAfterReturn,
        out IntPtr propReturn);

    [DllImport("libX11.so.6")]
    private static extern int XFree(IntPtr data);

    [DllImport("/usr/lib/libobjc.A.dylib")]
    private static extern IntPtr objc_getClass(string name);

    [DllImport("/usr/lib/libobjc.A.dylib")]
    private static extern IntPtr sel_registerName(string name);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern IntPtr objc_msgSend_IntPtr(IntPtr receiver, IntPtr selector);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern int objc_msgSend_Int32(IntPtr receiver, IntPtr selector);
}
