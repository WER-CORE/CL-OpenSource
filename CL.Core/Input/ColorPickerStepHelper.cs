using System;

namespace CL.Core.Input;

public static class ColorPickerStepHelper
{
    public static double StepLinear(double current, double min, double max, double delta)
    {
        return Math.Clamp(current + delta, min, max);
    }

    public static double StepHue(double currentHue, double delta)
    {
        double wrapped = (currentHue + delta) % 360.0;
        return wrapped < 0.0 ? wrapped + 360.0 : wrapped;
    }

    public static int CycleTabIndex(int currentIndex, int tabCount, int delta)
    {
        if (tabCount <= 0)
        {
            return 0;
        }

        int wrapped = (currentIndex + delta) % tabCount;
        return wrapped < 0 ? wrapped + tabCount : wrapped;
    }

    public static double ComputeSliderStep(double min, double max, double largeFactor = 1.0)
    {
        double span = Math.Max(0.0, max - min);
        double baseStep = span > 0.0 ? span / 20.0 : 1.0;
        return baseStep * largeFactor;
    }

    public static bool TryMoveGridIndex(
        int currentIndex,
        int itemCount,
        int columns,
        int deltaRow,
        int deltaCol,
        out int nextIndex)
    {
        nextIndex = currentIndex;
        if (itemCount <= 0 || columns <= 0 || currentIndex < 0 || currentIndex >= itemCount)
        {
            return false;
        }

        int row = currentIndex / columns;
        int col = currentIndex % columns;
        int nextRow = row + deltaRow;
        int nextCol = col + deltaCol;

        if (nextRow < 0 || nextCol < 0 || nextCol >= columns)
        {
            return false;
        }

        int candidate = (nextRow * columns) + nextCol;
        if (candidate < 0 || candidate >= itemCount)
        {
            return false;
        }

        nextIndex = candidate;
        return true;
    }
}
