using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CL_CLegendary_Launcher_.Avalonia.Input.Gamepad;

public enum GamepadGlyphOverride
{
    Auto = 0,
    Xbox = 1,
    PlayStation = 2,
    Nintendo = 3
}

public enum GamepadInputBindingKind
{
    GamepadButton = 0,
    RawButton = 1,
    RawHat = 2,
    RawAxisPositive = 3,
    RawAxisNegative = 4
}

public sealed class GamepadInputBinding : IEquatable<GamepadInputBinding>
{
    public GamepadInputBindingKind Kind { get; set; }
    public int Code { get; set; }

    public GamepadInputBinding()
    {
    }

    public GamepadInputBinding(GamepadInputBindingKind kind, int code)
    {
        Kind = kind;
        Code = code;
    }

    public bool Equals(GamepadInputBinding? other)
    {
        return other is not null && Kind == other.Kind && Code == other.Code;
    }

    public override bool Equals(object? obj)
    {
        return obj is GamepadInputBinding other && Equals(other);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine((int)Kind, Code);
    }

    public static int PackHatCode(int hatIndex, byte directionMask) => (hatIndex << 8) | directionMask;

    public static void UnpackHatCode(int code, out int hatIndex, out byte directionMask)
    {
        hatIndex = code >> 8;
        directionMask = (byte)(code & 0xFF);
    }

    public string ToDisplayString() => Kind switch
    {
        GamepadInputBindingKind.GamepadButton => ((GamepadButtonMask)Code).ToString(),
        GamepadInputBindingKind.RawButton => $"Button {Code + 1}",
        GamepadInputBindingKind.RawHat => FormatHat(Code),
        GamepadInputBindingKind.RawAxisPositive => $"Axis {Code}+",
        GamepadInputBindingKind.RawAxisNegative => $"Axis {Code}-",
        _ => Code.ToString()
    };

    private static string FormatHat(int code)
    {
        UnpackHatCode(code, out int hatIndex, out byte mask);
        string dir = mask switch
        {
            1 => "Up",
            2 => "Right",
            4 => "Down",
            8 => "Left",
            _ => mask.ToString()
        };
        return $"Hat {hatIndex} {dir}";
    }
}

public sealed class GamepadProfile
{
    public string DeviceKey { get; set; } = string.Empty;
    public string DeviceName { get; set; } = string.Empty;
    public Dictionary<UiNavAction, GamepadInputBinding> Bindings { get; set; } = new();

    public void SetBinding(UiNavAction action, GamepadInputBinding binding)
    {
        Bindings[action] = binding;
    }

    public bool ClearBinding(UiNavAction action)
    {
        return Bindings.Remove(action);
    }

    public void ResetToDefaults()
    {
        Bindings.Clear();
    }
}

public readonly struct GamepadRawInputState
{
    public GamepadRawInputState(
        bool isRawJoystick,
        GamepadButtonMask standardButtons,
        float leftStickX,
        float leftStickY,
        float rightStickX,
        float rightStickY,
        bool[]? rawButtons = null,
        byte[]? rawHats = null,
        float[]? rawAxes = null,
        float leftTrigger = 0f,
        float rightTrigger = 0f)
    {
        IsRawJoystick = isRawJoystick;
        StandardButtons = standardButtons;
        LeftStickX = leftStickX;
        LeftStickY = leftStickY;
        RightStickX = rightStickX;
        RightStickY = rightStickY;
        RawButtons = rawButtons;
        RawHats = rawHats;
        RawAxes = rawAxes;
        LeftTrigger = leftTrigger;
        RightTrigger = rightTrigger;
    }

    public bool IsRawJoystick { get; }
    public GamepadButtonMask StandardButtons { get; }
    public float LeftStickX { get; }
    public float LeftStickY { get; }
    public float RightStickX { get; }
    public float RightStickY { get; }
    public float LeftTrigger { get; }
    public float RightTrigger { get; }
    public bool[]? RawButtons { get; }
    public byte[]? RawHats { get; }
    public float[]? RawAxes { get; }
}

public sealed class GamepadMappingConfig
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly UiNavAction[] AllRemappableActions =
    [
        UiNavAction.Confirm,
        UiNavAction.Back,
        UiNavAction.Secondary,
        UiNavAction.Tertiary,
        UiNavAction.TabPrev,
        UiNavAction.TabNext,
        UiNavAction.Submit,
        UiNavAction.Up,
        UiNavAction.Down,
        UiNavAction.Left,
        UiNavAction.Right
    ];

    public GamepadGlyphOverride GlyphOverride { get; set; } = GamepadGlyphOverride.Auto;
    public float StickDeadzone { get; set; } = 0.25f;
    public double RightStickScrollSpeed { get; set; } = 1.0;
    public Dictionary<string, GamepadProfile> Profiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public void Normalize()
    {
        StickDeadzone = Math.Clamp(StickDeadzone, 0.05f, 0.8f);
        RightStickScrollSpeed = Math.Clamp(RightStickScrollSpeed, 0.5, 2.0);
        Profiles ??= new Dictionary<string, GamepadProfile>(StringComparer.OrdinalIgnoreCase);

        foreach (GamepadProfile profile in Profiles.Values)
        {
            NormalizeProfile(profile);
        }
    }

    public static GamepadInputBinding? GetDefaultBinding(UiNavAction action, bool isUnknownGamepad)
    {
        if (!isUnknownGamepad)
        {
            GamepadButtonMask mask = GamepadMappingEvaluator.ActionToButtonMask(action);
            return mask != GamepadButtonMask.None
                ? new GamepadInputBinding(GamepadInputBindingKind.GamepadButton, (int)mask)
                : null;
        }

        return action switch
        {
            UiNavAction.Up => new GamepadInputBinding(GamepadInputBindingKind.RawHat, GamepadInputBinding.PackHatCode(0, 1)),
            UiNavAction.Right => new GamepadInputBinding(GamepadInputBindingKind.RawHat, GamepadInputBinding.PackHatCode(0, 2)),
            UiNavAction.Down => new GamepadInputBinding(GamepadInputBindingKind.RawHat, GamepadInputBinding.PackHatCode(0, 4)),
            UiNavAction.Left => new GamepadInputBinding(GamepadInputBindingKind.RawHat, GamepadInputBinding.PackHatCode(0, 8)),
            UiNavAction.Confirm => new GamepadInputBinding(GamepadInputBindingKind.RawButton, 0),
            UiNavAction.Back => new GamepadInputBinding(GamepadInputBindingKind.RawButton, 1),
            UiNavAction.Secondary => new GamepadInputBinding(GamepadInputBindingKind.RawButton, 2),
            UiNavAction.Tertiary => new GamepadInputBinding(GamepadInputBindingKind.RawButton, 3),
            UiNavAction.TabPrev => new GamepadInputBinding(GamepadInputBindingKind.RawButton, 4),
            UiNavAction.TabNext => new GamepadInputBinding(GamepadInputBindingKind.RawButton, 5),
            UiNavAction.Submit => new GamepadInputBinding(GamepadInputBindingKind.RawButton, 7),
            _ => null
        };
    }

    public static GamepadInputBinding? GetEffectiveBinding(GamepadProfile profile, UiNavAction action, bool isUnknownGamepad)
    {
        if (profile.Bindings.TryGetValue(action, out GamepadInputBinding? custom))
        {
            return custom;
        }

        return GetDefaultBinding(action, isUnknownGamepad);
    }

    public void SetBindingWithSwap(
        string profileKey,
        UiNavAction targetAction,
        GamepadInputBinding newBinding,
        bool isUnknownGamepad,
        string? deviceName = null)
    {
        GamepadProfile profile = GetOrCreateProfile(profileKey, deviceName ?? profileKey);
        GamepadInputBinding? previousBinding = GetEffectiveBinding(profile, targetAction, isUnknownGamepad);

        if (previousBinding != null && previousBinding.Equals(newBinding))
        {
            CleanupDefaultEntry(profile, targetAction, isUnknownGamepad);
            return;
        }

        UiNavAction conflictingAction = UiNavAction.None;
        for (int i = 0; i < AllRemappableActions.Length; i++)
        {
            UiNavAction candidate = AllRemappableActions[i];
            if (candidate == targetAction) continue;

            GamepadInputBinding? candidateEffective = GetEffectiveBinding(profile, candidate, isUnknownGamepad);
            if (candidateEffective != null && candidateEffective.Equals(newBinding))
            {
                conflictingAction = candidate;
                break;
            }
        }

        AssignOrCleanDefault(profile, targetAction, newBinding, isUnknownGamepad);

        if (conflictingAction != UiNavAction.None)
        {
            if (previousBinding != null)
            {
                AssignOrCleanDefault(profile, conflictingAction, previousBinding, isUnknownGamepad);
            }
            else
            {
                profile.ClearBinding(conflictingAction);
            }
        }

        NormalizeProfile(profile, isUnknownGamepad);
    }

    public static void NormalizeProfile(GamepadProfile profile, bool isUnknownGamepad = false)
    {
        if (profile.Bindings == null)
        {
            profile.Bindings = new Dictionary<UiNavAction, GamepadInputBinding>();
            return;
        }

        bool inferRaw = isUnknownGamepad;
        if (!inferRaw)
        {
            foreach (GamepadInputBinding binding in profile.Bindings.Values)
            {
                if (binding.Kind != GamepadInputBindingKind.GamepadButton)
                {
                    inferRaw = true;
                    break;
                }
            }
        }

        var usedBindings = new Dictionary<GamepadInputBinding, UiNavAction>();
        var toRemove = new List<UiNavAction>();

        for (int i = 0; i < AllRemappableActions.Length; i++)
        {
            UiNavAction action = AllRemappableActions[i];
            if (!profile.Bindings.TryGetValue(action, out GamepadInputBinding? custom))
            {
                continue;
            }

            GamepadInputBinding? def = GetDefaultBinding(action, inferRaw);
            if (def != null && def.Equals(custom))
            {
                toRemove.Add(action);
                continue;
            }

            if (usedBindings.ContainsKey(custom))
            {
                toRemove.Add(action);
            }
            else
            {
                usedBindings[custom] = action;
            }
        }

        for (int i = 0; i < toRemove.Count; i++)
        {
            profile.Bindings.Remove(toRemove[i]);
        }

        for (int i = 0; i < AllRemappableActions.Length; i++)
        {
            UiNavAction action = AllRemappableActions[i];
            if (profile.Bindings.ContainsKey(action)) continue;

            GamepadInputBinding? def = GetDefaultBinding(action, inferRaw);
            if (def != null && usedBindings.TryGetValue(def, out UiNavAction ownerAction))
            {
                GamepadInputBinding? ownerDefault = GetDefaultBinding(ownerAction, inferRaw);
                if (ownerDefault != null && !usedBindings.ContainsKey(ownerDefault))
                {
                    profile.Bindings[action] = ownerDefault;
                    usedBindings[ownerDefault] = action;
                }
            }
        }
    }

    private static void AssignOrCleanDefault(
        GamepadProfile profile,
        UiNavAction action,
        GamepadInputBinding binding,
        bool isUnknownGamepad)
    {
        GamepadInputBinding? def = GetDefaultBinding(action, isUnknownGamepad);
        if (def != null && def.Equals(binding))
        {
            profile.ClearBinding(action);
        }
        else
        {
            profile.SetBinding(action, binding);
        }
    }

    private static void CleanupDefaultEntry(GamepadProfile profile, UiNavAction action, bool isUnknownGamepad)
    {
        if (profile.Bindings.TryGetValue(action, out GamepadInputBinding? existing))
        {
            GamepadInputBinding? def = GetDefaultBinding(action, isUnknownGamepad);
            if (def != null && def.Equals(existing))
            {
                profile.ClearBinding(action);
            }
        }
    }

    public GamepadProfile? FindProfile(string? guid, string? name)
    {
        if (Profiles == null) return null;

        if (!string.IsNullOrWhiteSpace(guid) && Profiles.TryGetValue(guid, out GamepadProfile? byGuid))
        {
            return byGuid;
        }

        if (!string.IsNullOrWhiteSpace(name) && Profiles.TryGetValue(name, out GamepadProfile? byName))
        {
            return byName;
        }

        return null;
    }

    public GamepadProfile GetOrCreateProfile(string deviceKey, string deviceName)
    {
        Profiles ??= new Dictionary<string, GamepadProfile>(StringComparer.OrdinalIgnoreCase);
        if (!Profiles.TryGetValue(deviceKey, out GamepadProfile? profile))
        {
            profile = new GamepadProfile
            {
                DeviceKey = deviceKey,
                DeviceName = deviceName
            };
            Profiles[deviceKey] = profile;
        }
        else if (!string.IsNullOrWhiteSpace(deviceName))
        {
            profile.DeviceName = deviceName;
        }

        return profile;
    }

    public bool RemoveProfile(string deviceKey)
    {
        return Profiles != null && Profiles.Remove(deviceKey);
    }

    public GamepadGlyphStyle ResolveGlyphStyle(GamepadGlyphStyle detectedStyle) => GlyphOverride switch
    {
        GamepadGlyphOverride.Xbox => GamepadGlyphStyle.Xbox,
        GamepadGlyphOverride.PlayStation => GamepadGlyphStyle.PlayStation,
        GamepadGlyphOverride.Nintendo => GamepadGlyphStyle.Nintendo,
        _ => detectedStyle is GamepadGlyphStyle.PlayStation or GamepadGlyphStyle.Nintendo
            ? detectedStyle
            : GamepadGlyphStyle.Xbox
    };

    public string ToJson()
    {
        Normalize();
        return JsonSerializer.Serialize(this, SerializerOptions);
    }

    public static GamepadMappingConfig FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new GamepadMappingConfig();
        }

        try
        {
            GamepadMappingConfig? parsed = JsonSerializer.Deserialize<GamepadMappingConfig>(json, SerializerOptions);
            if (parsed == null)
            {
                return new GamepadMappingConfig();
            }

            var normalizedProfiles = new Dictionary<string, GamepadProfile>(StringComparer.OrdinalIgnoreCase);
            if (parsed.Profiles != null)
            {
                foreach (var kv in parsed.Profiles)
                {
                    normalizedProfiles[kv.Key] = kv.Value;
                }
            }
            parsed.Profiles = normalizedProfiles;
            parsed.Normalize();
            return parsed;
        }
        catch
        {
            return new GamepadMappingConfig();
        }
    }

    public static GamepadMappingConfig LoadFromFile(string filePath)
    {
        try
        {
            if (File.Exists(filePath))
            {
                return FromJson(File.ReadAllText(filePath));
            }
        }
        catch
        {
        }
        return new GamepadMappingConfig();
    }

    public void SaveToFile(string filePath)
    {
        Normalize();
        string? dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }
        File.WriteAllText(filePath, ToJson());
    }
}

public static class GamepadMappingEvaluator
{
    public static (GamepadButtonMask Buttons, float LeftX, float LeftY, float RightX, float RightY) ApplyProfile(
        in GamepadRawInputState raw,
        GamepadProfile? profile,
        float stickDeadzone)
    {
        float threshold = Math.Clamp(stickDeadzone, 0.05f, 0.8f);
        float leftX = ApplyDeadzone(raw.LeftStickX, threshold);
        float leftY = ApplyDeadzone(raw.LeftStickY, threshold);
        float rightX = raw.RightStickX;
        float rightY = raw.RightStickY;

        GamepadButtonMask buttons = raw.IsRawJoystick
            ? EvaluateDefaultRawButtons(raw)
            : raw.StandardButtons;

        if (profile == null || profile.Bindings.Count == 0)
        {
            return (buttons, leftX, leftY, rightX, rightY);
        }

        foreach (var kv in profile.Bindings)
        {
            GamepadButtonMask targetBit = ActionToButtonMask(kv.Key);
            if (targetBit == GamepadButtonMask.None) continue;

            buttons &= ~targetBit;
            if (EvaluateBinding(raw, kv.Value, Math.Max(0.5f, threshold)))
            {
                buttons |= targetBit;
            }
        }

        return (buttons, leftX, leftY, rightX, rightY);
    }

    public static bool EvaluateBinding(in GamepadRawInputState raw, GamepadInputBinding binding, float axisThreshold = 0.65f)
    {
        switch (binding.Kind)
        {
            case GamepadInputBindingKind.GamepadButton:
                return ((int)raw.StandardButtons & binding.Code) != 0;

            case GamepadInputBindingKind.RawButton:
                return raw.RawButtons != null &&
                       binding.Code >= 0 &&
                       binding.Code < raw.RawButtons.Length &&
                       raw.RawButtons[binding.Code];

            case GamepadInputBindingKind.RawHat:
            {
                GamepadInputBinding.UnpackHatCode(binding.Code, out int hatIdx, out byte dirMask);
                return raw.RawHats != null &&
                       hatIdx >= 0 &&
                       hatIdx < raw.RawHats.Length &&
                       (raw.RawHats[hatIdx] & dirMask) != 0;
            }

            case GamepadInputBindingKind.RawAxisPositive:
                return raw.RawAxes != null &&
                       binding.Code >= 0 &&
                       binding.Code < raw.RawAxes.Length &&
                       raw.RawAxes[binding.Code] >= axisThreshold;

            case GamepadInputBindingKind.RawAxisNegative:
                return raw.RawAxes != null &&
                       binding.Code >= 0 &&
                       binding.Code < raw.RawAxes.Length &&
                       raw.RawAxes[binding.Code] <= -axisThreshold;

            default:
                return false;
        }
    }

    public static GamepadButtonMask ActionToButtonMask(UiNavAction action) => action switch
    {
        UiNavAction.Up => GamepadButtonMask.DpadUp,
        UiNavAction.Down => GamepadButtonMask.DpadDown,
        UiNavAction.Left => GamepadButtonMask.DpadLeft,
        UiNavAction.Right => GamepadButtonMask.DpadRight,
        UiNavAction.Confirm => GamepadButtonMask.South,
        UiNavAction.Back => GamepadButtonMask.East,
        UiNavAction.Secondary => GamepadButtonMask.West,
        UiNavAction.Tertiary => GamepadButtonMask.North,
        UiNavAction.TabPrev => GamepadButtonMask.LeftShoulder,
        UiNavAction.TabNext => GamepadButtonMask.RightShoulder,
        UiNavAction.Submit => GamepadButtonMask.Start,
        _ => GamepadButtonMask.None
    };

    private static GamepadButtonMask EvaluateDefaultRawButtons(in GamepadRawInputState raw)
    {
        GamepadButtonMask buttons = GamepadButtonMask.None;

        if (raw.RawHats is { Length: > 0 })
        {
            byte hat0 = raw.RawHats[0];
            if ((hat0 & 1) != 0) buttons |= GamepadButtonMask.DpadUp;
            if ((hat0 & 2) != 0) buttons |= GamepadButtonMask.DpadRight;
            if ((hat0 & 4) != 0) buttons |= GamepadButtonMask.DpadDown;
            if ((hat0 & 8) != 0) buttons |= GamepadButtonMask.DpadLeft;
        }

        if (raw.RawButtons != null)
        {
            if (raw.RawButtons.Length > 0 && raw.RawButtons[0]) buttons |= GamepadButtonMask.South;
            if (raw.RawButtons.Length > 1 && raw.RawButtons[1]) buttons |= GamepadButtonMask.East;
            if (raw.RawButtons.Length > 2 && raw.RawButtons[2]) buttons |= GamepadButtonMask.West;
            if (raw.RawButtons.Length > 3 && raw.RawButtons[3]) buttons |= GamepadButtonMask.North;
            if (raw.RawButtons.Length > 4 && raw.RawButtons[4]) buttons |= GamepadButtonMask.LeftShoulder;
            if (raw.RawButtons.Length > 5 && raw.RawButtons[5]) buttons |= GamepadButtonMask.RightShoulder;
            if (raw.RawButtons.Length > 7 && raw.RawButtons[7]) buttons |= GamepadButtonMask.Start;
            else if (raw.RawButtons.Length > 9 && raw.RawButtons[9]) buttons |= GamepadButtonMask.Start;
        }

        return buttons;
    }

    private static float ApplyDeadzone(float value, float deadzone)
    {
        return Math.Abs(value) < deadzone ? 0f : value;
    }
}
