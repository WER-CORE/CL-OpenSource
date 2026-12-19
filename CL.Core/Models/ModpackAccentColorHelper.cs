using System;

namespace CL.Core.Models;

public static class ModpackAccentColorHelper
{
    public static readonly string[] PresetHexColors =
    {
        "#3B82F6", "#10B981", "#F59E0B", "#EF4444", "#8B5CF6", "#EC4899", "#06B6D4"
    };

    public static string? NormalizeHex(string? rawHex)
    {
        if (string.IsNullOrWhiteSpace(rawHex))
        {
            return null;
        }

        string trimmed = rawHex.Trim();
        if (!trimmed.StartsWith('#'))
        {
            return null;
        }

        if (trimmed.Length == 7)
        {
            if (!AreHexDigits(trimmed.AsSpan(1, 6)))
            {
                return null;
            }

            return trimmed.ToUpperInvariant();
        }

        if (trimmed.Length == 9)
        {
            if (!AreHexDigits(trimmed.AsSpan(1, 8)))
            {
                return null;
            }

            string upper = trimmed.ToUpperInvariant();
            if (upper.StartsWith("#FF", StringComparison.Ordinal))
            {
                return "#" + upper.Substring(3);
            }

            return upper;
        }

        return null;
    }

    public static bool IsPresetColor(string? rawHex)
    {
        string? normalized = NormalizeHex(rawHex);
        if (normalized == null)
        {
            return false;
        }

        for (int i = 0; i < PresetHexColors.Length; i++)
        {
            if (string.Equals(PresetHexColors[i], normalized, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsCustomAccentColor(string? rawHex)
    {
        string? normalized = NormalizeHex(rawHex);
        return normalized != null && !IsPresetColor(normalized);
    }

    private static bool AreHexDigits(ReadOnlySpan<char> span)
    {
        for (int i = 0; i < span.Length; i++)
        {
            char c = span[i];
            bool isDigit = c is >= '0' and <= '9';
            bool isUpper = c is >= 'A' and <= 'F';
            bool isLower = c is >= 'a' and <= 'f';
            if (!isDigit && !isUpper && !isLower)
            {
                return false;
            }
        }

        return true;
    }
}
