using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CL.Core.Input;
using CL_CLegendary_Launcher_.Avalonia.Input.Gamepad;
using CL_CLegendary_Launcher_.Avalonia.Services;
using CL_CLegendary_Launcher_.Avalonia.ViewModels.Dialogs;

namespace CL_CLegendary_Launcher_.Avalonia.Views.Dialogs;

public partial class ColorPickerDialog : Window, IGamepadActionInterceptor
{
    private const int ColorViewTabCount = 3;
    private const int DefaultPaletteColumns = 6;
    private const double SpectrumHueStep = 12.0;
    private const double SpectrumSaturationStep = 0.08;

    private Color _selectedColor;
    public Color SelectedColor => DataContext is ColorPickerDialogViewModel vm ? vm.SelectedColor : _selectedColor;
    public bool DialogResult { get; private set; }

    public ColorPickerDialog()
    {
        InitializeComponent();
        this.EnableAutoMemoryCleanup();
        InitializeDialogHandlers();
    }

    public ColorPickerDialog(Color initialColor)
    {
        _selectedColor = initialColor;
        InitializeComponent();
        this.EnableAutoMemoryCleanup();
        InitializeDialogHandlers();

        var vm = new ColorPickerDialogViewModel(initialColor);
        vm.CloseAction = (result) =>
        {
            if (result)
            {
                _selectedColor = vm.SelectedColor;
            }
            DialogResult = result;
            this.Close(result);
        };
        DataContext = vm;
    }

    private void InitializeDialogHandlers()
    {
        Opened += OnDialogOpened;
        KeyDown += OnDialogKeyDown;
    }

    private void OnDialogOpened(object? sender, EventArgs e)
    {
        FocusActiveColorViewControl();
    }

    private void OnDialogKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CancelAndClose();
        }
    }

    private void CancelAndClose()
    {
        DialogResult = false;
        Close(false);
    }

    private void FocusControl(IInputElement? target)
    {
        if (target == null) return;
        TopLevel.GetTopLevel(this)?.FocusManager?.Focus(target, NavigationMethod.Directional, KeyModifiers.None);
    }

    private void EnsureSpectrumFocusable()
    {
        if (PickerColorView == null) return;
        foreach (ColorSpectrum spectrum in PickerColorView.GetVisualDescendants().OfType<ColorSpectrum>())
        {
            spectrum.Focusable = true;
        }
    }

    private ColorSpectrum? FindVisibleSpectrum()
    {
        if (PickerColorView == null) return null;
        ColorSpectrum? spectrum = PickerColorView.GetVisualDescendants()
            .OfType<ColorSpectrum>()
            .FirstOrDefault(s => s.IsVisible && s.IsEffectivelyEnabled);
        if (spectrum != null)
        {
            spectrum.Focusable = true;
        }
        return spectrum;
    }

    private ColorSlider? FindVisibleVerticalSlider()
    {
        if (PickerColorView == null) return null;
        return PickerColorView.GetVisualDescendants()
            .OfType<ColorSlider>()
            .FirstOrDefault(s =>
                s.IsVisible &&
                s.IsEffectivelyEnabled &&
                s.Orientation == Orientation.Vertical);
    }

    private ListBox? FindVisiblePaletteListBox()
    {
        if (PickerColorView == null) return null;
        return PickerColorView.GetVisualDescendants()
            .OfType<ListBox>()
            .FirstOrDefault(lb => lb.IsVisible && lb.IsEffectivelyEnabled && lb.ItemCount > 0);
    }

    private bool FocusPaletteItem(ListBox paletteListBox, int targetIndex)
    {
        if (paletteListBox.ItemCount <= 0) return false;
        int clampedIndex = Math.Clamp(targetIndex, 0, paletteListBox.ItemCount - 1);
        paletteListBox.SelectedIndex = clampedIndex;
        paletteListBox.ScrollIntoView(clampedIndex);
        paletteListBox.UpdateLayout();

        if (paletteListBox.ContainerFromIndex(clampedIndex) is ListBoxItem item)
        {
            item.Focusable = true;
            FocusControl(item);
            return true;
        }

        FocusControl(paletteListBox);
        return true;
    }

    private void FocusTabItem(int tabIndex)
    {
        if (PickerColorView == null) return;
        Dispatcher.UIThread.Post(() =>
        {
            var tabs = PickerColorView.GetVisualDescendants()
                .OfType<TabItem>()
                .Where(t => t.IsVisible && t.IsEffectivelyEnabled)
                .ToList();

            if (tabs.Count == 0) return;
            int idx = Math.Clamp(tabIndex, 0, tabs.Count - 1);
            FocusControl(tabs[idx]);
        }, DispatcherPriority.Loaded);
    }

    private int ResolvePaletteColumns(ListBox paletteListBox)
    {
        if (PickerColorView != null && PickerColorView.PaletteColumnCount > 0)
        {
            return PickerColorView.PaletteColumnCount;
        }

        UniformGrid? grid = paletteListBox.GetVisualDescendants().OfType<UniformGrid>().FirstOrDefault();
        if (grid is { Columns: > 0 })
        {
            return grid.Columns;
        }

        return DefaultPaletteColumns;
    }

    private void FocusActiveColorViewControl()
    {
        Dispatcher.UIThread.Post(() =>
        {
            EnsureSpectrumFocusable();

            if (PickerColorView != null)
            {
                int tabIndex = PickerColorView.SelectedIndex;

                if (tabIndex == 0)
                {
                    ColorSpectrum? spectrum = FindVisibleSpectrum();
                    if (spectrum != null)
                    {
                        FocusControl(spectrum);
                        return;
                    }

                    ColorSlider? slider = FindVisibleVerticalSlider();
                    if (slider != null)
                    {
                        FocusControl(slider);
                        return;
                    }
                }
                else if (tabIndex == 1)
                {
                    ListBox? paletteListBox = FindVisiblePaletteListBox();
                    if (paletteListBox != null)
                    {
                        int targetIdx = paletteListBox.SelectedIndex >= 0 ? paletteListBox.SelectedIndex : 0;
                        if (FocusPaletteItem(paletteListBox, targetIdx))
                        {
                            return;
                        }
                    }
                }
                else
                {
                    Control? componentTarget = PickerColorView.GetVisualDescendants()
                        .OfType<Control>()
                        .FirstOrDefault(c =>
                            c.IsVisible &&
                            c.IsEffectivelyEnabled &&
                            c.Focusable &&
                            (c is ColorSlider or RadioButton or TextBox));

                    if (componentTarget != null)
                    {
                        FocusControl(componentTarget);
                        return;
                    }
                }
            }

            FocusControl(ApplyButton);
        }, DispatcherPriority.Loaded);
    }

    public bool HandleGamepadAction(UiNavAction action)
    {
        if (action == UiNavAction.Back)
        {
            CancelAndClose();
            return true;
        }

        if (action is UiNavAction.TabPrev or UiNavAction.TabNext)
        {
            if (PickerColorView != null)
            {
                int delta = action == UiNavAction.TabNext ? 1 : -1;
                PickerColorView.SelectedIndex = ColorPickerStepHelper.CycleTabIndex(
                    PickerColorView.SelectedIndex,
                    ColorViewTabCount,
                    delta);
                FocusActiveColorViewControl();
            }
            return true;
        }

        IInputElement? focusedElement = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        Visual? focusedVisual = focusedElement as Visual;

        TabItem? focusedTabItem = focusedVisual?.FindAncestorOfType<TabItem>(includeSelf: true);
        if (focusedTabItem != null && PickerColorView != null)
        {
            if (action is UiNavAction.Left or UiNavAction.Right)
            {
                int delta = action == UiNavAction.Right ? 1 : -1;
                int nextTab = ColorPickerStepHelper.CycleTabIndex(PickerColorView.SelectedIndex, ColorViewTabCount, delta);
                PickerColorView.SelectedIndex = nextTab;
                FocusTabItem(nextTab);
                return true;
            }

            if (action is UiNavAction.Down or UiNavAction.Confirm)
            {
                FocusActiveColorViewControl();
                return true;
            }

            if (action == UiNavAction.Up)
            {
                return true;
            }
        }

        if (action == UiNavAction.Up &&
            (ReferenceEquals(focusedElement, CancelButton) || ReferenceEquals(focusedElement, ApplyButton)) &&
            PickerColorView != null)
        {
            if (PickerColorView.SelectedIndex == 0)
            {
                if (ReferenceEquals(focusedElement, CancelButton))
                {
                    ColorSlider? verticalSlider = FindVisibleVerticalSlider();
                    if (verticalSlider != null)
                    {
                        FocusControl(verticalSlider);
                        return true;
                    }
                }

                ColorSpectrum? spectrum = FindVisibleSpectrum();
                if (spectrum != null)
                {
                    FocusControl(spectrum);
                    return true;
                }
            }
            else if (PickerColorView.SelectedIndex == 1)
            {
                ListBox? paletteListBox = FindVisiblePaletteListBox();
                if (paletteListBox != null)
                {
                    int targetIdx = paletteListBox.SelectedIndex >= 0 ? paletteListBox.SelectedIndex : 0;
                    if (FocusPaletteItem(paletteListBox, targetIdx))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        ListBox? paletteList = FindVisiblePaletteListBox();
        bool inPaletteList = paletteList != null &&
            (ReferenceEquals(focusedElement, paletteList) ||
             focusedVisual?.FindAncestorOfType<ListBox>(includeSelf: true) == paletteList);
        if (inPaletteList && paletteList != null)
        {
            int currentIndex = paletteList.SelectedIndex >= 0 ? paletteList.SelectedIndex : 0;
            if (focusedVisual?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is ListBoxItem currentContainer)
            {
                int containerIdx = paletteList.IndexFromContainer(currentContainer);
                if (containerIdx >= 0)
                {
                    currentIndex = containerIdx;
                }
            }

            if (action == UiNavAction.Confirm)
            {
                paletteList.SelectedIndex = currentIndex;
                FocusControl(ApplyButton);
                return true;
            }

            if (action is UiNavAction.Left or UiNavAction.Right or UiNavAction.Up or UiNavAction.Down)
            {
                int deltaRow = action == UiNavAction.Down ? 1 : (action == UiNavAction.Up ? -1 : 0);
                int deltaCol = action == UiNavAction.Right ? 1 : (action == UiNavAction.Left ? -1 : 0);
                int columns = ResolvePaletteColumns(paletteList);

                if (ColorPickerStepHelper.TryMoveGridIndex(currentIndex, paletteList.ItemCount, columns, deltaRow, deltaCol, out int nextIndex))
                {
                    FocusPaletteItem(paletteList, nextIndex);
                    return true;
                }

                if (action == UiNavAction.Up)
                {
                    FocusTabItem(PickerColorView?.SelectedIndex ?? 1);
                    return true;
                }

                if (action == UiNavAction.Down)
                {
                    FocusControl(ApplyButton);
                    return true;
                }

                return true;
            }
        }

        if (action == UiNavAction.Confirm)
        {
            if (focusedElement is TextBox textBox)
            {
                GamepadKeyboardDialog.OpenForTextBox(textBox);
                return true;
            }

            if (focusedVisual?.FindAncestorOfType<ColorSpectrum>(includeSelf: true) != null ||
                focusedVisual?.FindAncestorOfType<ColorSlider>(includeSelf: true) != null)
            {
                FocusControl(ApplyButton);
                return true;
            }

            return false;
        }

        if (action == UiNavAction.Secondary)
        {
            if (focusedVisual?.FindAncestorOfType<ColorSpectrum>(includeSelf: true) != null)
            {
                ColorSlider? verticalSlider = FindVisibleVerticalSlider();
                if (verticalSlider != null)
                {
                    FocusControl(verticalSlider);
                    return true;
                }
            }
            else if (focusedVisual?.FindAncestorOfType<ColorSlider>(includeSelf: true) is { Orientation: Orientation.Vertical })
            {
                ColorSpectrum? spectrum = FindVisibleSpectrum();
                if (spectrum != null)
                {
                    FocusControl(spectrum);
                    return true;
                }
            }
        }

        if (action is UiNavAction.Left or UiNavAction.Right or UiNavAction.Up or UiNavAction.Down)
        {
            ColorSlider? slider = focusedVisual?.FindAncestorOfType<ColorSlider>(includeSelf: true);
            if (slider != null)
            {
                if (slider.Orientation == Orientation.Vertical)
                {
                    double step = ColorPickerStepHelper.ComputeSliderStep(slider.Minimum, slider.Maximum);
                    if (action == UiNavAction.Up)
                    {
                        if (slider.Value < slider.Maximum - 0.0001)
                        {
                            slider.Value = ColorPickerStepHelper.StepLinear(slider.Value, slider.Minimum, slider.Maximum, step);
                            return true;
                        }
                        FocusTabItem(PickerColorView?.SelectedIndex ?? 0);
                        return true;
                    }

                    if (action == UiNavAction.Down)
                    {
                        if (slider.Value > slider.Minimum + 0.0001)
                        {
                            slider.Value = ColorPickerStepHelper.StepLinear(slider.Value, slider.Minimum, slider.Maximum, -step);
                            return true;
                        }
                        FocusControl(CancelButton);
                        return true;
                    }

                    if (action == UiNavAction.Right)
                    {
                        ColorSpectrum? spectrum = FindVisibleSpectrum();
                        if (spectrum != null)
                        {
                            FocusControl(spectrum);
                            return true;
                        }
                    }

                    return true;
                }

                if (action is UiNavAction.Left or UiNavAction.Right)
                {
                    double sign = action == UiNavAction.Right ? 1.0 : -1.0;
                    double step = ColorPickerStepHelper.ComputeSliderStep(slider.Minimum, slider.Maximum);
                    slider.Value = ColorPickerStepHelper.StepLinear(slider.Value, slider.Minimum, slider.Maximum, sign * step);
                    return true;
                }

                return false;
            }

            ColorSpectrum? spectrumControl = focusedVisual?.FindAncestorOfType<ColorSpectrum>(includeSelf: true);
            if (spectrumControl != null)
            {
                HsvColor hsv = spectrumControl.HsvColor;
                if (action is UiNavAction.Left or UiNavAction.Right)
                {
                    double sign = action == UiNavAction.Right ? 1.0 : -1.0;
                    double nextHue = ColorPickerStepHelper.StepHue(hsv.H, sign * SpectrumHueStep);
                    spectrumControl.HsvColor = new HsvColor(hsv.A, nextHue, hsv.S, hsv.V);
                    return true;
                }

                if (action == UiNavAction.Up)
                {
                    if (hsv.S < 0.99)
                    {
                        double nextSat = ColorPickerStepHelper.StepLinear(hsv.S, 0.0, 1.0, SpectrumSaturationStep);
                        spectrumControl.HsvColor = new HsvColor(hsv.A, hsv.H, nextSat, hsv.V);
                        return true;
                    }
                    FocusTabItem(PickerColorView?.SelectedIndex ?? 0);
                    return true;
                }

                if (action == UiNavAction.Down)
                {
                    if (hsv.S > 0.01)
                    {
                        double nextSat = ColorPickerStepHelper.StepLinear(hsv.S, 0.0, 1.0, -SpectrumSaturationStep);
                        spectrumControl.HsvColor = new HsvColor(hsv.A, hsv.H, nextSat, hsv.V);
                        return true;
                    }
                    FocusControl(ApplyButton);
                    return true;
                }
            }
        }

        return false;
    }

    private void Window_PointerPressed(object sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            this.BeginMoveDrag(e);
        }
    }
}
