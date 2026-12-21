using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CL.Core.Interfaces;
using CL_CLegendary_Launcher_.Avalonia.Views.Dialogs;

namespace CL_CLegendary_Launcher_.Avalonia.Input.Gamepad;

public interface IGamepadActivatable
{
    bool ActivateFromGamepad();
}

public sealed class ControlActivator
{
    private readonly ISoundService? _soundService;

    public ControlActivator(ISoundService? soundService = null)
    {
        _soundService = soundService;
    }

    public bool TryActivate(IInputElement? focused)
    {
        if (focused == null || !focused.IsEffectivelyEnabled) return false;

        if (focused is IGamepadActivatable custom)
        {
            bool handled = custom.ActivateFromGamepad();
            if (handled) _soundService?.PlayClick();
            return handled;
        }

        if (focused is ToggleSwitch toggleSwitch)
        {
            toggleSwitch.IsChecked = !(toggleSwitch.IsChecked ?? false);
            return true;
        }

        if (focused is CheckBox checkBox)
        {
            checkBox.IsChecked = !(checkBox.IsChecked ?? false);
            return true;
        }

        if (focused is ToggleButton toggleButton)
        {
            toggleButton.IsChecked = !(toggleButton.IsChecked ?? false);
            toggleButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, toggleButton));
            if (toggleButton.Command is { } toggleCmd && toggleCmd.CanExecute(toggleButton.CommandParameter))
            {
                toggleCmd.Execute(toggleButton.CommandParameter);
            }
            return true;
        }

        if (focused is Button button)
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
            if (button.Command is { } cmd && cmd.CanExecute(button.CommandParameter))
            {
                cmd.Execute(button.CommandParameter);
            }
            if (button.Flyout is { } flyout)
            {
                flyout.ShowAt(button);
                FocusMenuFlyoutFirstItem(flyout);
                _soundService?.PlayClick();
            }
            return true;
        }

        if (focused is MenuItem menuItem)
        {
            if (menuItem.ItemCount > 0)
            {
                bool open = !menuItem.IsSubMenuOpen;
                menuItem.IsSubMenuOpen = open;
                if (open)
                {
                    FocusFirstSubMenuItem(menuItem);
                }
                _soundService?.PlayClick();
                return true;
            }

            menuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, menuItem));
            if (menuItem.Command is { } menuCmd && menuCmd.CanExecute(menuItem.CommandParameter))
            {
                menuCmd.Execute(menuItem.CommandParameter);
            }
            CloseEnclosingPopups(menuItem);
            return true;
        }

        if (focused is ComboBox comboBox)
        {
            bool nextOpen = !comboBox.IsDropDownOpen;
            comboBox.IsDropDownOpen = nextOpen;
            if (nextOpen)
            {
                FocusComboBoxSelectedItem(comboBox);
            }
            else
            {
                TopLevel.GetTopLevel(comboBox)?.FocusManager?.Focus(comboBox, NavigationMethod.Directional, KeyModifiers.None);
            }
            _soundService?.PlayClick();
            return true;
        }

        if (focused is ComboBoxItem comboBoxItem)
        {
            comboBoxItem.IsSelected = true;
            if (ItemsControl.ItemsControlFromItemContainer(comboBoxItem) is ComboBox ownerCombo)
            {
                int idx = ownerCombo.IndexFromContainer(comboBoxItem);
                if (idx >= 0)
                {
                    ownerCombo.SelectedIndex = idx;
                }
                ownerCombo.IsDropDownOpen = false;
                TopLevel.GetTopLevel(ownerCombo)?.FocusManager?.Focus(ownerCombo, NavigationMethod.Directional, KeyModifiers.None);
            }
            _soundService?.PlayClick();
            return true;
        }

        if (focused is ListBoxItem listBoxItem)
        {
            listBoxItem.IsSelected = true;
            if (ItemsControl.ItemsControlFromItemContainer(listBoxItem) is ListBox ownerListBox)
            {
                int idx = ownerListBox.IndexFromContainer(listBoxItem);
                if (idx >= 0)
                {
                    ownerListBox.SelectedIndex = idx;
                }
                else if (listBoxItem.DataContext != null)
                {
                    ownerListBox.SelectedItem = listBoxItem.DataContext;
                }
            }
            RaiseEnterKeyDown(listBoxItem);
            _soundService?.PlayClick();
            return true;
        }

        if (focused is TreeViewItem treeViewItem)
        {
            treeViewItem.IsSelected = true;
            if (treeViewItem.ItemCount > 0)
            {
                treeViewItem.IsExpanded = !treeViewItem.IsExpanded;
            }
            RaiseEnterKeyDown(treeViewItem);
            _soundService?.PlayClick();
            return true;
        }

        if (focused is TextBox textBox)
        {
            if (!textBox.IsReadOnly && textBox.IsEnabled)
            {
                GamepadKeyboardDialog.OpenForTextBox(textBox);
                _soundService?.PlayClick();
                return true;
            }
            return false;
        }

        if (focused is InputElement inputElement)
        {
            bool handled = RaiseEnterKeyDown(inputElement);
            if (handled)
            {
                _soundService?.PlayClick();
            }
            return handled;
        }

        return false;
    }

    private static bool RaiseEnterKeyDown(InputElement target)
    {
        var args = new KeyEventArgs
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Source = target,
            Key = Key.Enter
        };
        target.RaiseEvent(args);
        return args.Handled;
    }

    public static void FocusComboBoxSelectedItem(ComboBox comboBox)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!comboBox.IsDropDownOpen || comboBox.ItemCount <= 0) return;

            int idx = comboBox.SelectedIndex >= 0 && comboBox.SelectedIndex < comboBox.ItemCount
                ? comboBox.SelectedIndex
                : 0;
            comboBox.ScrollIntoView(idx);
            comboBox.UpdateLayout();
            Control? item = comboBox.ContainerFromIndex(idx);
            if (item != null && item.IsAttachedToVisualTree())
            {
                TopLevel.GetTopLevel(item)?.FocusManager?.Focus(item, NavigationMethod.Directional, KeyModifiers.None);
            }
        }, DispatcherPriority.Loaded);
    }

    public static void FocusMenuFlyoutFirstItem(FlyoutBase? flyout)
    {
        if (flyout is not MenuFlyout menuFlyout) return;

        Dispatcher.UIThread.Post(() =>
        {
            foreach (object? item in menuFlyout.Items)
            {
                if (item is MenuItem { IsVisible: true, IsEffectivelyEnabled: true } firstItem &&
                    firstItem.IsAttachedToVisualTree())
                {
                    TopLevel.GetTopLevel(firstItem)?.FocusManager?.Focus(firstItem, NavigationMethod.Directional, KeyModifiers.None);
                    return;
                }
            }
        }, DispatcherPriority.Loaded);
    }

    private static void FocusFirstSubMenuItem(MenuItem parentMenuItem)
    {
        Dispatcher.UIThread.Post(() =>
        {
            for (int i = 0; i < parentMenuItem.ItemCount; i++)
            {
                if (parentMenuItem.ContainerFromIndex(i) is MenuItem { IsVisible: true, IsEffectivelyEnabled: true } sub &&
                    sub.IsAttachedToVisualTree())
                {
                    TopLevel.GetTopLevel(sub)?.FocusManager?.Focus(sub, NavigationMethod.Directional, KeyModifiers.None);
                    return;
                }
            }

            foreach (object? item in parentMenuItem.Items)
            {
                if (item is MenuItem { IsVisible: true, IsEffectivelyEnabled: true } sub &&
                    sub.IsAttachedToVisualTree())
                {
                    TopLevel.GetTopLevel(sub)?.FocusManager?.Focus(sub, NavigationMethod.Directional, KeyModifiers.None);
                    return;
                }
            }
        }, DispatcherPriority.Loaded);
    }

    private static void CloseEnclosingPopups(Visual source)
    {
        TopLevel? top = TopLevel.GetTopLevel(source);
        while (top is PopupRoot popupRoot && popupRoot.Parent is Popup popup)
        {
            Control? placement = popup.PlacementTarget;
            popup.Close();
            top = placement != null ? TopLevel.GetTopLevel(placement) : null;
        }
    }
}
