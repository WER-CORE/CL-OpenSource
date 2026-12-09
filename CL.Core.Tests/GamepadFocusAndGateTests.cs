using System;
using CL_CLegendary_Launcher_.Avalonia.Input.Gamepad;
using Xunit;

namespace CL.Core.Tests;

public class GamepadFocusAndGateTests
{
    [Fact]
    public void FocusScopeStack_NestedScopes_RestoresTargetOnlyWhenTopScopePops()
    {
        var stack = new FocusScopeStack<object, object>();
        var overlayA = new object();
        var overlayB = new object();
        var triggerBtn = new object();
        var innerBtn = new object();

        bool backACalled = false;
        bool backBCalled = false;

        stack.Push(overlayA, triggerBtn, () => backACalled = true);
        Assert.Equal(1, stack.Depth);
        Assert.Same(overlayA, stack.CurrentScopeRoot);

        stack.Push(overlayB, innerBtn, () => backBCalled = true);
        Assert.Equal(2, stack.Depth);
        Assert.Same(overlayB, stack.CurrentScopeRoot);

        Assert.True(stack.TryHandleBack());
        Assert.False(backACalled);
        Assert.True(backBCalled);

        Assert.True(stack.Pop(overlayA, out object? returnFromA, out bool wasTopA));
        Assert.False(wasTopA);
        Assert.Null(returnFromA);
        Assert.Same(overlayB, stack.CurrentScopeRoot);

        Assert.True(stack.Pop(overlayB, out object? returnFromB, out bool wasTopB));
        Assert.True(wasTopB);
        Assert.Same(innerBtn, returnFromB);
        Assert.Equal(0, stack.Depth);
        Assert.Null(stack.CurrentScopeRoot);
    }

    [Fact]
    public void GamepadInputGate_SuppressesWhenUnfocusedOrGameRunning_AndLatchesHeldButtonsOnResume()
    {
        var gate = new GamepadInputGate();
        var repeatState = new GamepadRepeatState();
        Span<UiNavAction> actions = stackalloc UiNavAction[4];

        Assert.True(gate.Evaluate(isWindowActive: true, isWindowMinimized: false, isGameRunning: false, repeatState));

        var southHeld = new GamepadSnapshot(true, 1, GamepadButtonMask.South, 0f, 0f, GamepadGlyphStyle.Xbox);
        Assert.Equal(1, repeatState.Update(southHeld, 16, actions));
        Assert.Equal(UiNavAction.Confirm, actions[0]);

        Assert.False(gate.Evaluate(isWindowActive: true, isWindowMinimized: false, isGameRunning: true, repeatState));
        Assert.True(gate.IsSuppressed);

        Assert.False(gate.Evaluate(isWindowActive: false, isWindowMinimized: false, isGameRunning: false, repeatState));
        Assert.True(gate.IsSuppressed);

        Assert.True(gate.Evaluate(isWindowActive: true, isWindowMinimized: false, isGameRunning: false, repeatState));
        Assert.False(gate.IsSuppressed);

        Assert.Equal(0, repeatState.Update(southHeld, 16, actions));

        Assert.Equal(0, repeatState.Update(new GamepadSnapshot(true, 1, GamepadButtonMask.None, 0f, 0f, GamepadGlyphStyle.Xbox), 16, actions));
        Assert.Equal(1, repeatState.Update(southHeld, 16, actions));
        Assert.Equal(UiNavAction.Confirm, actions[0]);
    }

    [Fact]
    public void WindowFocusStack_ClosingChildDialog_RestoresOwnerWindowAndItsLastFocusedElement()
    {
        var stack = new WindowFocusStack<object, object>();
        var mainWindow = new object();
        var editDialog = new object();
        var downloadDialog = new object();

        var homePlayBtn = new object();
        var downloadModBtn = new object();
        var searchModBtn = new object();

        stack.OnOpened(mainWindow);
        stack.OnFocused(mainWindow, homePlayBtn);

        stack.OnOpened(editDialog, owner: mainWindow);
        stack.OnFocused(editDialog, downloadModBtn);

        stack.OnOpened(downloadDialog, owner: editDialog);
        stack.OnFocused(downloadDialog, searchModBtn);

        Assert.Same(downloadDialog, stack.GetTopWindow());
        Assert.Same(editDialog, stack.GetOwner(downloadDialog));

        var (targetAfterChildClose, restoreAfterChildClose) = stack.OnClosed(downloadDialog);
        Assert.Same(editDialog, targetAfterChildClose);
        Assert.Same(downloadModBtn, restoreAfterChildClose);
        Assert.Same(editDialog, stack.GetTopWindow());

        var (targetAfterEditClose, restoreAfterEditClose) = stack.OnClosed(editDialog);
        Assert.Same(mainWindow, targetAfterEditClose);
        Assert.Same(homePlayBtn, restoreAfterEditClose);
        Assert.Same(mainWindow, stack.GetTopWindow());
    }

    [Fact]
    public void WindowFocusStack_OnActivated_BringsExistingWindowToTopWithoutLosingFocusMemory()
    {
        var stack = new WindowFocusStack<object, object>();
        var winA = new object();
        var winB = new object();
        var focusA = new object();

        stack.OnOpened(winA);
        stack.OnFocused(winA, focusA);
        stack.OnOpened(winB, owner: winA);

        stack.OnActivated(winA);
        Assert.Same(winA, stack.GetTopWindow());
        Assert.Same(focusA, stack.GetLastFocused(winA));
    }

    [Fact]
    public void GamepadNavigationHelpers_SliderStep_UsesTickSmallChangeAndRangeFallbackWithClamping()
    {
        Assert.Equal(512.0, GamepadNavigationHelpers.ComputeSliderStep(2048, 16384, 512, 512, true));
        Assert.Equal(512.0, GamepadNavigationHelpers.ComputeSliderStep(2048, 16384, 512, 0, false));
        Assert.Equal(50.0, GamepadNavigationHelpers.ComputeSliderStep(0, 1000, 0, 0, false));
        Assert.Equal(50.0, GamepadNavigationHelpers.ComputeSliderStep(0, 1000, 1, 0, false));
        Assert.Equal(0.0, GamepadNavigationHelpers.ComputeSliderStep(100, 100, 10, 10, true));

        Assert.Equal(4608.0, GamepadNavigationHelpers.StepSliderValue(4096, 2048, 16384, 512, 512, true, 1));
        Assert.Equal(3584.0, GamepadNavigationHelpers.StepSliderValue(4096, 2048, 16384, 512, 512, true, -1));
        Assert.Equal(16384.0, GamepadNavigationHelpers.StepSliderValue(16384, 2048, 16384, 512, 512, true, 1));
        Assert.Equal(2048.0, GamepadNavigationHelpers.StepSliderValue(2048, 2048, 16384, 512, 512, true, -1));
    }

    [Fact]
    public void GamepadNavigationHelpers_ScoreDirectionalCandidate_PrefersHorizontalOverlapFromWideSearchBox()
    {
        var searchBox = new NavRect(220, 60, 480, 40);
        var addButtonInRow0 = new NavRect(650, 120, 32, 32);
        var farSideTabAtCenterX = new NavRect(420, 480, 100, 40);
        var sideButtonOutsideWidth = new NavRect(750, 120, 80, 32);

        double? scoreAdd = GamepadNavigationHelpers.ScoreDirectionalCandidate(searchBox, addButtonInRow0, NavAxisDirection.Down);
        double? scoreFar = GamepadNavigationHelpers.ScoreDirectionalCandidate(searchBox, farSideTabAtCenterX, NavAxisDirection.Down);
        double? scoreOutside = GamepadNavigationHelpers.ScoreDirectionalCandidate(searchBox, sideButtonOutsideWidth, NavAxisDirection.Down);

        Assert.NotNull(scoreAdd);
        Assert.NotNull(scoreFar);
        Assert.NotNull(scoreOutside);
        Assert.True(scoreAdd!.Value < scoreFar!.Value);
        Assert.True(scoreAdd.Value < scoreOutside!.Value);

        double? scoreUpToSearch = GamepadNavigationHelpers.ScoreDirectionalCandidate(addButtonInRow0, searchBox, NavAxisDirection.Up);
        Assert.NotNull(scoreUpToSearch);
    }

    [Fact]
    public void GamepadNavigationHelpers_ScoreDirectionalCandidate_HandlesLeftAndRightOverlap()
    {
        var slider = new NavRect(200, 150, 200, 24);
        var resetButton = new NavRect(420, 147, 30, 30);
        var unrelatedLowerButton = new NavRect(420, 250, 30, 30);

        double? rightScore = GamepadNavigationHelpers.ScoreDirectionalCandidate(slider, resetButton, NavAxisDirection.Right);
        double? lowerScore = GamepadNavigationHelpers.ScoreDirectionalCandidate(slider, unrelatedLowerButton, NavAxisDirection.Right);

        Assert.NotNull(rightScore);
        Assert.NotNull(lowerScore);
        Assert.True(rightScore!.Value < lowerScore!.Value);

        double? leftScore = GamepadNavigationHelpers.ScoreDirectionalCandidate(resetButton, slider, NavAxisDirection.Left);
        Assert.NotNull(leftScore);
    }

    [Fact]
    public void GamepadKeyboardState_SupportsLayoutsUkrainianLettersShiftAndEditing()
    {
        var kb = new GamepadKeyboardState("mc");
        Assert.Equal("mc", kb.Text);
        Assert.Equal(GamepadKeyboardLayout.English, kb.Layout);

        kb.InsertText("1");
        kb.InsertSpace();
        Assert.Equal("mc1 ", kb.Text);

        kb.Backspace();
        Assert.Equal("mc1", kb.Text);

        kb.Clear();
        Assert.Equal(string.Empty, kb.Text);
        kb.Backspace();
        Assert.Equal(string.Empty, kb.Text);

        kb.NextLayout();
        Assert.Equal(GamepadKeyboardLayout.Ukrainian, kb.Layout);
        Assert.Equal("UK", kb.LayoutDisplayName);

        var ukRows = kb.GetRows();
        Assert.Contains(ukRows[0], k => k.Value == "ї");
        Assert.Contains(ukRows[1], k => k.Value == "і");
        Assert.Contains(ukRows[1], k => k.Value == "є");
        Assert.Contains(ukRows[1], k => k.Value == "ґ");

        kb.ToggleShift();
        Assert.True(kb.IsShifted);
        var ukUpperRows = kb.GetRows();
        Assert.Contains(ukUpperRows[0], k => k.Value == "Ї");
        Assert.Contains(ukUpperRows[1], k => k.Value == "І");
        Assert.Contains(ukUpperRows[1], k => k.Value == "Є");
        Assert.Contains(ukUpperRows[1], k => k.Value == "Ґ");

        kb.NextLayout();
        Assert.Equal(GamepadKeyboardLayout.Symbols, kb.Layout);
        Assert.Equal("123", kb.LayoutDisplayName);
        Assert.False(kb.IsShifted);
        var symRows = kb.GetRows();
        Assert.Contains(symRows[0], k => k.Value == "0");
        Assert.Contains(symRows[1], k => k.Value == ":");
        Assert.Contains(symRows[1], k => k.Value == "/");

        kb.PrevLayout();
        Assert.Equal(GamepadKeyboardLayout.Ukrainian, kb.Layout);
        kb.PrevLayout();
        Assert.Equal(GamepadKeyboardLayout.English, kb.Layout);
    }

    [Fact]
    public void GamepadKeyboardState_WrapAroundNavigationAndActivateKeys()
    {
        var kb = new GamepadKeyboardState();
        var rows = kb.GetRows();

        kb.SetFocus(0, 0);
        kb.Move(NavAxisDirection.Left);
        Assert.Equal(0, kb.FocusedRow);
        Assert.Equal(rows[0].Count - 1, kb.FocusedColumn);

        kb.Move(NavAxisDirection.Right);
        Assert.Equal(0, kb.FocusedRow);
        Assert.Equal(0, kb.FocusedColumn);

        kb.Move(NavAxisDirection.Up);
        Assert.Equal(rows.Count - 1, kb.FocusedRow);

        kb.Move(NavAxisDirection.Down);
        Assert.Equal(0, kb.FocusedRow);

        kb.SetFocus(0, 0);
        Assert.True(kb.ActivateFocusedKey(out bool doneChar));
        Assert.False(doneChar);
        Assert.Equal("q", kb.Text);

        kb.SetFocus(rows.Count - 1, rows[rows.Count - 1].Count - 1);
        Assert.True(kb.ActivateFocusedKey(out bool doneSubmit));
        Assert.True(doneSubmit);
    }

    [Fact]
    public void GamepadGlyphMapper_MapsSdlTypesAndActionGlyphsForXboxPlayStationNintendo()
    {
        Assert.Equal(GamepadGlyphStyle.Xbox, GamepadGlyphMapper.MapSdlGamepadType(0));
        Assert.Equal(GamepadGlyphStyle.Xbox, GamepadGlyphMapper.MapSdlGamepadType(1));
        Assert.Equal(GamepadGlyphStyle.Xbox, GamepadGlyphMapper.MapSdlGamepadType(2));
        Assert.Equal(GamepadGlyphStyle.Xbox, GamepadGlyphMapper.MapSdlGamepadType(3));

        Assert.Equal(GamepadGlyphStyle.PlayStation, GamepadGlyphMapper.MapSdlGamepadType(4));
        Assert.Equal(GamepadGlyphStyle.PlayStation, GamepadGlyphMapper.MapSdlGamepadType(5));
        Assert.Equal(GamepadGlyphStyle.PlayStation, GamepadGlyphMapper.MapSdlGamepadType(6));

        Assert.Equal(GamepadGlyphStyle.Nintendo, GamepadGlyphMapper.MapSdlGamepadType(7));
        Assert.Equal(GamepadGlyphStyle.Nintendo, GamepadGlyphMapper.MapSdlGamepadType(8));
        Assert.Equal(GamepadGlyphStyle.Nintendo, GamepadGlyphMapper.MapSdlGamepadType(9));
        Assert.Equal(GamepadGlyphStyle.Nintendo, GamepadGlyphMapper.MapSdlGamepadType(10));

        Assert.Equal(GamepadGlyphStyle.PlayStation, GamepadGlyphMapper.MapDeviceNameFallback("DualSense Wireless Controller"));
        Assert.Equal(GamepadGlyphStyle.Nintendo, GamepadGlyphMapper.MapDeviceNameFallback("Nintendo Switch Pro Controller"));
        Assert.Equal(GamepadGlyphStyle.Xbox, GamepadGlyphMapper.MapDeviceNameFallback("Xbox Series X Controller"));

        Assert.Equal("A", GamepadGlyphMapper.GetGlyph(GamepadGlyphStyle.Xbox, UiNavAction.Confirm));
        Assert.Equal("B", GamepadGlyphMapper.GetGlyph(GamepadGlyphStyle.Xbox, UiNavAction.Back));
        Assert.Equal("X", GamepadGlyphMapper.GetGlyph(GamepadGlyphStyle.Xbox, UiNavAction.Secondary));
        Assert.Equal("Y", GamepadGlyphMapper.GetGlyph(GamepadGlyphStyle.Xbox, UiNavAction.Tertiary));
        Assert.Equal("Start", GamepadGlyphMapper.GetGlyph(GamepadGlyphStyle.Xbox, UiNavAction.Submit));
        Assert.Equal("LB/RB", GamepadGlyphMapper.GetTabPairGlyph(GamepadGlyphStyle.Xbox));

        Assert.Equal("✕", GamepadGlyphMapper.GetGlyph(GamepadGlyphStyle.PlayStation, UiNavAction.Confirm));
        Assert.Equal("○", GamepadGlyphMapper.GetGlyph(GamepadGlyphStyle.PlayStation, UiNavAction.Back));
        Assert.Equal("□", GamepadGlyphMapper.GetGlyph(GamepadGlyphStyle.PlayStation, UiNavAction.Secondary));
        Assert.Equal("△", GamepadGlyphMapper.GetGlyph(GamepadGlyphStyle.PlayStation, UiNavAction.Tertiary));
        Assert.Equal("Options", GamepadGlyphMapper.GetGlyph(GamepadGlyphStyle.PlayStation, UiNavAction.Submit));
        Assert.Equal("L1/R1", GamepadGlyphMapper.GetTabPairGlyph(GamepadGlyphStyle.PlayStation));

        Assert.Equal("B", GamepadGlyphMapper.GetGlyph(GamepadGlyphStyle.Nintendo, UiNavAction.Confirm));
        Assert.Equal("A", GamepadGlyphMapper.GetGlyph(GamepadGlyphStyle.Nintendo, UiNavAction.Back));
        Assert.Equal("Y", GamepadGlyphMapper.GetGlyph(GamepadGlyphStyle.Nintendo, UiNavAction.Secondary));
        Assert.Equal("X", GamepadGlyphMapper.GetGlyph(GamepadGlyphStyle.Nintendo, UiNavAction.Tertiary));
        Assert.Equal("+", GamepadGlyphMapper.GetGlyph(GamepadGlyphStyle.Nintendo, UiNavAction.Submit));
        Assert.Equal("L/R", GamepadGlyphMapper.GetTabPairGlyph(GamepadGlyphStyle.Nintendo));
    }

    [Fact]
    public void GamepadMappingConfig_SerializesRoundTripAndResolvesGlyphOverride()
    {
        var config = new GamepadMappingConfig
        {
            GlyphOverride = GamepadGlyphOverride.PlayStation,
            StickDeadzone = 0.30f,
            RightStickScrollSpeed = 1.5
        };

        var profile = config.GetOrCreateProfile("030000005e0400008e02000010010000", "Xbox 360 Controller");
        profile.SetBinding(UiNavAction.Confirm, new GamepadInputBinding(GamepadInputBindingKind.GamepadButton, (int)GamepadButtonMask.East));
        profile.SetBinding(UiNavAction.Back, new GamepadInputBinding(GamepadInputBindingKind.GamepadButton, (int)GamepadButtonMask.South));

        string json = config.ToJson();
        GamepadMappingConfig restored = GamepadMappingConfig.FromJson(json);

        Assert.Equal(GamepadGlyphOverride.PlayStation, restored.GlyphOverride);
        Assert.Equal(0.30f, restored.StickDeadzone);
        Assert.Equal(1.5, restored.RightStickScrollSpeed);
        Assert.Equal(GamepadGlyphStyle.PlayStation, restored.ResolveGlyphStyle(GamepadGlyphStyle.Xbox));

        restored.GlyphOverride = GamepadGlyphOverride.Auto;
        Assert.Equal(GamepadGlyphStyle.Nintendo, restored.ResolveGlyphStyle(GamepadGlyphStyle.Nintendo));
        Assert.Equal(GamepadGlyphStyle.Xbox, restored.ResolveGlyphStyle(GamepadGlyphStyle.Generic));

        GamepadProfile? loadedProfile = restored.FindProfile("030000005e0400008e02000010010000", "Other");
        Assert.NotNull(loadedProfile);
        Assert.Equal((int)GamepadButtonMask.East, loadedProfile!.Bindings[UiNavAction.Confirm].Code);

        loadedProfile.ResetToDefaults();
        Assert.Empty(loadedProfile.Bindings);
        Assert.True(restored.RemoveProfile("030000005e0400008e02000010010000"));
        Assert.Null(restored.FindProfile("030000005e0400008e02000010010000", "Xbox 360 Controller"));
    }

    [Fact]
    public void GamepadMappingEvaluator_AppliesCustomProfileForStandardAndRawGamepads()
    {
        var stdProfile = new GamepadProfile { DeviceKey = "std" };
        stdProfile.SetBinding(UiNavAction.Confirm, new GamepadInputBinding(GamepadInputBindingKind.GamepadButton, (int)GamepadButtonMask.East));
        stdProfile.SetBinding(UiNavAction.Back, new GamepadInputBinding(GamepadInputBindingKind.GamepadButton, (int)GamepadButtonMask.South));

        var stdRaw = new GamepadRawInputState(
            isRawJoystick: false,
            standardButtons: GamepadButtonMask.East,
            leftStickX: 0.1f,
            leftStickY: -0.8f,
            rightStickX: 0f,
            rightStickY: 0.5f);

        var stdMapped = GamepadMappingEvaluator.ApplyProfile(in stdRaw, stdProfile, 0.25f);
        Assert.Equal(GamepadButtonMask.South, stdMapped.Buttons);
        Assert.Equal(0f, stdMapped.LeftX);
        Assert.Equal(-0.8f, stdMapped.LeftY);

        var rawProfile = new GamepadProfile { DeviceKey = "raw-guid" };
        rawProfile.SetBinding(UiNavAction.Confirm, new GamepadInputBinding(GamepadInputBindingKind.RawButton, 5));
        rawProfile.SetBinding(UiNavAction.Up, new GamepadInputBinding(GamepadInputBindingKind.RawHat, GamepadInputBinding.PackHatCode(0, 1)));
        rawProfile.SetBinding(UiNavAction.Right, new GamepadInputBinding(GamepadInputBindingKind.RawAxisPositive, 2));

        var rawState = new GamepadRawInputState(
            isRawJoystick: true,
            standardButtons: GamepadButtonMask.None,
            leftStickX: 0f,
            leftStickY: 0f,
            rightStickX: 0f,
            rightStickY: 0f,
            rawButtons: new[] { false, false, false, false, false, true },
            rawHats: new byte[] { 1 },
            rawAxes: new[] { 0f, 0f, 0.85f });

        var rawMapped = GamepadMappingEvaluator.ApplyProfile(in rawState, rawProfile, 0.25f);
        Assert.True((rawMapped.Buttons & GamepadButtonMask.South) != 0);
        Assert.True((rawMapped.Buttons & GamepadButtonMask.DpadUp) != 0);
        Assert.True((rawMapped.Buttons & GamepadButtonMask.DpadRight) != 0);
    }

    [Fact]
    public void GamepadMappingConfig_SetBindingWithSwap_SwapsConflictingActionAndCleansDefaults()
    {
        var config = new GamepadMappingConfig();
        const string key = "xbox-series-x-guid";

        config.SetBindingWithSwap(
            key,
            UiNavAction.Confirm,
            new GamepadInputBinding(GamepadInputBindingKind.GamepadButton, (int)GamepadButtonMask.East),
            isUnknownGamepad: false,
            deviceName: "Xbox Series X Controller");

        GamepadProfile? profile = config.FindProfile(key, null);
        Assert.NotNull(profile);
        Assert.Equal((int)GamepadButtonMask.East, profile!.Bindings[UiNavAction.Confirm].Code);
        Assert.Equal((int)GamepadButtonMask.South, profile.Bindings[UiNavAction.Back].Code);

        config.SetBindingWithSwap(
            key,
            UiNavAction.Confirm,
            new GamepadInputBinding(GamepadInputBindingKind.GamepadButton, (int)GamepadButtonMask.South),
            isUnknownGamepad: false,
            deviceName: "Xbox Series X Controller");

        Assert.Empty(profile.Bindings);

        profile.SetBinding(UiNavAction.Confirm, new GamepadInputBinding(GamepadInputBindingKind.GamepadButton, (int)GamepadButtonMask.East));
        GamepadMappingConfig.NormalizeProfile(profile, isUnknownGamepad: false);
        Assert.Equal((int)GamepadButtonMask.East, profile.Bindings[UiNavAction.Confirm].Code);
        Assert.Equal((int)GamepadButtonMask.South, profile.Bindings[UiNavAction.Back].Code);
    }

    [Fact]
    public void GamepadInputModeTracker_ClearsFocusOnDisconnectOrMouse_PreservesTextBoxClick()
    {
        var tracker = new GamepadInputModeTracker(pointerMoveThreshold: 20.0);
        Assert.False(tracker.IsGamepadFocusActive);
        Assert.False(tracker.OnAllGamepadsDisconnected());

        tracker.OnGamepadAction();
        Assert.True(tracker.IsGamepadFocusActive);
        Assert.True(tracker.OnAllGamepadsDisconnected());
        Assert.False(tracker.IsGamepadFocusActive);

        tracker.OnGamepadAction();
        Assert.False(tracker.OnPointerPressed(targetIsTextBox: true));
        Assert.False(tracker.IsGamepadFocusActive);

        tracker.OnGamepadAction();
        Assert.True(tracker.OnPointerPressed(targetIsTextBox: false));
        Assert.False(tracker.IsGamepadFocusActive);

        tracker.OnGamepadAction();
        Assert.True(tracker.OnPointerWheel());
        Assert.False(tracker.IsGamepadFocusActive);

        tracker.OnGamepadAction();
        Assert.False(tracker.OnPointerMoved(100, 100));
        Assert.False(tracker.OnPointerMoved(105, 105));
        Assert.True(tracker.IsGamepadFocusActive);
        Assert.True(tracker.OnPointerMoved(130, 100));
        Assert.False(tracker.IsGamepadFocusActive);

        var defaultTracker = new GamepadInputModeTracker();
        defaultTracker.OnGamepadAction();
        Assert.False(defaultTracker.OnPointerMoved(10, 10));
        Assert.False(defaultTracker.OnPointerMoved(13, 10));
        Assert.True(defaultTracker.IsGamepadFocusActive);
        Assert.True(defaultTracker.OnPointerMoved(16, 10));
        Assert.False(defaultTracker.IsGamepadFocusActive);

        defaultTracker.OnGamepadAction();
        Assert.True(defaultTracker.IsGamepadFocusActive);
        Assert.True(defaultTracker.OnEmulationActivated());
        Assert.False(defaultTracker.IsGamepadFocusActive);
    }

    [Fact]
    public void GamepadGlyphMapper_FormatBindingGlyph_AndResolveActionGlyph_RespectStylesAndSwaps()
    {
        var southBinding = new GamepadInputBinding(GamepadInputBindingKind.GamepadButton, (int)GamepadButtonMask.South);
        var eastBinding = new GamepadInputBinding(GamepadInputBindingKind.GamepadButton, (int)GamepadButtonMask.East);
        var lbBinding = new GamepadInputBinding(GamepadInputBindingKind.GamepadButton, (int)GamepadButtonMask.LeftShoulder);
        var rbBinding = new GamepadInputBinding(GamepadInputBindingKind.GamepadButton, (int)GamepadButtonMask.RightShoulder);
        var startBinding = new GamepadInputBinding(GamepadInputBindingKind.GamepadButton, (int)GamepadButtonMask.Start);

        Assert.Equal("A", GamepadGlyphMapper.FormatBindingGlyph(southBinding, GamepadGlyphStyle.Xbox));
        Assert.Equal("B", GamepadGlyphMapper.FormatBindingGlyph(eastBinding, GamepadGlyphStyle.Xbox));
        Assert.Equal("LB", GamepadGlyphMapper.FormatBindingGlyph(lbBinding, GamepadGlyphStyle.Xbox));
        Assert.Equal("RB", GamepadGlyphMapper.FormatBindingGlyph(rbBinding, GamepadGlyphStyle.Xbox));
        Assert.Equal("Start", GamepadGlyphMapper.FormatBindingGlyph(startBinding, GamepadGlyphStyle.Xbox));

        Assert.Equal("✕", GamepadGlyphMapper.FormatBindingGlyph(southBinding, GamepadGlyphStyle.PlayStation));
        Assert.Equal("○", GamepadGlyphMapper.FormatBindingGlyph(eastBinding, GamepadGlyphStyle.PlayStation));
        Assert.Equal("L1", GamepadGlyphMapper.FormatBindingGlyph(lbBinding, GamepadGlyphStyle.PlayStation));
        Assert.Equal("R1", GamepadGlyphMapper.FormatBindingGlyph(rbBinding, GamepadGlyphStyle.PlayStation));
        Assert.Equal("Options", GamepadGlyphMapper.FormatBindingGlyph(startBinding, GamepadGlyphStyle.PlayStation));

        Assert.Equal("B", GamepadGlyphMapper.FormatBindingGlyph(southBinding, GamepadGlyphStyle.Nintendo));
        Assert.Equal("A", GamepadGlyphMapper.FormatBindingGlyph(eastBinding, GamepadGlyphStyle.Nintendo));
        Assert.Equal("L", GamepadGlyphMapper.FormatBindingGlyph(lbBinding, GamepadGlyphStyle.Nintendo));
        Assert.Equal("R", GamepadGlyphMapper.FormatBindingGlyph(rbBinding, GamepadGlyphStyle.Nintendo));
        Assert.Equal("+", GamepadGlyphMapper.FormatBindingGlyph(startBinding, GamepadGlyphStyle.Nintendo));

        Assert.Equal("Btn 6", GamepadGlyphMapper.FormatBindingGlyph(new GamepadInputBinding(GamepadInputBindingKind.RawButton, 5), GamepadGlyphStyle.Xbox));
        Assert.Equal("Hat ↑", GamepadGlyphMapper.FormatBindingGlyph(new GamepadInputBinding(GamepadInputBindingKind.RawHat, GamepadInputBinding.PackHatCode(0, 1)), GamepadGlyphStyle.Xbox));
        Assert.Equal("Axis 2+", GamepadGlyphMapper.FormatBindingGlyph(new GamepadInputBinding(GamepadInputBindingKind.RawAxisPositive, 2), GamepadGlyphStyle.Xbox));
        Assert.Equal("Axis 1-", GamepadGlyphMapper.FormatBindingGlyph(new GamepadInputBinding(GamepadInputBindingKind.RawAxisNegative, 1), GamepadGlyphStyle.Xbox));

        var config = new GamepadMappingConfig();
        config.SetBindingWithSwap("xbox-1", UiNavAction.Confirm, eastBinding, isUnknownGamepad: false);
        GamepadProfile? swappedProfile = config.FindProfile("xbox-1", null);

        Assert.Equal("B", GamepadGlyphMapper.ResolveActionGlyph(UiNavAction.Confirm, swappedProfile, false, GamepadGlyphStyle.Xbox));
        Assert.Equal("A", GamepadGlyphMapper.ResolveActionGlyph(UiNavAction.Back, swappedProfile, false, GamepadGlyphStyle.Xbox));
        Assert.Equal("○", GamepadGlyphMapper.ResolveActionGlyph(UiNavAction.Confirm, swappedProfile, false, GamepadGlyphStyle.PlayStation));
        Assert.Equal("✕", GamepadGlyphMapper.ResolveActionGlyph(UiNavAction.Back, swappedProfile, false, GamepadGlyphStyle.PlayStation));
    }
}
