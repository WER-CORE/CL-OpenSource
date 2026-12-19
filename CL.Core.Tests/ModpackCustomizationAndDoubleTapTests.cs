using CL.Core.Input;
using CL.Core.Models;
using Xunit;

namespace CL.Core.Tests;

public class ModpackCustomizationAndDoubleTapTests
{
    [Fact]
    public void ModpackAccentColorHelper_ClassifiesPresetsCustomAndInvalidValues()
    {
        Assert.Null(ModpackAccentColorHelper.NormalizeHex(null));
        Assert.Null(ModpackAccentColorHelper.NormalizeHex(""));
        Assert.Null(ModpackAccentColorHelper.NormalizeHex("   "));
        Assert.Null(ModpackAccentColorHelper.NormalizeHex("not-a-color"));
        Assert.Null(ModpackAccentColorHelper.NormalizeHex("#12345"));
        Assert.False(ModpackAccentColorHelper.IsPresetColor("#12345"));
        Assert.False(ModpackAccentColorHelper.IsCustomAccentColor("not-a-color"));

        Assert.Equal("#3B82F6", ModpackAccentColorHelper.NormalizeHex("#3b82f6"));
        Assert.Equal("#3B82F6", ModpackAccentColorHelper.NormalizeHex("#FF3B82F6"));
        Assert.True(ModpackAccentColorHelper.IsPresetColor("#3b82f6"));
        Assert.True(ModpackAccentColorHelper.IsPresetColor("#FF3B82F6"));
        Assert.False(ModpackAccentColorHelper.IsCustomAccentColor("#3b82f6"));

        Assert.Equal("#12AB34", ModpackAccentColorHelper.NormalizeHex("#12ab34"));
        Assert.Equal("#12AB34", ModpackAccentColorHelper.NormalizeHex("#FF12AB34"));
        Assert.False(ModpackAccentColorHelper.IsPresetColor("#12ab34"));
        Assert.True(ModpackAccentColorHelper.IsCustomAccentColor("#12ab34"));

        Assert.Equal("#8012AB34", ModpackAccentColorHelper.NormalizeHex("#8012ab34"));
        Assert.False(ModpackAccentColorHelper.IsPresetColor("#8012ab34"));
        Assert.True(ModpackAccentColorHelper.IsCustomAccentColor("#8012ab34"));
    }

    [Fact]
    public void GamepadDoubleTapTracker_DetectsFastDoubleTapAndResetsCorrectly()
    {
        var tracker = new GamepadDoubleTapTracker(450.0);

        Assert.False(tracker.RegisterTap("A", 100.0));
        Assert.True(tracker.RegisterTap("A", 350.0));
        Assert.False(tracker.RegisterTap("A", 450.0));

        Assert.False(tracker.RegisterTap("B", 500.0));
        Assert.False(tracker.RegisterTap("B", 1000.0));

        Assert.False(tracker.RegisterTap("C", 1100.0));
        tracker.Reset();
        Assert.False(tracker.RegisterTap("C", 1200.0));
    }

    [Fact]
    public void ColorPickerStepHelper_ClampsLinearWrapsHueAndCyclesTabs()
    {
        Assert.Equal(1.0, ColorPickerStepHelper.StepLinear(0.95, 0.0, 1.0, 0.10), 6);
        Assert.Equal(0.0, ColorPickerStepHelper.StepLinear(0.05, 0.0, 1.0, -0.10), 6);
        Assert.Equal(7.0, ColorPickerStepHelper.StepHue(355.0, 12.0), 6);
        Assert.Equal(353.0, ColorPickerStepHelper.StepHue(5.0, -12.0), 6);
        Assert.Equal(2, ColorPickerStepHelper.CycleTabIndex(0, 3, -1));
        Assert.Equal(0, ColorPickerStepHelper.CycleTabIndex(2, 3, 1));
        Assert.Equal(2, ColorPickerStepHelper.CycleTabIndex(1, 3, 1));
        Assert.Equal(5.0, ColorPickerStepHelper.ComputeSliderStep(0.0, 100.0), 6);
    }

    [Fact]
    public void ColorPickerStepHelper_TryMoveGridIndex_MovesWithinGridAndSignalsBoundaryEscape()
    {
        Assert.True(ColorPickerStepHelper.TryMoveGridIndex(0, 48, 6, 0, 1, out int right));
        Assert.Equal(1, right);

        Assert.True(ColorPickerStepHelper.TryMoveGridIndex(1, 48, 6, 0, -1, out int left));
        Assert.Equal(0, left);

        Assert.True(ColorPickerStepHelper.TryMoveGridIndex(2, 48, 6, 1, 0, out int down));
        Assert.Equal(8, down);

        Assert.True(ColorPickerStepHelper.TryMoveGridIndex(8, 48, 6, -1, 0, out int up));
        Assert.Equal(2, up);

        Assert.False(ColorPickerStepHelper.TryMoveGridIndex(2, 48, 6, -1, 0, out _));
        Assert.False(ColorPickerStepHelper.TryMoveGridIndex(45, 48, 6, 1, 0, out _));
        Assert.False(ColorPickerStepHelper.TryMoveGridIndex(6, 48, 6, 0, -1, out _));
        Assert.False(ColorPickerStepHelper.TryMoveGridIndex(5, 48, 6, 0, 1, out _));
    }
}
