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
}
