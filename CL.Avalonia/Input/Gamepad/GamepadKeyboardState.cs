using System;
using System.Collections.Generic;
using System.Globalization;

namespace CL_CLegendary_Launcher_.Avalonia.Input.Gamepad;

public enum GamepadKeyboardLayout
{
    English = 0,
    Ukrainian = 1,
    Symbols = 2
}

public enum GamepadKeyKind
{
    Character,
    Shift,
    LayoutSwitch,
    Backspace,
    Space,
    Clear,
    Done
}

public readonly struct GamepadKeyDef
{
    public GamepadKeyDef(string label, string value, GamepadKeyKind kind, int columnSpan = 1)
    {
        Label = label;
        Value = value;
        Kind = kind;
        ColumnSpan = columnSpan;
    }

    public string Label { get; }
    public string Value { get; }
    public GamepadKeyKind Kind { get; }
    public int ColumnSpan { get; }
}

public sealed class GamepadKeyboardState
{
    private static readonly CultureInfo UkrainianCulture = new("uk-UA");

    private static readonly string[] EnRow0 = ["q", "w", "e", "r", "t", "y", "u", "i", "o", "p"];
    private static readonly string[] EnRow1 = ["a", "s", "d", "f", "g", "h", "j", "k", "l"];
    private static readonly string[] EnRow2 = ["z", "x", "c", "v", "b", "n", "m"];

    private static readonly string[] UkRow0 = ["й", "ц", "у", "к", "е", "н", "г", "ш", "щ", "з", "х", "ї"];
    private static readonly string[] UkRow1 = ["ф", "і", "в", "а", "п", "р", "о", "л", "д", "ж", "є", "ґ"];
    private static readonly string[] UkRow2 = ["я", "ч", "с", "м", "и", "т", "ь", "б", "ю"];

    private static readonly string[] SymRow0 = ["1", "2", "3", "4", "5", "6", "7", "8", "9", "0"];
    private static readonly string[] SymRow1 = ["-", "_", ".", ":", "/", "@", "#", "?", "!", "+"];
    private static readonly string[] SymRow2 = ["(", ")", "[", "]", "{", "}", ",", ";", "'", "\""];

    public GamepadKeyboardState(string? initialText = null, GamepadKeyboardLayout initialLayout = GamepadKeyboardLayout.English)
    {
        Text = initialText ?? string.Empty;
        Layout = initialLayout;
    }

    public string Text { get; private set; }
    public GamepadKeyboardLayout Layout { get; private set; }
    public bool IsShifted { get; private set; }
    public int FocusedRow { get; private set; }
    public int FocusedColumn { get; private set; }

    public string LayoutDisplayName => Layout switch
    {
        GamepadKeyboardLayout.English => "EN",
        GamepadKeyboardLayout.Ukrainian => "UK",
        GamepadKeyboardLayout.Symbols => "123",
        _ => "EN"
    };

    public IReadOnlyList<IReadOnlyList<GamepadKeyDef>> GetRows()
    {
        var rows = new List<IReadOnlyList<GamepadKeyDef>>(4);

        switch (Layout)
        {
            case GamepadKeyboardLayout.English:
                rows.Add(BuildLetterRow(EnRow0, CultureInfo.InvariantCulture));
                rows.Add(BuildLetterRow(EnRow1, CultureInfo.InvariantCulture));
                rows.Add(BuildRowWithShiftAndBackspace(EnRow2, CultureInfo.InvariantCulture));
                break;

            case GamepadKeyboardLayout.Ukrainian:
                rows.Add(BuildLetterRow(UkRow0, UkrainianCulture));
                rows.Add(BuildLetterRow(UkRow1, UkrainianCulture));
                rows.Add(BuildRowWithShiftAndBackspace(UkRow2, UkrainianCulture));
                break;

            case GamepadKeyboardLayout.Symbols:
                rows.Add(BuildRawRow(SymRow0));
                rows.Add(BuildRawRow(SymRow1));
                rows.Add(BuildRawRowWithBackspace(SymRow2));
                break;
        }

        rows.Add(new List<GamepadKeyDef>
        {
            new(LayoutDisplayName, string.Empty, GamepadKeyKind.LayoutSwitch, 2),
            new("Очистити", string.Empty, GamepadKeyKind.Clear, 2),
            new("Пробіл", " ", GamepadKeyKind.Space, 4),
            new("Готово", string.Empty, GamepadKeyKind.Done, 2)
        });

        return rows;
    }

    public void InsertText(string value)
    {
        if (string.IsNullOrEmpty(value)) return;
        Text += value;
    }

    public void Backspace()
    {
        if (Text.Length > 0)
        {
            Text = Text.Substring(0, Text.Length - 1);
        }
    }

    public void InsertSpace()
    {
        Text += " ";
    }

    public void Clear()
    {
        Text = string.Empty;
    }

    public void ToggleShift()
    {
        if (Layout == GamepadKeyboardLayout.Symbols) return;
        IsShifted = !IsShifted;
    }

    public void NextLayout()
    {
        Layout = Layout switch
        {
            GamepadKeyboardLayout.English => GamepadKeyboardLayout.Ukrainian,
            GamepadKeyboardLayout.Ukrainian => GamepadKeyboardLayout.Symbols,
            _ => GamepadKeyboardLayout.English
        };
        if (Layout == GamepadKeyboardLayout.Symbols)
        {
            IsShifted = false;
        }
        ClampFocus();
    }

    public void PrevLayout()
    {
        Layout = Layout switch
        {
            GamepadKeyboardLayout.English => GamepadKeyboardLayout.Symbols,
            GamepadKeyboardLayout.Symbols => GamepadKeyboardLayout.Ukrainian,
            _ => GamepadKeyboardLayout.English
        };
        if (Layout == GamepadKeyboardLayout.Symbols)
        {
            IsShifted = false;
        }
        ClampFocus();
    }

    public void SetLayout(GamepadKeyboardLayout layout)
    {
        Layout = layout;
        if (Layout == GamepadKeyboardLayout.Symbols)
        {
            IsShifted = false;
        }
        ClampFocus();
    }

    public void SetFocus(int row, int column)
    {
        var rows = GetRows();
        if (rows.Count == 0) return;
        FocusedRow = Math.Clamp(row, 0, rows.Count - 1);
        FocusedColumn = Math.Clamp(column, 0, rows[FocusedRow].Count - 1);
    }

    public void Move(NavAxisDirection direction)
    {
        var rows = GetRows();
        if (rows.Count == 0) return;

        ClampFocus(rows);

        switch (direction)
        {
            case NavAxisDirection.Left:
            {
                int count = rows[FocusedRow].Count;
                FocusedColumn = (FocusedColumn - 1 + count) % count;
                break;
            }
            case NavAxisDirection.Right:
            {
                int count = rows[FocusedRow].Count;
                FocusedColumn = (FocusedColumn + 1) % count;
                break;
            }
            case NavAxisDirection.Up:
            {
                int prevRowCount = rows[FocusedRow].Count;
                double ratio = prevRowCount > 1 ? (double)FocusedColumn / (prevRowCount - 1) : 0.0;
                FocusedRow = (FocusedRow - 1 + rows.Count) % rows.Count;
                int nextRowCount = rows[FocusedRow].Count;
                FocusedColumn = nextRowCount > 1
                    ? Math.Clamp((int)Math.Round(ratio * (nextRowCount - 1)), 0, nextRowCount - 1)
                    : 0;
                break;
            }
            case NavAxisDirection.Down:
            {
                int prevRowCount = rows[FocusedRow].Count;
                double ratio = prevRowCount > 1 ? (double)FocusedColumn / (prevRowCount - 1) : 0.0;
                FocusedRow = (FocusedRow + 1) % rows.Count;
                int nextRowCount = rows[FocusedRow].Count;
                FocusedColumn = nextRowCount > 1
                    ? Math.Clamp((int)Math.Round(ratio * (nextRowCount - 1)), 0, nextRowCount - 1)
                    : 0;
                break;
            }
        }
    }

    public bool ActivateFocusedKey(out bool shouldComplete)
    {
        shouldComplete = false;
        var rows = GetRows();
        if (rows.Count == 0) return false;
        ClampFocus(rows);

        GamepadKeyDef key = rows[FocusedRow][FocusedColumn];
        return ActivateKey(key, out shouldComplete);
    }

    public bool ActivateKey(GamepadKeyDef key, out bool shouldComplete)
    {
        shouldComplete = false;

        switch (key.Kind)
        {
            case GamepadKeyKind.Character:
                InsertText(key.Value);
                return true;
            case GamepadKeyKind.Shift:
                ToggleShift();
                return true;
            case GamepadKeyKind.LayoutSwitch:
                NextLayout();
                return true;
            case GamepadKeyKind.Backspace:
                Backspace();
                return true;
            case GamepadKeyKind.Space:
                InsertSpace();
                return true;
            case GamepadKeyKind.Clear:
                Clear();
                return true;
            case GamepadKeyKind.Done:
                shouldComplete = true;
                return true;
            default:
                return false;
        }
    }

    private List<GamepadKeyDef> BuildLetterRow(string[] chars, CultureInfo culture)
    {
        var row = new List<GamepadKeyDef>(chars.Length);
        for (int i = 0; i < chars.Length; i++)
        {
            string c = IsShifted ? chars[i].ToUpper(culture) : chars[i];
            row.Add(new GamepadKeyDef(c, c, GamepadKeyKind.Character));
        }
        return row;
    }

    private List<GamepadKeyDef> BuildRowWithShiftAndBackspace(string[] chars, CultureInfo culture)
    {
        var row = new List<GamepadKeyDef>(chars.Length + 2)
        {
            new(IsShifted ? "SHIFT" : "Shift", string.Empty, GamepadKeyKind.Shift, 2)
        };
        for (int i = 0; i < chars.Length; i++)
        {
            string c = IsShifted ? chars[i].ToUpper(culture) : chars[i];
            row.Add(new GamepadKeyDef(c, c, GamepadKeyKind.Character));
        }
        row.Add(new GamepadKeyDef("⌫", string.Empty, GamepadKeyKind.Backspace, 2));
        return row;
    }

    private static List<GamepadKeyDef> BuildRawRow(string[] chars)
    {
        var row = new List<GamepadKeyDef>(chars.Length);
        for (int i = 0; i < chars.Length; i++)
        {
            row.Add(new GamepadKeyDef(chars[i], chars[i], GamepadKeyKind.Character));
        }
        return row;
    }

    private static List<GamepadKeyDef> BuildRawRowWithBackspace(string[] chars)
    {
        var row = new List<GamepadKeyDef>(chars.Length + 1);
        for (int i = 0; i < chars.Length; i++)
        {
            row.Add(new GamepadKeyDef(chars[i], chars[i], GamepadKeyKind.Character));
        }
        row.Add(new GamepadKeyDef("⌫", string.Empty, GamepadKeyKind.Backspace, 2));
        return row;
    }

    private void ClampFocus(IReadOnlyList<IReadOnlyList<GamepadKeyDef>>? rows = null)
    {
        rows ??= GetRows();
        if (rows.Count == 0)
        {
            FocusedRow = 0;
            FocusedColumn = 0;
            return;
        }
        FocusedRow = Math.Clamp(FocusedRow, 0, rows.Count - 1);
        FocusedColumn = Math.Clamp(FocusedColumn, 0, rows[FocusedRow].Count - 1);
    }
}
