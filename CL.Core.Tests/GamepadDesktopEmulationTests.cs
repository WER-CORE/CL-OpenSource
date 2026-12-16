using System;
using System.Collections.Generic;
using System.IO;
using CL.Core.Input;
using CL.Core.Models;
using CL.Core.Services;
using Xunit;

namespace CL.Core.Tests;

[Collection("ServiceLocatorAndSettings")]
public class GamepadDesktopEmulationTests
{
    private sealed class MockInputInjector : IInputInjector
    {
        public bool IsAvailable { get; set; } = true;
        public int WarmUpCalls { get; private set; }
        public List<VirtualKey> KeyDownEvents { get; } = new();
        public List<VirtualKey> KeyUpEvents { get; } = new();
        public List<(int Dx, int Dy)> MouseMoves { get; } = new();
        public List<MouseButton> MouseDownEvents { get; } = new();
        public List<MouseButton> MouseUpEvents { get; } = new();
        public List<int> WheelEvents { get; } = new();

        public void WarmUp() => WarmUpCalls++;
        public void KeyDown(VirtualKey key) => KeyDownEvents.Add(key);
        public void KeyUp(VirtualKey key) => KeyUpEvents.Add(key);
        public void MouseMoveRelative(int dx, int dy) => MouseMoves.Add((dx, dy));
        public void MouseDown(MouseButton button) => MouseDownEvents.Add(button);
        public void MouseUp(MouseButton button) => MouseUpEvents.Add(button);
        public void MouseWheel(int delta) => WheelEvents.Add(delta);
    }

    private static GamepadEmulationInput MakeInput(
        bool isConnected = true,
        float lx = 0f,
        float ly = 0f,
        float rx = 0f,
        float ry = 0f,
        float lt = 0f,
        float rt = 0f,
        bool a = false,
        bool b = false,
        bool x = false,
        bool y = false,
        bool lb = false,
        bool rb = false,
        bool start = false,
        bool back = false,
        bool r3 = false,
        bool up = false,
        bool down = false,
        bool left = false,
        bool right = false) => new(
        isConnected, lx, ly, rx, ry, lt, rt,
        a, b, x, y, lb, rb, start, back, r3,
        up, down, left, right);

    [Fact]
    public void LeftStick_MapsToWasd_WithDeadzoneAndDifferentialEdges()
    {
        var mock = new MockInputInjector();
        using var service = new GamepadDesktopEmulationService(mock)
        {
            Mode = GamepadEmulationMode.AllVersions,
            StickDeadzone = 0.25f
        };

        service.Update(MakeInput(lx: 0.20f, ly: -0.20f), 16.0, true, true, LoaderType.Vanilla, "1.21.4");
        Assert.Empty(mock.KeyDownEvents);
        Assert.Empty(mock.KeyUpEvents);

        service.Update(MakeInput(lx: -0.80f, ly: -0.60f), 16.0, true, true, LoaderType.Vanilla, "1.21.4");
        Assert.Contains(VirtualKey.W, mock.KeyDownEvents);
        Assert.Contains(VirtualKey.A, mock.KeyDownEvents);
        Assert.Equal(2, mock.KeyDownEvents.Count);

        service.Update(MakeInput(lx: -0.85f, ly: -0.70f), 16.0, true, true, LoaderType.Vanilla, "1.21.4");
        Assert.Equal(2, mock.KeyDownEvents.Count);
        Assert.Empty(mock.KeyUpEvents);

        service.Update(MakeInput(lx: 0.75f, ly: 0.50f), 16.0, true, true, LoaderType.Vanilla, "1.21.4");
        Assert.Contains(VirtualKey.W, mock.KeyUpEvents);
        Assert.Contains(VirtualKey.A, mock.KeyUpEvents);
        Assert.Contains(VirtualKey.S, mock.KeyDownEvents);
        Assert.Contains(VirtualKey.D, mock.KeyDownEvents);
    }

    [Fact]
    public void RightStick_ProducesNonLinearMouseDelta_AndRespectsInvertLookY()
    {
        var mock = new MockInputInjector();
        using var service = new GamepadDesktopEmulationService(mock)
        {
            Mode = GamepadEmulationMode.AllVersions,
            LookSensitivity = 1.5f,
            InvertLookY = false
        };

        service.Update(MakeInput(rx: 0.10f, ry: 0.10f), 16.0, true, true, LoaderType.Vanilla, "1.21.4");
        Assert.Empty(mock.MouseMoves);

        service.Update(MakeInput(rx: 0.80f, ry: 0.60f), 16.0, true, true, LoaderType.Vanilla, "1.21.4");
        Assert.Single(mock.MouseMoves);
        var (dxNormal, dyNormal) = mock.MouseMoves[0];
        Assert.True(dxNormal > 0);
        Assert.True(dyNormal > 0);

        mock.MouseMoves.Clear();
        service.InvertLookY = true;
        service.Update(MakeInput(rx: 0.80f, ry: 0.60f), 16.0, true, true, LoaderType.Vanilla, "1.21.4");
        Assert.Single(mock.MouseMoves);
        var (dxInverted, dyInverted) = mock.MouseMoves[0];
        Assert.True(dxInverted > 0);
        Assert.True(dyInverted < 0);
    }

    [Fact]
    public void RightStick_RadialDeadzoneAndTwoZoneCurve_StartsFromZeroWithoutJump()
    {
        Assert.Equal(0.0, GamepadDesktopEmulationService.EvaluateLookResponseCurve(0.0), 6);
        double justAboveZero = GamepadDesktopEmulationService.EvaluateLookResponseCurve(0.02);
        Assert.True(justAboveZero > 0.0 && justAboveZero < 0.001);

        double innerEdge = GamepadDesktopEmulationService.EvaluateLookResponseCurve(0.70);
        double justPastInnerEdge = GamepadDesktopEmulationService.EvaluateLookResponseCurve(0.701);
        Assert.True(justPastInnerEdge > innerEdge);
        Assert.True(justPastInnerEdge - innerEdge < 0.01);
        Assert.Equal(1.0, GamepadDesktopEmulationService.EvaluateLookResponseCurve(1.0), 6);
    }

    [Fact]
    public void RightStick_EmaSmoothingAndDeltaSecondsScaling_RampsSmoothlyAndResetsInDeadzone()
    {
        var mock = new MockInputInjector();
        using var service = new GamepadDesktopEmulationService(mock)
        {
            Mode = GamepadEmulationMode.AllVersions,
            LookSensitivity = 1.0f
        };

        service.UpdateWithDeltaSeconds(MakeInput(rx: 0.90f, ry: 0f), 0.008, true, true, LoaderType.Vanilla, "1.21.4");
        int firstTickDx = mock.MouseMoves.Count > 0 ? mock.MouseMoves[0].Dx : 0;

        mock.MouseMoves.Clear();
        service.UpdateWithDeltaSeconds(MakeInput(rx: 0.90f, ry: 0f), 0.008, true, true, LoaderType.Vanilla, "1.21.4");
        int secondTickDx = mock.MouseMoves.Count > 0 ? mock.MouseMoves[0].Dx : 0;

        mock.MouseMoves.Clear();
        service.UpdateWithDeltaSeconds(MakeInput(rx: 0.90f, ry: 0f), 0.008, true, true, LoaderType.Vanilla, "1.21.4");
        int thirdTickDx = mock.MouseMoves.Count > 0 ? mock.MouseMoves[0].Dx : 0;

        Assert.True(firstTickDx > 0);
        Assert.True(secondTickDx > firstTickDx);
        Assert.True(thirdTickDx >= secondTickDx);

        service.UpdateWithDeltaSeconds(MakeInput(rx: 0.05f, ry: 0f), 0.008, true, true, LoaderType.Vanilla, "1.21.4");

        mock.MouseMoves.Clear();
        service.UpdateWithDeltaSeconds(MakeInput(rx: 0.90f, ry: 0f), 0.008, true, true, LoaderType.Vanilla, "1.21.4");
        int afterResetDx = mock.MouseMoves.Count > 0 ? mock.MouseMoves[0].Dx : 0;
        Assert.Equal(firstTickDx, afterResetDx);

        var mockLargeDt = new MockInputInjector();
        using var serviceLargeDt = new GamepadDesktopEmulationService(mockLargeDt)
        {
            Mode = GamepadEmulationMode.AllVersions,
            LookSensitivity = 1.0f
        };
        serviceLargeDt.UpdateWithDeltaSeconds(MakeInput(rx: 0.90f, ry: 0f), 0.016, true, true, LoaderType.Vanilla, "1.21.4");
        int largerDtDx = mockLargeDt.MouseMoves.Count > 0 ? mockLargeDt.MouseMoves[0].Dx : 0;
        Assert.True(largerDtDx > firstTickDx);
    }

    [Fact]
    public void FocusLoss_ForceReleasesAllHeldKeysAndMouseButtons()
    {
        var mock = new MockInputInjector();
        using var service = new GamepadDesktopEmulationService(mock)
        {
            Mode = GamepadEmulationMode.VanillaAndHistorical
        };

        bool active = service.Update(
            MakeInput(ly: -0.9f, rt: 0.8f, lt: 0.9f, a: true, b: true, x: true, rb: true, lb: true, start: true, back: true, r3: true, up: true),
            16.0,
            isGameRunning: true,
            isGameWindowFocused: true,
            LoaderType.Vanilla,
            "b1.7.3");

        Assert.True(active);
        Assert.True(service.IsEmulationActive);
        Assert.Contains(VirtualKey.W, mock.KeyDownEvents);
        Assert.Contains(VirtualKey.Space, mock.KeyDownEvents);
        Assert.Contains(VirtualKey.LeftShift, mock.KeyDownEvents);
        Assert.Contains(VirtualKey.E, mock.KeyDownEvents);
        Assert.Contains(VirtualKey.Escape, mock.KeyDownEvents);
        Assert.Contains(VirtualKey.Tab, mock.KeyDownEvents);
        Assert.Contains(VirtualKey.F5, mock.KeyDownEvents);
        Assert.Contains(VirtualKey.Up, mock.KeyDownEvents);
        Assert.Contains(MouseButton.Left, mock.MouseDownEvents);
        Assert.Contains(MouseButton.Right, mock.MouseDownEvents);
        Assert.Contains(-1, mock.WheelEvents);
        Assert.Contains(1, mock.WheelEvents);

        bool stillActive = service.Update(
            MakeInput(ly: -0.9f, rt: 0.8f, lt: 0.9f, a: true, b: true, x: true, start: true, back: true, r3: true, up: true),
            16.0,
            isGameRunning: true,
            isGameWindowFocused: false,
            LoaderType.Vanilla,
            "b1.7.3");

        Assert.False(stillActive);
        Assert.False(service.IsEmulationActive);
        Assert.Contains(VirtualKey.W, mock.KeyUpEvents);
        Assert.Contains(VirtualKey.Space, mock.KeyUpEvents);
        Assert.Contains(VirtualKey.LeftShift, mock.KeyUpEvents);
        Assert.Contains(VirtualKey.E, mock.KeyUpEvents);
        Assert.Contains(VirtualKey.Escape, mock.KeyUpEvents);
        Assert.Contains(VirtualKey.Tab, mock.KeyUpEvents);
        Assert.Contains(VirtualKey.F5, mock.KeyUpEvents);
        Assert.Contains(VirtualKey.Up, mock.KeyUpEvents);
        Assert.Contains(MouseButton.Left, mock.MouseUpEvents);
        Assert.Contains(MouseButton.Right, mock.MouseUpEvents);
    }

    [Fact]
    public void ShouldEmulateForVersion_MatchesConfiguredMode()
    {
        Assert.False(GamepadDesktopEmulationService.ShouldEmulateForVersion(GamepadEmulationMode.Disabled, LoaderType.Vanilla, "1.21.4"));
        Assert.True(GamepadDesktopEmulationService.ShouldEmulateForVersion(GamepadEmulationMode.VanillaAndHistorical, LoaderType.Vanilla, "1.21.4"));
        Assert.True(GamepadDesktopEmulationService.ShouldEmulateForVersion(GamepadEmulationMode.VanillaAndHistorical, LoaderType.Babric, "b1.7.3"));
        Assert.False(GamepadDesktopEmulationService.ShouldEmulateForVersion(GamepadEmulationMode.VanillaAndHistorical, LoaderType.Fabric, "1.21.4"));
        Assert.True(GamepadDesktopEmulationService.ShouldEmulateForVersion(GamepadEmulationMode.AllVersions, LoaderType.Fabric, "1.21.4"));
    }

    [Fact]
    public void SettingsManager_PersistsAndReloadsGamepadEmulationSettings()
    {
        string prevFolder = SettingsManager.FolderPath;
        AppSettings prevSettings = SettingsManager.Default;
        string tempDir = Path.Combine(Path.GetTempPath(), $"cl-gamepad-emu-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            SettingsManager.FolderPath = tempDir;
            SettingsManager.Default = new AppSettings
            {
                GamepadEmulationMode = GamepadEmulationMode.AllVersions,
                GamepadLookSensitivity = 1.8,
                GamepadInvertLookY = true,
                HideGamepadEmulationHint = true
            };
            SettingsManager.Save();

            SettingsManager.Default = new AppSettings();
            SettingsManager.Load();

            Assert.Equal(GamepadEmulationMode.AllVersions, SettingsManager.Default.GamepadEmulationMode);
            Assert.Equal(1.8, SettingsManager.Default.GamepadLookSensitivity, 2);
            Assert.True(SettingsManager.Default.GamepadInvertLookY);
            Assert.True(SettingsManager.Default.HideGamepadEmulationHint);
        }
        finally
        {
            SettingsManager.FolderPath = prevFolder;
            SettingsManager.Default = prevSettings;
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void WarmUp_InvokesInjectorWarmUp()
    {
        var mock = new MockInputInjector();
        using var service = new GamepadDesktopEmulationService(mock);

        service.WarmUp();
        service.WarmUp();

        Assert.Equal(2, mock.WarmUpCalls);
    }

    [Fact]
    public void RightStick_AccumulatesFractionalMouseDeltas_AndResetsInDeadzone()
    {
        var mock = new MockInputInjector();
        using var service = new GamepadDesktopEmulationService(mock)
        {
            Mode = GamepadEmulationMode.AllVersions,
            LookSensitivity = 1.0f
        };

        service.Update(MakeInput(rx: 0.45f, ry: 0f), 8.0, true, true, LoaderType.Vanilla, "1.21.4");
        Assert.Empty(mock.MouseMoves);

        for (int i = 0; i < 14; i++)
        {
            service.Update(MakeInput(rx: 0.45f, ry: 0f), 8.0, true, true, LoaderType.Vanilla, "1.21.4");
        }

        Assert.NotEmpty(mock.MouseMoves);
        Assert.All(mock.MouseMoves, move => Assert.True(move.Dx >= 1 && move.Dy == 0));

        service.Update(MakeInput(rx: 0f, ry: 0f), 8.0, true, true, LoaderType.Vanilla, "1.21.4");
        mock.MouseMoves.Clear();

        service.Update(MakeInput(rx: 0.45f, ry: 0f), 8.0, true, true, LoaderType.Vanilla, "1.21.4");
        Assert.Empty(mock.MouseMoves);
    }

    [Fact]
    public void WaylandPortalInputInjector_MapsVirtualKeysToExpectedEvdevKeycodes()
    {
        Assert.Equal(17, WaylandPortalInputInjector.ToEvdevKeycode(VirtualKey.W));
        Assert.Equal(30, WaylandPortalInputInjector.ToEvdevKeycode(VirtualKey.A));
        Assert.Equal(31, WaylandPortalInputInjector.ToEvdevKeycode(VirtualKey.S));
        Assert.Equal(32, WaylandPortalInputInjector.ToEvdevKeycode(VirtualKey.D));
        Assert.Equal(57, WaylandPortalInputInjector.ToEvdevKeycode(VirtualKey.Space));
        Assert.Equal(42, WaylandPortalInputInjector.ToEvdevKeycode(VirtualKey.LeftShift));
        Assert.Equal(18, WaylandPortalInputInjector.ToEvdevKeycode(VirtualKey.E));
        Assert.Equal(16, WaylandPortalInputInjector.ToEvdevKeycode(VirtualKey.Q));
        Assert.Equal(1, WaylandPortalInputInjector.ToEvdevKeycode(VirtualKey.Escape));
        Assert.Equal(15, WaylandPortalInputInjector.ToEvdevKeycode(VirtualKey.Tab));
        Assert.Equal(63, WaylandPortalInputInjector.ToEvdevKeycode(VirtualKey.F5));
        Assert.Equal(103, WaylandPortalInputInjector.ToEvdevKeycode(VirtualKey.Up));
        Assert.Equal(108, WaylandPortalInputInjector.ToEvdevKeycode(VirtualKey.Down));
        Assert.Equal(105, WaylandPortalInputInjector.ToEvdevKeycode(VirtualKey.Left));
        Assert.Equal(106, WaylandPortalInputInjector.ToEvdevKeycode(VirtualKey.Right));
    }

    [Fact]
    public void PreviewConsoleLogger_WritesInfoWarnErrorToCustomLogFile()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cl-preview-log-{Guid.NewGuid():N}");
        string tempLogPath = Path.Combine(tempDir, "logs", "preview-latest.log");

        PreviewConsoleLogger.ResetForTesting();
        try
        {
            PreviewConsoleLogger.Initialize(forceEnable: true, logFilePathOverride: tempLogPath);
            PreviewConsoleLogger.Info("probe info line");
            PreviewConsoleLogger.Warn("probe warn line");
            PreviewConsoleLogger.Error("probe error line", new InvalidOperationException("boom"));

            Assert.Equal(tempLogPath, PreviewConsoleLogger.LogFilePath);
            PreviewConsoleLogger.ResetForTesting();

            Assert.True(File.Exists(tempLogPath));
            string content = File.ReadAllText(tempLogPath);
            Assert.Contains("XDG_SESSION_TYPE=", content);
            Assert.Contains("XDG_CURRENT_DESKTOP=", content);
            Assert.Contains("[INFO] probe info line", content);
            Assert.Contains("[WARN] probe warn line", content);
            Assert.Contains("[ERROR] probe error line", content);
            Assert.Contains("InvalidOperationException: boom", content);
        }
        finally
        {
            PreviewConsoleLogger.ResetForTesting();
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void LinuxInputHelpers_BuildUInputWheelEvents_EmitsRelWheelAndHiResBeforeSynReport()
    {
        Assert.Empty(LinuxInputHelpers.BuildUInputWheelEvents(0));

        var scrollUp = LinuxInputHelpers.BuildUInputWheelEvents(1);
        Assert.Equal(3, scrollUp.Length);
        Assert.Equal(new LinuxInputEvent(LinuxInputHelpers.EvRel, LinuxInputHelpers.RelWheel, 1), scrollUp[0]);
        Assert.Equal(new LinuxInputEvent(LinuxInputHelpers.EvRel, LinuxInputHelpers.RelWheelHiRes, 120), scrollUp[1]);
        Assert.Equal(new LinuxInputEvent(LinuxInputHelpers.EvSyn, LinuxInputHelpers.SynReport, 0), scrollUp[2]);

        var scrollDown = LinuxInputHelpers.BuildUInputWheelEvents(-1);
        Assert.Equal(3, scrollDown.Length);
        Assert.Equal(new LinuxInputEvent(LinuxInputHelpers.EvRel, LinuxInputHelpers.RelWheel, -1), scrollDown[0]);
        Assert.Equal(new LinuxInputEvent(LinuxInputHelpers.EvRel, LinuxInputHelpers.RelWheelHiRes, -120), scrollDown[1]);
        Assert.Equal(new LinuxInputEvent(LinuxInputHelpers.EvSyn, LinuxInputHelpers.SynReport, 0), scrollDown[2]);

        Assert.Equal(-1, LinuxInputHelpers.NormalizePortalDiscreteWheelStep(1));
        Assert.Equal(1, LinuxInputHelpers.NormalizePortalDiscreteWheelStep(-1));
        Assert.Equal(0, LinuxInputHelpers.NormalizePortalDiscreteWheelStep(0));
    }

    [Fact]
    public void LinuxInputHelpers_FiltersZeroMouseDeltas_AndProtectsAgainstTriggerAxisLeak()
    {
        Assert.False(LinuxInputHelpers.ShouldSendRelativeMouseMove(0, 0));
        Assert.True(LinuxInputHelpers.ShouldSendRelativeMouseMove(1, 0));
        Assert.True(LinuxInputHelpers.ShouldSendRelativeMouseMove(0, -1));
        Assert.True(LinuxInputHelpers.ShouldSendRelativeMouseMove(2, -3));

        float[] evdevBaseline = { 0f, 0f, -1f, 0f, 0f, -1f };
        var (rx, ry, lt, rt) = LinuxInputHelpers.ResolveRawJoystickRightStickAndTriggers(evdevBaseline, evdevBaseline);
        Assert.Equal(0f, rx);
        Assert.Equal(0f, ry);
        Assert.Equal(0f, lt);
        Assert.Equal(0f, rt);
    }

    [Fact]
    public void PreviewConsoleLogger_ActivatesViaClLogEnvVarAndCliFlag()
    {
        Assert.Equal("CL_LOG", PreviewConsoleLogger.ResolveActivationSource(false, false, "1", Array.Empty<string>()));
        Assert.Equal("CL_LOG", PreviewConsoleLogger.ResolveActivationSource(false, false, "true", Array.Empty<string>()));
        Assert.Equal("--log", PreviewConsoleLogger.ResolveActivationSource(false, false, null, new[] { "CL.Avalonia", "--log" }));
        Assert.Null(PreviewConsoleLogger.ResolveActivationSource(false, false, null, Array.Empty<string>()));
        Assert.Equal("Preview/Debug", PreviewConsoleLogger.ResolveActivationSource(false, true, null, Array.Empty<string>()));

        string? prevClLog = Environment.GetEnvironmentVariable("CL_LOG");
        string tempDir = Path.Combine(Path.GetTempPath(), $"cl-log-env-{Guid.NewGuid():N}");
        string tempLogPath = Path.Combine(tempDir, "preview-latest.log");

        PreviewConsoleLogger.ResetForTesting();
        try
        {
            Environment.SetEnvironmentVariable("CL_LOG", "1");
            PreviewConsoleLogger.Initialize(forceEnable: false, logFilePathOverride: tempLogPath);
            PreviewConsoleLogger.Info("cl_log probe line");
            Assert.True(PreviewConsoleLogger.IsEnabled);

            PreviewConsoleLogger.ResetForTesting();
            string content = File.ReadAllText(tempLogPath);
            Assert.Contains("Activation=", content);
            Assert.Contains("APPIMAGE=", content);
            Assert.Contains("[INFO] cl_log probe line", content);
        }
        finally
        {
            Environment.SetEnvironmentVariable("CL_LOG", prevClLog);
            PreviewConsoleLogger.ResetForTesting();
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void LinuxCompositeInputInjector_PrioritizesWaylandPortalOverX11_ForAppImageOnKdeWayland()
    {
        Assert.True(LinuxCompositeInputInjector.ShouldPreferWaylandPortal(
            isLinux: true,
            isFlatpak: false,
            xdgSessionType: "wayland",
            waylandDisplay: "wayland-0",
            flatpakId: null));

        Assert.True(LinuxCompositeInputInjector.ShouldPreferWaylandPortal(
            isLinux: true,
            isFlatpak: false,
            xdgSessionType: "wayland",
            waylandDisplay: null,
            flatpakId: null));

        string[] kdeAppImageOrder = LinuxCompositeInputInjector.ResolvePreferredInjectorOrder(
            isLinux: true,
            isFlatpak: false,
            xdgSessionType: "wayland",
            waylandDisplay: "wayland-0",
            x11Display: ":0",
            flatpakId: null);
        Assert.Equal(new[] { "WaylandPortal", "X11" }, kdeAppImageOrder);

        string[] x11OnlyOrder = LinuxCompositeInputInjector.ResolvePreferredInjectorOrder(
            isLinux: true,
            isFlatpak: false,
            xdgSessionType: "x11",
            waylandDisplay: null,
            x11Display: ":0",
            flatpakId: null);
        Assert.Equal(new[] { "X11" }, x11OnlyOrder);
    }
}
