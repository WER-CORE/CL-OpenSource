using System;

namespace CL_CLegendary_Launcher_.Avalonia.Input.Gamepad;

public readonly struct NavRect
{
    public NavRect(double left, double top, double width, double height)
    {
        Left = left;
        Top = top;
        Width = width;
        Height = height;
    }

    public double Left { get; }
    public double Top { get; }
    public double Width { get; }
    public double Height { get; }
    public double Right => Left + Width;
    public double Bottom => Top + Height;
    public double CenterX => Left + Width * 0.5;
    public double CenterY => Top + Height * 0.5;
}

public enum NavAxisDirection
{
    Up,
    Down,
    Left,
    Right
}

public static class GamepadNavigationHelpers
{
    public static double ComputeSliderStep(
        double minimum,
        double maximum,
        double smallChange,
        double tickFrequency,
        bool isSnapToTickEnabled)
    {
        double range = maximum - minimum;
        if (range <= 0)
        {
            return 0;
        }

        if (isSnapToTickEnabled && tickFrequency > 0)
        {
            return tickFrequency;
        }

        if (smallChange > 0 && smallChange >= range / 200.0)
        {
            return smallChange;
        }

        return range / 20.0;
    }

    public static double StepSliderValue(
        double currentValue,
        double minimum,
        double maximum,
        double smallChange,
        double tickFrequency,
        bool isSnapToTickEnabled,
        int directionSign)
    {
        double step = ComputeSliderStep(minimum, maximum, smallChange, tickFrequency, isSnapToTickEnabled);
        if (step <= 0)
        {
            return Math.Clamp(currentValue, minimum, maximum);
        }

        double raw = currentValue + directionSign * step;
        if (isSnapToTickEnabled && tickFrequency > 0)
        {
            raw = minimum + Math.Round((raw - minimum) / tickFrequency) * tickFrequency;
        }

        return Math.Clamp(raw, minimum, maximum);
    }

    public static double? ScoreDirectionalCandidate(
        NavRect current,
        NavRect candidate,
        NavAxisDirection direction)
    {
        switch (direction)
        {
            case NavAxisDirection.Down:
            {
                if (candidate.CenterY <= current.CenterY + 4) return null;
                double primary = candidate.Top >= current.Bottom
                    ? candidate.Top - current.Bottom
                    : (candidate.CenterY - current.CenterY);
                double overlap = Math.Min(current.Right, candidate.Right) - Math.Max(current.Left, candidate.Left);
                if (overlap > 0)
                {
                    return primary + Math.Abs(candidate.CenterX - current.CenterX) * 0.05;
                }

                double edgeDist = Math.Max(candidate.Left - current.Right, current.Left - candidate.Right);
                return primary + 200.0 + edgeDist * 2.5;
            }
            case NavAxisDirection.Up:
            {
                if (candidate.CenterY >= current.CenterY - 4) return null;
                double primary = current.Top >= candidate.Bottom
                    ? current.Top - candidate.Bottom
                    : (current.CenterY - candidate.CenterY);
                double overlap = Math.Min(current.Right, candidate.Right) - Math.Max(current.Left, candidate.Left);
                if (overlap > 0)
                {
                    return primary + Math.Abs(candidate.CenterX - current.CenterX) * 0.05;
                }

                double edgeDist = Math.Max(candidate.Left - current.Right, current.Left - candidate.Right);
                return primary + 200.0 + edgeDist * 2.5;
            }
            case NavAxisDirection.Right:
            {
                if (candidate.CenterX <= current.CenterX + 4) return null;
                double primary = candidate.Left >= current.Right
                    ? candidate.Left - current.Right
                    : (candidate.CenterX - current.CenterX);
                double overlap = Math.Min(current.Bottom, candidate.Bottom) - Math.Max(current.Top, candidate.Top);
                if (overlap > 0)
                {
                    return primary + Math.Abs(candidate.CenterY - current.CenterY) * 0.05;
                }

                double edgeDist = Math.Max(candidate.Top - current.Bottom, current.Top - candidate.Bottom);
                return primary + 200.0 + edgeDist * 2.5;
            }
            case NavAxisDirection.Left:
            {
                if (candidate.CenterX >= current.CenterX - 4) return null;
                double primary = current.Left >= candidate.Right
                    ? current.Left - candidate.Right
                    : (current.CenterX - candidate.CenterX);
                double overlap = Math.Min(current.Bottom, candidate.Bottom) - Math.Max(current.Top, candidate.Top);
                if (overlap > 0)
                {
                    return primary + Math.Abs(candidate.CenterY - current.CenterY) * 0.05;
                }

                double edgeDist = Math.Max(candidate.Top - current.Bottom, current.Top - candidate.Bottom);
                return primary + 200.0 + edgeDist * 2.5;
            }
            default:
                return null;
        }
    }
}

public static class GamepadGlyphMapper
{
    public static GamepadGlyphStyle MapSdlGamepadType(int sdlGamepadType) => sdlGamepadType switch
    {
        4 or 5 or 6 => GamepadGlyphStyle.PlayStation,
        7 or 8 or 9 or 10 => GamepadGlyphStyle.Nintendo,
        _ => GamepadGlyphStyle.Xbox
    };

    public static GamepadGlyphStyle MapDeviceNameFallback(string? deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName))
        {
            return GamepadGlyphStyle.Xbox;
        }

        if (deviceName.Contains("PlayStation", StringComparison.OrdinalIgnoreCase) ||
            deviceName.Contains("DualSense", StringComparison.OrdinalIgnoreCase) ||
            deviceName.Contains("DualShock", StringComparison.OrdinalIgnoreCase))
        {
            return GamepadGlyphStyle.PlayStation;
        }

        if (deviceName.Contains("Nintendo", StringComparison.OrdinalIgnoreCase) ||
            deviceName.Contains("Switch", StringComparison.OrdinalIgnoreCase) ||
            deviceName.Contains("Joy-Con", StringComparison.OrdinalIgnoreCase))
        {
            return GamepadGlyphStyle.Nintendo;
        }

        return GamepadGlyphStyle.Xbox;
    }

    public static string GetGlyph(GamepadGlyphStyle style, UiNavAction action) => style switch
    {
        GamepadGlyphStyle.PlayStation => action switch
        {
            UiNavAction.Confirm => "✕",
            UiNavAction.Back => "○",
            UiNavAction.Secondary => "□",
            UiNavAction.Tertiary => "△",
            UiNavAction.TabPrev => "L1",
            UiNavAction.TabNext => "R1",
            UiNavAction.Submit => "Options",
            _ => string.Empty
        },
        GamepadGlyphStyle.Nintendo => action switch
        {
            UiNavAction.Confirm => "B",
            UiNavAction.Back => "A",
            UiNavAction.Secondary => "Y",
            UiNavAction.Tertiary => "X",
            UiNavAction.TabPrev => "L",
            UiNavAction.TabNext => "R",
            UiNavAction.Submit => "+",
            _ => string.Empty
        },
        _ => action switch
        {
            UiNavAction.Confirm => "A",
            UiNavAction.Back => "B",
            UiNavAction.Secondary => "X",
            UiNavAction.Tertiary => "Y",
            UiNavAction.TabPrev => "LB",
            UiNavAction.TabNext => "RB",
            UiNavAction.Submit => "Start",
            _ => string.Empty
        }
    };

    public static string GetTabPairGlyph(GamepadGlyphStyle style) => style switch
    {
        GamepadGlyphStyle.PlayStation => "L1/R1",
        GamepadGlyphStyle.Nintendo => "L/R",
        _ => "LB/RB"
    };

    public static string FormatButtonMaskGlyph(GamepadButtonMask mask, GamepadGlyphStyle style) => mask switch
    {
        GamepadButtonMask.South => GetGlyph(style, UiNavAction.Confirm),
        GamepadButtonMask.East => GetGlyph(style, UiNavAction.Back),
        GamepadButtonMask.West => GetGlyph(style, UiNavAction.Secondary),
        GamepadButtonMask.North => GetGlyph(style, UiNavAction.Tertiary),
        GamepadButtonMask.LeftShoulder => GetGlyph(style, UiNavAction.TabPrev),
        GamepadButtonMask.RightShoulder => GetGlyph(style, UiNavAction.TabNext),
        GamepadButtonMask.Start => GetGlyph(style, UiNavAction.Submit),
        GamepadButtonMask.DpadUp => "↑",
        GamepadButtonMask.DpadDown => "↓",
        GamepadButtonMask.DpadLeft => "←",
        GamepadButtonMask.DpadRight => "→",
        _ => mask.ToString()
    };

    public static string FormatBindingGlyph(GamepadInputBinding? binding, GamepadGlyphStyle style)
    {
        if (binding == null)
        {
            return string.Empty;
        }

        switch (binding.Kind)
        {
            case GamepadInputBindingKind.GamepadButton:
                return FormatButtonMaskGlyph((GamepadButtonMask)binding.Code, style);

            case GamepadInputBindingKind.RawButton:
                return $"Btn {binding.Code + 1}";

            case GamepadInputBindingKind.RawHat:
            {
                GamepadInputBinding.UnpackHatCode(binding.Code, out int hatIndex, out byte mask);
                string arrow = mask switch
                {
                    1 => "↑",
                    2 => "→",
                    4 => "↓",
                    8 => "←",
                    _ => mask.ToString()
                };
                return hatIndex == 0 ? $"Hat {arrow}" : $"Hat{hatIndex} {arrow}";
            }

            case GamepadInputBindingKind.RawAxisPositive:
                return $"Axis {binding.Code}+";

            case GamepadInputBindingKind.RawAxisNegative:
                return $"Axis {binding.Code}-";

            default:
                return binding.ToDisplayString();
        }
    }

    public static string ResolveActionGlyph(
        UiNavAction action,
        GamepadProfile? profile,
        bool isUnknownGamepad,
        GamepadGlyphStyle style)
    {
        GamepadInputBinding? effective = profile != null
            ? GamepadMappingConfig.GetEffectiveBinding(profile, action, isUnknownGamepad)
            : GamepadMappingConfig.GetDefaultBinding(action, isUnknownGamepad);

        string formatted = FormatBindingGlyph(effective, style);
        return string.IsNullOrEmpty(formatted) ? GetGlyph(style, action) : formatted;
    }
}

public sealed class GamepadInputModeTracker
{
    private readonly double _pointerMoveThreshold;
    private double? _anchorPointerX;
    private double? _anchorPointerY;

    public GamepadInputModeTracker(double pointerMoveThreshold = 4.0)
    {
        _pointerMoveThreshold = pointerMoveThreshold;
    }

    public bool IsGamepadFocusActive { get; private set; }

    public void OnGamepadAction()
    {
        IsGamepadFocusActive = true;
        _anchorPointerX = null;
        _anchorPointerY = null;
    }

    public bool OnAllGamepadsDisconnected()
    {
        bool shouldClear = IsGamepadFocusActive;
        IsGamepadFocusActive = false;
        _anchorPointerX = null;
        _anchorPointerY = null;
        return shouldClear;
    }

    public bool OnEmulationActivated()
    {
        bool shouldClear = IsGamepadFocusActive;
        IsGamepadFocusActive = false;
        _anchorPointerX = null;
        _anchorPointerY = null;
        return shouldClear;
    }

    public bool OnPointerPressed(bool targetIsTextBox)
    {
        bool wasGamepad = IsGamepadFocusActive;
        IsGamepadFocusActive = false;
        _anchorPointerX = null;
        _anchorPointerY = null;
        return wasGamepad && !targetIsTextBox;
    }

    public bool OnPointerWheel()
    {
        bool wasGamepad = IsGamepadFocusActive;
        IsGamepadFocusActive = false;
        _anchorPointerX = null;
        _anchorPointerY = null;
        return wasGamepad;
    }

    public bool OnPointerMoved(double x, double y)
    {
        if (!IsGamepadFocusActive)
        {
            return false;
        }

        if (!_anchorPointerX.HasValue || !_anchorPointerY.HasValue)
        {
            _anchorPointerX = x;
            _anchorPointerY = y;
            return false;
        }

        double dx = x - _anchorPointerX.Value;
        double dy = y - _anchorPointerY.Value;
        if (Math.Sqrt(dx * dx + dy * dy) > _pointerMoveThreshold)
        {
            IsGamepadFocusActive = false;
            _anchorPointerX = null;
            _anchorPointerY = null;
            return true;
        }

        return false;
    }
}
