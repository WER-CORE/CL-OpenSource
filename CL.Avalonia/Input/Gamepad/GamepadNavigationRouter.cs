using System;
using System.Collections.Generic;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CL.Core.Input;

namespace CL_CLegendary_Launcher_.Avalonia.Input.Gamepad;

public interface IGamepadActionInterceptor
{
    bool HandleGamepadAction(UiNavAction action);
}

public sealed class GamepadNavigationRouter
{
    private readonly FocusScopeTrap _scopeTrap;
    private readonly ControlActivator _activator;
    private readonly ModalDialogNavigationGuard _modalGuard;
    private readonly WindowFocusStack<Window, IInputElement> _windowStack = new();
    private readonly HashSet<Window> _trackedWindows = new();
    private readonly Dictionary<Window, EventHandler<RoutedEventArgs>> _gotFocusHandlers = new();
    private readonly Dictionary<Window, EventHandler<PointerPressedEventArgs>> _pointerPressedHandlers = new();
    private readonly Dictionary<Window, EventHandler<PointerWheelEventArgs>> _pointerWheelHandlers = new();
    private readonly Dictionary<Window, EventHandler<PointerEventArgs>> _pointerMovedHandlers = new();
    private readonly GamepadInputModeTracker _inputModeTracker = new();
    private bool _scrolledByRightStick;
    private bool _lastNotifiedGamepadNav;

    public GamepadNavigationRouter(FocusScopeTrap scopeTrap, ControlActivator activator, ModalDialogNavigationGuard? modalGuard = null)
    {
        _scopeTrap = scopeTrap;
        _activator = activator;
        _modalGuard = modalGuard ?? ModalDialogNavigationGuard.Shared;
    }

    public bool IsGamepadFocusActive => _inputModeTracker.IsGamepadFocusActive;
    public bool IsGamepadNavigationActive => _inputModeTracker.IsGamepadFocusActive;
    public event Action<bool>? GamepadNavigationActiveChanged;

    public void NotifyWindowActivated(Window window)
    {
        if (!IsIgnoredWindow(window))
        {
            _windowStack.OnActivated(window);
        }
    }

    public void OnAllGamepadsDisconnected()
    {
        _inputModeTracker.OnAllGamepadsDisconnected();
        SetGamepadNavigationActive(false);
    }

    public void DeactivateGamepadNavigation()
    {
        _inputModeTracker.OnEmulationActivated();
        SetGamepadNavigationActive(false);
    }

    private void SetGamepadNavigationActive(bool active)
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var windows = desktop.Windows;
            for (int i = 0; i < windows.Count; i++)
            {
                Window w = windows[i];
                if (!IsIgnoredWindow(w))
                {
                    w.Classes.Set("gamepad-nav", active && w.IsVisible);
                }
            }
        }

        foreach (Window tracked in _trackedWindows)
        {
            tracked.Classes.Set("gamepad-nav", active && tracked.IsVisible);
        }

        if (!active)
        {
            ClearNonTextBoxFocusAcrossOpenWindows();
        }

        if (_lastNotifiedGamepadNav != active)
        {
            _lastNotifiedGamepadNav = active;
            GamepadNavigationActiveChanged?.Invoke(active);
        }
    }

    public event Action<UiNavAction>? TabNavigationRequested;
    public event Func<Window?, bool>? UnscopedBackRequested;

    public Window? ResolveTargetWindow(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var liveWindows = desktop.Windows;
        for (int i = 0; i < liveWindows.Count; i++)
        {
            Window w = liveWindows[i];
            if (IsIgnoredWindow(w)) continue;
            if (!_trackedWindows.Contains(w) && w.IsVisible)
            {
                TrackWindow(w, desktop);
            }
        }

        if (_trackedWindows.Count > 0)
        {
            var stale = new List<Window>();
            foreach (Window tracked in _trackedWindows)
            {
                bool found = false;
                for (int i = 0; i < liveWindows.Count; i++)
                {
                    if (ReferenceEquals(liveWindows[i], tracked))
                    {
                        found = true;
                        break;
                    }
                }
                if (!found)
                {
                    stale.Add(tracked);
                }
            }

            foreach (Window w in stale)
            {
                DetachWindow(w);
                _windowStack.OnClosed(w);
            }
        }

        Window? top = _windowStack.GetTopWindow();
        if (top is { IsVisible: true })
        {
            return top;
        }

        if (desktop.MainWindow is { IsVisible: true } main)
        {
            return main;
        }

        return null;
    }

    public bool HandleRightStickScroll(float rightStickY, double deltaMs, TopLevel? activeTopLevel, double speedMultiplier = 1.0)
    {
        if (activeTopLevel == null || Math.Abs(rightStickY) < 0.2f)
        {
            return false;
        }

        Control? searchRoot = ResolveEffectiveSearchRoot(activeTopLevel);
        ScrollViewer? sv = ResolveScrollViewerForRightStick(activeTopLevel.FocusManager?.GetFocusedElement(), searchRoot);
        if (sv == null)
        {
            return false;
        }

        double maxY = Math.Max(0, sv.Extent.Height - sv.Viewport.Height);
        if (maxY <= 1)
        {
            return false;
        }

        float abs = Math.Abs(rightStickY);
        float mag = Math.Clamp((abs - 0.2f) / 0.8f, 0f, 1f);
        float curve = mag * (0.4f + 0.6f * mag);
        double clampedMultiplier = Math.Clamp(speedMultiplier, 0.5, 2.0);
        double deltaY = Math.Sign(rightStickY) * curve * 900.0 * clampedMultiplier * (deltaMs / 1000.0);
        double nextY = Math.Clamp(sv.Offset.Y + deltaY, 0, maxY);

        if (Math.Abs(nextY - sv.Offset.Y) <= 0.05)
        {
            return false;
        }

        sv.Offset = new Vector(sv.Offset.X, nextY);
        _scrolledByRightStick = true;
        _inputModeTracker.OnGamepadAction();
        SetGamepadNavigationActive(true);
        activeTopLevel.Classes.Set("gamepad-nav", true);
        return true;
    }

    public bool HandleAction(UiNavAction action, TopLevel? activeTopLevel)
    {
        if (activeTopLevel?.FocusManager is not { } focusManager)
        {
            Debug.WriteLine($"[Gamepad][Router] Action={action} dropped: FocusManager is null");
            return false;
        }

        _inputModeTracker.OnGamepadAction();
        SetGamepadNavigationActive(true);
        activeTopLevel.Classes.Set("gamepad-nav", true);
        if (focusManager.GetFocusedElement() is Visual focusedVisual &&
            TopLevel.GetTopLevel(focusedVisual) is PopupRoot focusedPopupRoot)
        {
            focusedPopupRoot.Classes.Set("gamepad-nav", true);
        }

        if (XYFocus.GetNavigationModes(activeTopLevel) == XYFocusNavigationModes.Disabled)
        {
            XYFocus.SetNavigationModes(activeTopLevel, XYFocusNavigationModes.Enabled);
        }

        if (activeTopLevel is IGamepadActionInterceptor interceptor && interceptor.HandleGamepadAction(action))
        {
            return true;
        }

        Control? searchRoot = ResolveSearchRoot(activeTopLevel);
        bool result;

        if (action is UiNavAction.TabPrev or UiNavAction.TabNext && activeTopLevel is Window tabWin)
        {
            CloseOpenComboBoxesExcept(tabWin, null);
        }

        ComboBox? openCombo = FindOpenComboBox(activeTopLevel, focusManager.GetFocusedElement());
        if (openCombo != null && action is not (UiNavAction.TabPrev or UiNavAction.TabNext))
        {
            result = HandleOpenComboBoxAction(action, openCombo, focusManager);
        }
        else
        {
            switch (action)
            {
                case UiNavAction.Up:
                case UiNavAction.Down:
                case UiNavAction.Left:
                case UiNavAction.Right:
                    result = MoveFocus(focusManager, activeTopLevel, searchRoot, ToNavigationDirection(action));
                    break;

                case UiNavAction.Confirm:
                    result = _activator.TryActivate(focusManager.GetFocusedElement());
                    break;

                case UiNavAction.Back:
                    result = HandleBack(focusManager, activeTopLevel);
                    break;

                case UiNavAction.TabPrev:
                case UiNavAction.TabNext:
                    bool isMainWindowTarget = activeTopLevel is Window tabTargetWindow && IsMainWindow(tabTargetWindow);
                    if (_modalGuard.CanSwitchMainTabs(isMainWindowTarget, _scopeTrap.Depth) && !HasOpenNonMainWindow())
                    {
                        TabNavigationRequested?.Invoke(action);
                        result = true;
                    }
                    else
                    {
                        result = false;
                    }
                    break;

                default:
                    result = false;
                    break;
            }
        }

        IInputElement? focusedAfter = focusManager.GetFocusedElement();
        if (activeTopLevel is Window activeWin && focusedAfter != null &&
            focusedAfter is Visual afterVisual &&
            ReferenceEquals(TopLevel.GetTopLevel(afterVisual), activeWin))
        {
            _windowStack.OnFocused(activeWin, focusedAfter);
        }

        string focusedLabel = focusedAfter is Control fc
            ? (string.IsNullOrEmpty(fc.Name) ? fc.GetType().Name : $"{fc.GetType().Name}#{fc.Name}")
            : (focusedAfter?.GetType().Name ?? "null");
        Debug.WriteLine($"[Gamepad][Router] Action={action} handled={result} focused={focusedLabel}");

        return result;
    }

    public bool FocusFirstInScope(Control? scopeRoot, TopLevel? activeTopLevel)
    {
        if (activeTopLevel?.FocusManager is not { } focusManager) return false;

        Control? root = scopeRoot ?? (activeTopLevel as Control);
        bool preferNonClose = root is Window w && !IsMainWindow(w);
        IInputElement? target = preferNonClose
            ? FindFirstNonCloseFocusableRecursive(root, activeTopLevel) ?? FindFirstFocusableInScope(root, activeTopLevel)
            : FindFirstFocusableInScope(root, activeTopLevel);

        if (target == null) return false;

        focusManager.Focus(target, NavigationMethod.Directional, KeyModifiers.None);
        (target as Control)?.BringIntoView();
        if (activeTopLevel is Window win)
        {
            _windowStack.OnFocused(win, target);
        }
        return true;
    }

    private void TrackWindow(Window window, IClassicDesktopStyleApplicationLifetime desktop)
    {
        _trackedWindows.Add(window);
        if (!ReferenceEquals(window, desktop.MainWindow) && !IsIgnoredWindow(window))
        {
            _modalGuard.EnterModal(window);
        }
        Window? owner = window.Owner as Window;
        if (owner == null && !ReferenceEquals(window, desktop.MainWindow))
        {
            owner = _windowStack.GetTopWindow();
        }
        _windowStack.OnOpened(window, owner);

        window.Activated += OnWindowActivated;
        EventHandler<RoutedEventArgs> gotFocusHandler = (s, e) => OnWindowGotFocus(s, e);
        _gotFocusHandlers[window] = gotFocusHandler;
        window.AddHandler(InputElement.GotFocusEvent, gotFocusHandler);

        EventHandler<PointerPressedEventArgs> pointerPressedHandler = (s, e) => OnWindowPointerPressed(s, e);
        _pointerPressedHandlers[window] = pointerPressedHandler;
        window.AddHandler(InputElement.PointerPressedEvent, pointerPressedHandler, RoutingStrategies.Tunnel);

        EventHandler<PointerWheelEventArgs> pointerWheelHandler = (s, e) => OnWindowPointerWheel(s, e);
        _pointerWheelHandlers[window] = pointerWheelHandler;
        window.AddHandler(InputElement.PointerWheelChangedEvent, pointerWheelHandler, RoutingStrategies.Tunnel);

        EventHandler<PointerEventArgs> pointerMovedHandler = (s, e) => OnWindowPointerMoved(s, e);
        _pointerMovedHandlers[window] = pointerMovedHandler;
        window.AddHandler(InputElement.PointerMovedEvent, pointerMovedHandler, RoutingStrategies.Tunnel);

        window.Closed += OnWindowClosed;
        window.Classes.Set("gamepad-nav", IsGamepadNavigationActive);

        if (!ReferenceEquals(window, desktop.MainWindow) && IsGamepadNavigationActive)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!window.IsVisible || !IsGamepadNavigationActive || window.FocusManager is not { } fm) return;
                IInputElement? current = fm.GetFocusedElement();
                if (current == null || ReferenceEquals(current, window) ||
                    (current is Control c && IsCloseButton(c) && FindFirstNonCloseFocusableRecursive(window, window) != null))
                {
                    FocusFirstInScope(window, window);
                }
            }, DispatcherPriority.Loaded);
        }
    }

    private void DetachWindow(Window window)
    {
        _trackedWindows.Remove(window);
        _modalGuard.ExitModal(window);
        window.Classes.Set("gamepad-nav", false);
        window.Activated -= OnWindowActivated;
        if (_gotFocusHandlers.Remove(window, out EventHandler<RoutedEventArgs>? gotFocusHandler))
        {
            window.RemoveHandler(InputElement.GotFocusEvent, gotFocusHandler);
        }
        if (_pointerPressedHandlers.Remove(window, out EventHandler<PointerPressedEventArgs>? pointerPressedHandler))
        {
            window.RemoveHandler(InputElement.PointerPressedEvent, pointerPressedHandler);
        }
        if (_pointerWheelHandlers.Remove(window, out EventHandler<PointerWheelEventArgs>? pointerWheelHandler))
        {
            window.RemoveHandler(InputElement.PointerWheelChangedEvent, pointerWheelHandler);
        }
        if (_pointerMovedHandlers.Remove(window, out EventHandler<PointerEventArgs>? pointerMovedHandler))
        {
            window.RemoveHandler(InputElement.PointerMovedEvent, pointerMovedHandler);
        }
        window.Closed -= OnWindowClosed;
    }

    private void OnWindowPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Window w) return;
        bool isTextBox = IsTextBoxOrDescendant(e.Source as Visual);
        bool clearNonTextBox = _inputModeTracker.OnPointerPressed(isTextBox);
        SetGamepadNavigationActive(false);
        if (clearNonTextBox)
        {
            ClearNonTextBoxFocus(w);
        }
    }

    private void OnWindowPointerWheel(object? sender, PointerWheelEventArgs e)
    {
        if (sender is not Window w) return;
        if (_inputModeTracker.OnPointerWheel())
        {
            SetGamepadNavigationActive(false);
            ClearNonTextBoxFocus(w);
        }
    }

    private void OnWindowPointerMoved(object? sender, PointerEventArgs e)
    {
        if (sender is not Window w || !_inputModeTracker.IsGamepadFocusActive) return;
        Point pos = e.GetPosition(w);
        if (_inputModeTracker.OnPointerMoved(pos.X, pos.Y))
        {
            SetGamepadNavigationActive(false);
            ClearNonTextBoxFocus(w);
        }
    }

    private static void ClearNonTextBoxFocus(TopLevel topLevel)
    {
        IFocusManager? fm = topLevel.FocusManager;
        if (fm == null) return;
        IInputElement? focused = fm.GetFocusedElement();
        if (focused == null || IsTextBoxOrDescendant(focused as Visual)) return;
        fm.Focus(null, NavigationMethod.Unspecified, KeyModifiers.None);
    }

    private static void ClearNonTextBoxFocusAcrossOpenWindows()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
        {
            return;
        }

        foreach (Window w in desktop.Windows)
        {
            if (w.IsVisible)
            {
                ClearNonTextBoxFocus(w);
            }
        }
    }

    private static bool IsTextBoxOrDescendant(Visual? visual)
    {
        if (visual == null) return false;
        return visual is TextBox || visual.FindAncestorOfType<TextBox>() != null;
    }

    private void OnWindowActivated(object? sender, EventArgs e)
    {
        if (sender is Window w && !IsIgnoredWindow(w))
        {
            _windowStack.OnActivated(w);
        }
    }

    private void OnWindowGotFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is Window w && !IsIgnoredWindow(w) && e.Source is IInputElement element &&
            !ReferenceEquals(element, w))
        {
            CloseOpenComboBoxesExcept(w, element);
            _windowStack.OnFocused(w, element);
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (sender is not Window w) return;

        DetachWindow(w);
        var (targetWindow, restoreFocus) = _windowStack.OnClosed(w);
        if (targetWindow == null || !targetWindow.IsVisible) return;

        targetWindow.Activate();
        Dispatcher.UIThread.Post(() =>
        {
            if (!targetWindow.IsVisible) return;
            targetWindow.Activate();
            if (targetWindow.FocusManager is not { } fm) return;
            if (restoreFocus is Control rc && CanFocusControl(rc))
            {
                fm.Focus(rc, NavigationMethod.Directional, KeyModifiers.None);
                rc.BringIntoView();
                return;
            }
            FocusFirstInScope(targetWindow, targetWindow);
        }, DispatcherPriority.Loaded);
    }

    private bool HandleBack(IFocusManager focusManager, TopLevel activeTopLevel)
    {
        IInputElement? focused = focusManager.GetFocusedElement();

        if (focused is ComboBox { IsDropDownOpen: true } openCombo)
        {
            openCombo.IsDropDownOpen = false;
            return true;
        }

        if (focused is MenuItem menuItem && menuItem.Parent is MenuItem parentMenuItem)
        {
            parentMenuItem.IsSubMenuOpen = false;
            TopLevel.GetTopLevel(parentMenuItem)?.FocusManager?.Focus(parentMenuItem, NavigationMethod.Directional, KeyModifiers.None);
            return true;
        }

        if (focused is Visual fv &&
            fv.IsAttachedToVisualTree() &&
            TopLevel.GetTopLevel(fv) is PopupRoot popupRoot)
        {
            if (popupRoot.Parent is Popup popup)
            {
                Control? placementTarget = popup.PlacementTarget;
                popup.Close();
                if (placementTarget != null && placementTarget.IsEffectivelyEnabled && placementTarget.IsAttachedToVisualTree())
                {
                    TopLevel.GetTopLevel(placementTarget)?.FocusManager?.Focus(placementTarget, NavigationMethod.Directional, KeyModifiers.None);
                }
                return true;
            }

            if (focused is InputElement focusedInput)
            {
                var escArgs = new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Source = focusedInput,
                    Key = Key.Escape
                };
                focusedInput.RaiseEvent(escArgs);
                if (escArgs.Handled) return true;
            }
        }

        if (_scopeTrap.Depth > 0 && _scopeTrap.TryHandleBack())
        {
            return true;
        }

        if (activeTopLevel is Window activeWindow)
        {
            if (UnscopedBackRequested != null)
            {
                foreach (Delegate d in UnscopedBackRequested.GetInvocationList())
                {
                    if (d is Func<Window?, bool> handler && handler(activeWindow))
                    {
                        return true;
                    }
                }
            }

            if (!IsMainWindow(activeWindow) && !IsIgnoredWindow(activeWindow))
            {
                activeWindow.Close();
                return true;
            }
        }

        return false;
    }

    private Control? ResolveSearchRoot(TopLevel activeTopLevel)
    {
        if (_scopeTrap.CurrentScopeRoot is { } scoped &&
            scoped.IsVisible &&
            TopLevel.GetTopLevel(scoped) == activeTopLevel)
        {
            return scoped;
        }

        return activeTopLevel as Control;
    }

    private Control? ResolveEffectiveSearchRoot(TopLevel activeTopLevel)
    {
        IInputElement? current = activeTopLevel.FocusManager?.GetFocusedElement();
        if (current is Visual cv && TopLevel.GetTopLevel(cv) is PopupRoot popupRoot)
        {
            return popupRoot;
        }

        return ResolveSearchRoot(activeTopLevel);
    }

    private bool MoveFocus(IFocusManager focusManager, TopLevel activeTopLevel, Control? searchRoot, NavigationDirection direction)
    {
        IInputElement? current = focusManager.GetFocusedElement();
        if (current is Visual cv && TopLevel.GetTopLevel(cv) is PopupRoot currentPopup)
        {
            searchRoot = currentPopup;
        }
        else if (current == null ||
                 ReferenceEquals(current, activeTopLevel) ||
                 (searchRoot != null && current is Visual currentVisual && !IsDescendantOrSelf(currentVisual, searchRoot)))
        {
            bool preferNonClose = searchRoot is Window w && !IsMainWindow(w);
            IInputElement? initial = preferNonClose
                ? FindFirstNonCloseFocusableRecursive(searchRoot, activeTopLevel) ?? FindFirstFocusableInScope(searchRoot, activeTopLevel)
                : FindFirstFocusableInScope(searchRoot, activeTopLevel);

            if (initial == null)
            {
                try
                {
                    initial = focusManager.FindFirstFocusableElement();
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[Gamepad][Router] FindFirstFocusableElement failed: {ex.Message}");
                }
            }

            if (initial == null) return false;

            focusManager.Focus(initial, NavigationMethod.Directional, KeyModifiers.None);
            (initial as Control)?.BringIntoView();
            return true;
        }

        if (_scrolledByRightStick)
        {
            _scrolledByRightStick = false;
            if (current is Control scrolledCheck &&
                TryReanchorAfterRightStick(focusManager, activeTopLevel, scrolledCheck, searchRoot, direction))
            {
                return true;
            }
        }

        if (current is MenuItem { ItemCount: > 0 } subParent && direction == NavigationDirection.Right)
        {
            subParent.IsSubMenuOpen = true;
            Dispatcher.UIThread.Post(() =>
            {
                for (int i = 0; i < subParent.ItemCount; i++)
                {
                    if (subParent.ContainerFromIndex(i) is MenuItem { IsVisible: true, IsEffectivelyEnabled: true } sub &&
                        sub.IsAttachedToVisualTree())
                    {
                        TopLevel.GetTopLevel(sub)?.FocusManager?.Focus(sub, NavigationMethod.Directional, KeyModifiers.None);
                        return;
                    }
                }
                foreach (object? item in subParent.Items)
                {
                    if (item is MenuItem { IsVisible: true, IsEffectivelyEnabled: true } sub &&
                        sub.IsAttachedToVisualTree())
                    {
                        TopLevel.GetTopLevel(sub)?.FocusManager?.Focus(sub, NavigationMethod.Directional, KeyModifiers.None);
                        return;
                    }
                }
            }, DispatcherPriority.Loaded);
            return true;
        }

        if (current is MenuItem currentMenu &&
            currentMenu.Parent is MenuItem parentMenu &&
            direction == NavigationDirection.Left)
        {
            parentMenu.IsSubMenuOpen = false;
            TopLevel.GetTopLevel(parentMenu)?.FocusManager?.Focus(parentMenu, NavigationMethod.Directional, KeyModifiers.None);
            return true;
        }

        if (current is Slider slider)
        {
            int? sign = (slider.Orientation, direction) switch
            {
                (Orientation.Horizontal, NavigationDirection.Left) => -1,
                (Orientation.Horizontal, NavigationDirection.Right) => 1,
                (Orientation.Vertical, NavigationDirection.Up) => 1,
                (Orientation.Vertical, NavigationDirection.Down) => -1,
                _ => null
            };

            if (sign.HasValue)
            {
                double nextValue = GamepadNavigationHelpers.StepSliderValue(
                    slider.Value,
                    slider.Minimum,
                    slider.Maximum,
                    slider.SmallChange,
                    slider.TickFrequency,
                    slider.IsSnapToTickEnabled,
                    sign.Value);

                if (Math.Abs(nextValue - slider.Value) > 1e-6)
                {
                    slider.Value = nextValue;
                    return true;
                }
            }
        }

        if (current is Control currentCtrl)
        {
            if (TryMoveInsideItemsControl(focusManager, activeTopLevel, searchRoot, currentCtrl, direction))
            {
                return true;
            }

            if (currentCtrl is ScrollViewer directSv &&
                (direction == NavigationDirection.Up || direction == NavigationDirection.Down))
            {
                if (TryStepScrollViewer(directSv, direction))
                {
                    return true;
                }
            }

            ScrollViewer? enclosingSv = FindEnclosingScrollableViewer(currentCtrl, searchRoot);
            if (enclosingSv != null && !ReferenceEquals(enclosingSv, currentCtrl))
            {
                if (TryFocusNextInRoot(focusManager, currentCtrl, enclosingSv, direction))
                {
                    return true;
                }

                if ((direction == NavigationDirection.Up || direction == NavigationDirection.Down) &&
                    TryStepScrollViewer(enclosingSv, direction))
                {
                    return true;
                }
            }

            if ((direction == NavigationDirection.Down || direction == NavigationDirection.Right) &&
                searchRoot != null &&
                TryEnterDirectionalItemsControl(focusManager, activeTopLevel, currentCtrl, searchRoot, direction))
            {
                return true;
            }
        }

        return TryFocusNextInRoot(focusManager, current, searchRoot, direction);
    }

    private bool TryFocusNextInRoot(IFocusManager focusManager, IInputElement current, Control? searchRoot, NavigationDirection direction)
    {
        if (current is TextBox &&
            (direction == NavigationDirection.Up || direction == NavigationDirection.Down) &&
            current is Control textCtrl &&
            searchRoot != null)
        {
            Control? overlapTarget = FindGeometricCandidate(textCtrl, searchRoot, direction, searchRoot);
            if (overlapTarget != null)
            {
                focusManager.Focus(overlapTarget, NavigationMethod.Directional, KeyModifiers.None);
                overlapTarget.BringIntoView();
                return true;
            }
        }

        var options = new FindNextElementOptions
        {
            FocusedElement = current,
            SearchRoot = searchRoot
        };

        bool moved = false;
        try
        {
            IInputElement? next = focusManager.FindNextElement(direction, options);
            if (IsValidCandidateInScope(next, current, searchRoot))
            {
                focusManager.Focus(next!, NavigationMethod.Directional, KeyModifiers.None);
                moved = true;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Gamepad][Router] FindNextElement({direction}) failed: {ex.Message}");
        }

        if (!moved)
        {
            try
            {
                moved = focusManager.TryMoveFocus(direction, options);
                if (moved)
                {
                    IInputElement? after = focusManager.GetFocusedElement();
                    if (after != null && !ReferenceEquals(after, current))
                    {
                        focusManager.Focus(null, NavigationMethod.Unspecified, KeyModifiers.None);
                        focusManager.Focus(after, NavigationMethod.Directional, KeyModifiers.None);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Gamepad][Router] TryMoveFocus({direction}) failed: {ex.Message}");
            }
        }

        if (!moved && current is Control currentCtrl && searchRoot != null)
        {
            Control? geometric = FindGeometricCandidate(currentCtrl, searchRoot, direction, searchRoot);
            if (geometric != null)
            {
                focusManager.Focus(geometric, NavigationMethod.Directional, KeyModifiers.None);
                moved = true;
            }
        }

        if (moved)
        {
            (focusManager.GetFocusedElement() as Control)?.BringIntoView();
        }

        return moved;
    }

    private bool TryReanchorAfterRightStick(
        IFocusManager focusManager,
        TopLevel activeTopLevel,
        Control current,
        Control? searchRoot,
        NavigationDirection direction)
    {
        ScrollViewer? sv = FindEnclosingScrollableViewer(current, searchRoot);
        if (sv == null || ReferenceEquals(current, sv))
        {
            return false;
        }

        Point? rel = current.TranslatePoint(new Point(0, 0), sv);
        if (rel is not { } pos)
        {
            return false;
        }

        bool outside = pos.Y + current.Bounds.Height <= 2 || pos.Y >= sv.Viewport.Height - 2;
        if (!outside)
        {
            return false;
        }

        var visibleCandidates = new List<(Control Control, double Y)>();
        CollectFocusableControls(sv, activeTopLevel, visibleCandidates, sv);

        Control? best = null;
        double bestY = direction == NavigationDirection.Up ? double.NegativeInfinity : double.PositiveInfinity;

        foreach ((Control candidate, _) in visibleCandidates)
        {
            if (ReferenceEquals(candidate, sv)) continue;
            Point? cp = candidate.TranslatePoint(new Point(0, 0), sv);
            if (cp is not { } cPos) continue;
            double cMidY = cPos.Y + candidate.Bounds.Height * 0.5;
            if (cMidY < 0 || cMidY > sv.Viewport.Height) continue;

            if (direction == NavigationDirection.Up)
            {
                if (cMidY > bestY)
                {
                    bestY = cMidY;
                    best = candidate;
                }
            }
            else
            {
                if (cMidY < bestY)
                {
                    bestY = cMidY;
                    best = candidate;
                }
            }
        }

        if (best != null)
        {
            focusManager.Focus(best, NavigationMethod.Directional, KeyModifiers.None);
            best.BringIntoView();
            return true;
        }

        if (CanFocusControl(sv))
        {
            focusManager.Focus(sv, NavigationMethod.Directional, KeyModifiers.None);
            return true;
        }

        return false;
    }

    private bool TryMoveInsideItemsControl(
        IFocusManager focusManager,
        TopLevel activeTopLevel,
        Control? searchRoot,
        Control current,
        NavigationDirection direction)
    {
        if (!TryFindEnclosingItem(current, searchRoot, out ItemsControl? itemsControl, out Control? container, out int itemIndex) ||
            itemsControl == null || container == null)
        {
            return false;
        }

        Panel? itemsPanel = itemsControl.ItemsPanelRoot;
        bool isWrapPanel = itemsPanel is WrapPanel;
        bool isHorizontalStack =
            itemsPanel is StackPanel { Orientation: Orientation.Horizontal } ||
            itemsPanel is VirtualizingStackPanel { Orientation: Orientation.Horizontal };

        if (isWrapPanel)
        {
            if (TryFocusNextInRoot(focusManager, current, itemsControl, direction))
            {
                (focusManager.GetFocusedElement() as Control)?.BringIntoView();
                return true;
            }

            int jumpIndex = -1;
            if (direction == NavigationDirection.Right || direction == NavigationDirection.Down)
            {
                jumpIndex = itemIndex + 1;
            }
            else if (direction == NavigationDirection.Left || direction == NavigationDirection.Up)
            {
                jumpIndex = itemIndex - 1;
            }

            if (jumpIndex >= 0 && jumpIndex < itemsControl.ItemCount)
            {
                return FocusItemsControlIndex(focusManager, activeTopLevel, itemsControl, jumpIndex, current);
            }

            return false;
        }

        bool isPrimaryDirection = isHorizontalStack
            ? (direction == NavigationDirection.Left || direction == NavigationDirection.Right)
            : (direction == NavigationDirection.Up || direction == NavigationDirection.Down);

        if (!isPrimaryDirection)
        {
            if (TryFocusNextInRoot(focusManager, current, container, direction))
            {
                (focusManager.GetFocusedElement() as Control)?.BringIntoView();
                return true;
            }
            return false;
        }

        if (!ReferenceEquals(current, container) && TryFocusNextInRoot(focusManager, current, container, direction))
        {
            (focusManager.GetFocusedElement() as Control)?.BringIntoView();
            return true;
        }

        int step = (direction == NavigationDirection.Down || direction == NavigationDirection.Right) ? 1 : -1;
        if ((step < 0 && itemIndex <= 0) || (step > 0 && itemIndex >= itemsControl.ItemCount - 1))
        {
            return false;
        }

        for (int candidateIdx = itemIndex + step; candidateIdx >= 0 && candidateIdx < itemsControl.ItemCount; candidateIdx += step)
        {
            if (FocusItemsControlIndex(focusManager, activeTopLevel, itemsControl, candidateIdx, current))
            {
                return true;
            }
        }

        return false;
    }

    private bool FocusItemsControlIndex(
        IFocusManager focusManager,
        TopLevel activeTopLevel,
        ItemsControl itemsControl,
        int index,
        Control? referenceControl)
    {
        if (index < 0 || index >= itemsControl.ItemCount)
        {
            return false;
        }

        double? desiredX = null;
        if (referenceControl != null)
        {
            Point? refPos = referenceControl.TranslatePoint(
                new Point(referenceControl.Bounds.Width * 0.5, 0),
                itemsControl);
            if (refPos.HasValue)
            {
                desiredX = refPos.Value.X;
            }
        }

        itemsControl.ScrollIntoView(index);
        itemsControl.UpdateLayout();

        Control? container = itemsControl.ContainerFromIndex(index);
        if (TryFocusRealizedContainer(focusManager, activeTopLevel, itemsControl, container, desiredX))
        {
            return true;
        }

        if (container != null)
        {
            return false;
        }

        bool completed = false;
        EventHandler<ContainerPreparedEventArgs>? preparedHandler = null;

        void CompleteDelayedFocus(Control? realized)
        {
            if (completed) return;
            if (preparedHandler != null)
            {
                itemsControl.ContainerPrepared -= preparedHandler;
                preparedHandler = null;
            }

            if (realized == null)
            {
                realized = itemsControl.ContainerFromIndex(index);
            }

            if (!itemsControl.IsAttachedToVisualTree() || !itemsControl.IsVisible)
            {
                completed = true;
                return;
            }

            if (TryFocusRealizedContainer(focusManager, activeTopLevel, itemsControl, realized, desiredX))
            {
                completed = true;
            }
        }

        preparedHandler = (_, e) =>
        {
            if (e.Index != index) return;
            Dispatcher.UIThread.Post(() => CompleteDelayedFocus(e.Container), DispatcherPriority.Loaded);
        };
        itemsControl.ContainerPrepared += preparedHandler;

        Dispatcher.UIThread.Post(() =>
        {
            if (completed) return;
            itemsControl.UpdateLayout();
            CompleteDelayedFocus(itemsControl.ContainerFromIndex(index));
            completed = true;
            if (preparedHandler != null)
            {
                itemsControl.ContainerPrepared -= preparedHandler;
                preparedHandler = null;
            }
        }, DispatcherPriority.Loaded);

        return true;
    }

    private bool TryFocusRealizedContainer(
        IFocusManager focusManager,
        TopLevel activeTopLevel,
        ItemsControl itemsControl,
        Control? container,
        double? desiredX)
    {
        if (container == null || !container.IsVisible)
        {
            return false;
        }

        Control? target = CanFocusControl(container)
            ? container
            : FindBestFocusableInContainer(container, activeTopLevel, desiredX, itemsControl);

        if (target == null)
        {
            return false;
        }

        focusManager.Focus(target, NavigationMethod.Directional, KeyModifiers.None);
        target.BringIntoView();
        container.BringIntoView();
        if (activeTopLevel is Window win)
        {
            _windowStack.OnFocused(win, target);
        }
        return true;
    }

    private static Control? FindBestFocusableInContainer(
        Control container,
        TopLevel activeTopLevel,
        double? desiredX,
        Control coordinateRoot)
    {
        var list = new List<(Control Control, double Y)>();
        CollectFocusableControls(container, activeTopLevel, list, coordinateRoot);
        if (list.Count == 0) return null;

        if (!desiredX.HasValue || list.Count == 1)
        {
            return list[0].Control;
        }

        Control best = list[0].Control;
        double bestDx = double.PositiveInfinity;
        foreach ((Control c, _) in list)
        {
            Point? pos = c.TranslatePoint(new Point(c.Bounds.Width * 0.5, 0), coordinateRoot);
            double dx = pos.HasValue ? Math.Abs(pos.Value.X - desiredX.Value) : double.PositiveInfinity;
            if (dx < bestDx)
            {
                bestDx = dx;
                best = c;
            }
        }
        return best;
    }

    private static bool TryFindEnclosingItem(
        Control current,
        Control? searchRoot,
        out ItemsControl? itemsControl,
        out Control? itemContainer,
        out int itemIndex)
    {
        itemsControl = null;
        itemContainer = null;
        itemIndex = -1;

        var ancestors = new List<Control>();
        Visual? cursor = current;
        while (cursor != null)
        {
            if (cursor is Control c)
            {
                if (c is ItemsControl ic && ic.IndexFromContainer(current) >= 0)
                {
                    itemsControl = ic;
                    itemContainer = current;
                    itemIndex = ic.IndexFromContainer(current);
                    return true;
                }

                for (int i = 0; i < ancestors.Count; i++)
                {
                    if (c is ItemsControl ownerIc)
                    {
                        int idx = ownerIc.IndexFromContainer(ancestors[i]);
                        if (idx >= 0)
                        {
                            itemsControl = ownerIc;
                            itemContainer = ancestors[i];
                            itemIndex = idx;
                            return true;
                        }
                    }
                }

                ancestors.Add(c);
                if (searchRoot != null && ReferenceEquals(c, searchRoot))
                {
                    break;
                }
            }

            cursor = cursor.GetVisualParent();
        }

        return false;
    }

    private static bool TryStepScrollViewer(ScrollViewer sv, NavigationDirection direction)
    {
        double maxY = Math.Max(0, sv.Extent.Height - sv.Viewport.Height);
        if (maxY <= 1) return false;

        double step = Math.Max(80, sv.Viewport.Height * 0.35);
        double targetY = direction == NavigationDirection.Down
            ? Math.Min(maxY, sv.Offset.Y + step)
            : Math.Max(0, sv.Offset.Y - step);

        if (Math.Abs(targetY - sv.Offset.Y) <= 1.0)
        {
            return false;
        }

        sv.Offset = new Vector(sv.Offset.X, targetY);
        return true;
    }

    private static ScrollViewer? FindEnclosingScrollableViewer(Control current, Control? searchRoot)
    {
        Visual? cursor = current;
        while (cursor != null)
        {
            if (cursor is ScrollViewer sv && sv.Extent.Height > sv.Viewport.Height + 1)
            {
                return sv;
            }
            if (searchRoot != null && ReferenceEquals(cursor, searchRoot))
            {
                break;
            }
            cursor = cursor.GetVisualParent();
        }
        return null;
    }

    private static ScrollViewer? ResolveScrollViewerForRightStick(IInputElement? focused, Control? searchRoot)
    {
        if (focused is Control focusedCtrl)
        {
            ScrollViewer? enclosing = FindEnclosingScrollableViewer(focusedCtrl, searchRoot);
            if (enclosing != null) return enclosing;
        }

        if (searchRoot == null) return null;
        return FindBestScrollViewerInTree(searchRoot);
    }

    private static ScrollViewer? FindBestScrollViewerInTree(Visual root)
    {
        ScrollViewer? best = null;
        double bestArea = 0;

        void Walk(Visual v)
        {
            if (!v.IsVisible) return;
            if (v is ScrollViewer sv &&
                sv.IsEffectivelyVisible &&
                sv.Extent.Height > sv.Viewport.Height + 1)
            {
                double area = sv.Viewport.Width * sv.Viewport.Height;
                if (area > bestArea)
                {
                    bestArea = area;
                    best = sv;
                }
            }

            foreach (Visual child in v.GetVisualChildren())
            {
                Walk(child);
            }
        }

        Walk(root);
        return best;
    }

    private static Control? FindGeometricCandidate(
        Control current,
        Control scopeRoot,
        NavigationDirection direction,
        Control coordinateRoot)
    {
        Point? currentOrigin = current.TranslatePoint(new Point(0, 0), coordinateRoot);
        if (currentOrigin is not { } cPos) return null;

        NavRect currentRect = new(cPos.X, cPos.Y, current.Bounds.Width, current.Bounds.Height);
        NavAxisDirection? axisDirection = direction switch
        {
            NavigationDirection.Up => NavAxisDirection.Up,
            NavigationDirection.Down => NavAxisDirection.Down,
            NavigationDirection.Left => NavAxisDirection.Left,
            NavigationDirection.Right => NavAxisDirection.Right,
            _ => null
        };
        if (!axisDirection.HasValue) return null;

        var candidates = new List<(Control Control, double Y)>();
        TopLevel? top = TopLevel.GetTopLevel(scopeRoot);
        if (top == null) return null;

        CollectFocusableControls(scopeRoot, top, candidates, coordinateRoot);

        Control? best = null;
        double bestScore = double.PositiveInfinity;

        foreach ((Control cand, _) in candidates)
        {
            if (ReferenceEquals(cand, current)) continue;
            if (cand is ScrollViewer && cand.IsVisualAncestorOf(current)) continue;

            Point? p = cand.TranslatePoint(new Point(0, 0), coordinateRoot);
            if (p is not { } pos) continue;

            NavRect candRect = new(pos.X, pos.Y, cand.Bounds.Width, cand.Bounds.Height);
            double? score = GamepadNavigationHelpers.ScoreDirectionalCandidate(currentRect, candRect, axisDirection.Value);
            if (score.HasValue && score.Value < bestScore)
            {
                bestScore = score.Value;
                best = cand;
            }
        }

        return best;
    }

    private bool TryEnterDirectionalItemsControl(
        IFocusManager focusManager,
        TopLevel activeTopLevel,
        Control current,
        Control searchRoot,
        NavigationDirection direction)
    {
        Point? currentOrigin = current.TranslatePoint(new Point(0, 0), searchRoot);
        if (currentOrigin is not { } cPos) return false;

        NavRect currentRect = new(cPos.X, cPos.Y, current.Bounds.Width, current.Bounds.Height);
        NavAxisDirection axisDir = direction == NavigationDirection.Down
            ? NavAxisDirection.Down
            : NavAxisDirection.Right;

        ItemsControl? bestList = null;
        double bestListScore = double.PositiveInfinity;

        foreach (Visual desc in searchRoot.GetVisualDescendants())
        {
            if (desc is not ItemsControl ic ||
                ic is MenuBase ||
                ic is ComboBox ||
                !ic.IsVisible ||
                !ic.IsEffectivelyVisible ||
                !ic.IsEffectivelyEnabled ||
                ic.ItemCount <= 0)
            {
                continue;
            }

            if (ReferenceEquals(ic, current) || ic.IsVisualAncestorOf(current))
            {
                continue;
            }

            Point? icOrigin = ic.TranslatePoint(new Point(0, 0), searchRoot);
            if (icOrigin is not { } icPos) continue;

            NavRect icRect = new(icPos.X, icPos.Y, ic.Bounds.Width, ic.Bounds.Height);
            double overlap = axisDir == NavAxisDirection.Down
                ? Math.Min(currentRect.Right, icRect.Right) - Math.Max(currentRect.Left, icRect.Left)
                : Math.Min(currentRect.Bottom, icRect.Bottom) - Math.Max(currentRect.Top, icRect.Top);
            if (overlap <= 0) continue;

            double gap = axisDir == NavAxisDirection.Down
                ? icRect.Top - currentRect.Bottom
                : icRect.Left - currentRect.Right;
            if (gap < -4) continue;

            double? score = GamepadNavigationHelpers.ScoreDirectionalCandidate(currentRect, icRect, axisDir);
            if (score.HasValue && score.Value < bestListScore)
            {
                bestListScore = score.Value;
                bestList = ic;
            }
        }

        if (bestList == null)
        {
            return false;
        }

        if (axisDir == NavAxisDirection.Down)
        {
            Control? directAbove = FindGeometricCandidate(current, searchRoot, direction, searchRoot);
            if (directAbove != null && !bestList.IsVisualAncestorOf(directAbove))
            {
                Point? dPos = directAbove.TranslatePoint(new Point(0, 0), searchRoot);
                Point? lPos = bestList.TranslatePoint(new Point(0, 0), searchRoot);
                if (dPos.HasValue && lPos.HasValue && dPos.Value.Y + directAbove.Bounds.Height <= lPos.Value.Y + 4)
                {
                    return false;
                }
            }
        }

        var listCandidates = new List<(Control Control, double Y)>();
        CollectFocusableControls(bestList, activeTopLevel, listCandidates, searchRoot);
        if (listCandidates.Count == 0)
        {
            bestList.ScrollIntoView(0);
            bestList.UpdateLayout();
            CollectFocusableControls(bestList, activeTopLevel, listCandidates, searchRoot);
        }

        Control? bestItem = null;
        double bestItemMetric = double.PositiveInfinity;

        foreach ((Control cand, _) in listCandidates)
        {
            if (ReferenceEquals(cand, bestList)) continue;
            Point? cp = cand.TranslatePoint(new Point(0, 0), bestList);
            if (cp is not { } relPos) continue;
            if (relPos.Y + cand.Bounds.Height <= 0 || relPos.Y >= bestList.Bounds.Height) continue;

            Point? globalPos = cand.TranslatePoint(new Point(0, 0), searchRoot);
            if (globalPos is not { } gPos) continue;

            double metric = axisDir == NavAxisDirection.Down
                ? relPos.Y
                : Math.Abs((gPos.Y + cand.Bounds.Height * 0.5) - currentRect.CenterY);

            if (metric < bestItemMetric)
            {
                bestItemMetric = metric;
                bestItem = cand;
            }
        }

        if (bestItem == null && listCandidates.Count > 0)
        {
            bestItem = listCandidates[0].Control;
        }

        if (bestItem == null)
        {
            return bestList.ItemCount > 0 && FocusItemsControlIndex(focusManager, activeTopLevel, bestList, 0, current);
        }

        focusManager.Focus(bestItem, NavigationMethod.Directional, KeyModifiers.None);
        bestItem.BringIntoView();
        return true;
    }

    private bool HandleOpenComboBoxAction(UiNavAction action, ComboBox openCombo, IFocusManager focusManager)
    {
        switch (action)
        {
            case UiNavAction.Up:
            case UiNavAction.Down:
                if (openCombo.ItemCount <= 0) return true;
                int currentIdx = openCombo.SelectedIndex;
                if (focusManager.GetFocusedElement() is ComboBoxItem focusedCbi)
                {
                    int idx = openCombo.IndexFromContainer(focusedCbi);
                    if (idx >= 0) currentIdx = idx;
                }

                int delta = action == UiNavAction.Down ? 1 : -1;
                int nextIdx = currentIdx < 0
                    ? 0
                    : Math.Clamp(currentIdx + delta, 0, openCombo.ItemCount - 1);

                openCombo.SelectedIndex = nextIdx;
                openCombo.ScrollIntoView(nextIdx);
                openCombo.UpdateLayout();
                Control? container = openCombo.ContainerFromIndex(nextIdx);
                if (container != null && container.IsAttachedToVisualTree())
                {
                    TopLevel.GetTopLevel(container)?.FocusManager?.Focus(container, NavigationMethod.Directional, KeyModifiers.None);
                }
                else
                {
                    focusManager.Focus(openCombo, NavigationMethod.Directional, KeyModifiers.None);
                }
                return true;

            case UiNavAction.Left:
            case UiNavAction.Right:
                return true;

            case UiNavAction.Confirm:
                if (focusManager.GetFocusedElement() is ComboBoxItem cbi)
                {
                    return _activator.TryActivate(cbi);
                }
                openCombo.IsDropDownOpen = false;
                focusManager.Focus(openCombo, NavigationMethod.Directional, KeyModifiers.None);
                return true;

            case UiNavAction.Back:
                openCombo.IsDropDownOpen = false;
                focusManager.Focus(openCombo, NavigationMethod.Directional, KeyModifiers.None);
                return true;

            default:
                return false;
        }
    }

    private static ComboBox? FindOpenComboBox(TopLevel activeTopLevel, IInputElement? focused)
    {
        if (GetOwningComboBox(focused) is { IsDropDownOpen: true } ownedCombo)
        {
            return ownedCombo;
        }

        if (activeTopLevel is Visual root)
        {
            foreach (Visual desc in root.GetVisualDescendants())
            {
                if (desc is ComboBox { IsVisible: true, IsDropDownOpen: true } cb)
                {
                    return cb;
                }
            }
        }

        return null;
    }

    private static void CloseOpenComboBoxesExcept(Window window, IInputElement? focused)
    {
        ComboBox? keepOpen = GetOwningComboBox(focused);
        foreach (Visual desc in window.GetVisualDescendants())
        {
            if (desc is ComboBox { IsDropDownOpen: true } cb && !ReferenceEquals(cb, keepOpen))
            {
                cb.IsDropDownOpen = false;
            }
        }
    }

    private static ComboBox? GetOwningComboBox(IInputElement? element)
    {
        if (element is ComboBox cb) return cb;

        if (element is ComboBoxItem cbi)
        {
            if (ItemsControl.ItemsControlFromItemContainer(cbi) is ComboBox owner) return owner;
            if (cbi.Parent is ComboBox parentCb) return parentCb;
        }

        if (element is Visual v)
        {
            if (TopLevel.GetTopLevel(v) is PopupRoot pr && pr.Parent is Popup p)
            {
                if (p.PlacementTarget is ComboBox ptCb) return ptCb;
                if (p.TemplatedParent is ComboBox tpCb) return tpCb;
                if (p.PlacementTarget is Visual ptv) return ptv.FindAncestorOfType<ComboBox>();
            }

            return v.FindAncestorOfType<ComboBox>();
        }

        return null;
    }

    private static void CollectFocusableControls(
        Visual root,
        TopLevel activeTopLevel,
        List<(Control Control, double Y)> results,
        Control? coordinateRoot)
    {
        if (!root.IsVisible) return;

        if (root is Control control)
        {
            if (!control.IsEffectivelyEnabled || !control.IsHitTestVisible)
            {
                return;
            }

            if (!ReferenceEquals(control, activeTopLevel) &&
                CanFocusControl(control))
            {
                results.Add((control, 0));
            }
        }

        foreach (Visual child in root.GetVisualChildren())
        {
            CollectFocusableControls(child, activeTopLevel, results, coordinateRoot);
        }
    }

    private static bool CanFocusControl(Control control)
    {
        return control.IsVisible &&
               control.IsEffectivelyVisible &&
               control.IsEffectivelyEnabled &&
               control.IsHitTestVisible &&
               control.Focusable &&
               KeyboardNavigation.GetIsTabStop(control) &&
               control is not LayoutTransformControl &&
               control.IsAttachedToVisualTree();
    }

    private static bool IsCloseButton(Control control)
    {
        if (control.Classes.Contains("close-btn")) return true;
        if (string.IsNullOrEmpty(control.Name)) return false;
        return control.Name.Contains("Close", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsIgnoredWindow(Window window)
    {
        return string.Equals(window.GetType().Name, "LoadScreenWindow", StringComparison.Ordinal);
    }

    private static bool IsMainWindow(Window window)
    {
        return Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop &&
               ReferenceEquals(window, desktop.MainWindow);
    }

    private static bool HasOpenNonMainWindow()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
        {
            return false;
        }

        var windows = desktop.Windows;
        for (int i = 0; i < windows.Count; i++)
        {
            Window w = windows[i];
            if (w.IsVisible && !ReferenceEquals(w, desktop.MainWindow) && !IsIgnoredWindow(w))
            {
                return true;
            }
        }

        return false;
    }

    private static IInputElement? FindFirstFocusableInScope(Control? root, TopLevel activeTopLevel)
    {
        if (root == null) return null;
        return FindFirstFocusableRecursive(root, activeTopLevel);
    }

    private static IInputElement? FindFirstNonCloseFocusableRecursive(Visual? visual, TopLevel activeTopLevel)
    {
        if (visual == null || !visual.IsVisible) return null;

        if (visual is Control control)
        {
            if (!control.IsEffectivelyEnabled || !control.IsHitTestVisible)
            {
                return null;
            }

            if (!ReferenceEquals(control, activeTopLevel) &&
                control is not LayoutTransformControl &&
                control.Focusable &&
                KeyboardNavigation.GetIsTabStop(control) &&
                !IsCloseButton(control))
            {
                return control;
            }
        }

        foreach (Visual child in visual.GetVisualChildren())
        {
            IInputElement? found = FindFirstNonCloseFocusableRecursive(child, activeTopLevel);
            if (found != null)
            {
                return found;
            }
        }

        return null;
    }

    private static IInputElement? FindFirstFocusableRecursive(Visual visual, TopLevel activeTopLevel)
    {
        if (!visual.IsVisible) return null;

        if (visual is Control control)
        {
            if (!control.IsEffectivelyEnabled || !control.IsHitTestVisible)
            {
                return null;
            }

            if (!ReferenceEquals(control, activeTopLevel) &&
                control is not LayoutTransformControl &&
                control.Focusable &&
                KeyboardNavigation.GetIsTabStop(control))
            {
                return control;
            }
        }

        foreach (Visual child in visual.GetVisualChildren())
        {
            IInputElement? found = FindFirstFocusableRecursive(child, activeTopLevel);
            if (found != null)
            {
                return found;
            }
        }

        return null;
    }

    private static bool IsValidCandidateInScope(IInputElement? candidate, IInputElement current, Control? searchRoot)
    {
        if (candidate == null || ReferenceEquals(candidate, current)) return false;
        if (searchRoot != null && candidate is Visual v && !IsDescendantOrSelf(v, searchRoot)) return false;
        return true;
    }

    private static bool IsDescendantOrSelf(Visual visual, Control root)
    {
        if (ReferenceEquals(visual, root)) return true;
        return root.IsVisualAncestorOf(visual);
    }

    private static NavigationDirection ToNavigationDirection(UiNavAction action) => action switch
    {
        UiNavAction.Up => NavigationDirection.Up,
        UiNavAction.Down => NavigationDirection.Down,
        UiNavAction.Left => NavigationDirection.Left,
        UiNavAction.Right => NavigationDirection.Right,
        _ => NavigationDirection.Next
    };
}
