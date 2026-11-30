using System.Collections.Generic;

namespace CL_CLegendary_Launcher_.Avalonia.Input.Gamepad;

public sealed class WindowFocusStack<TWindow, TElement>
    where TWindow : class
    where TElement : class
{
    private readonly List<TWindow> _windows = new();
    private readonly Dictionary<TWindow, TWindow?> _owners = new();
    private readonly Dictionary<TWindow, TElement?> _lastFocused = new();

    public int Count => _windows.Count;

    public TWindow? GetTopWindow()
    {
        return _windows.Count > 0 ? _windows[_windows.Count - 1] : null;
    }

    public TWindow? GetOwner(TWindow window)
    {
        return _owners.TryGetValue(window, out TWindow? owner) ? owner : null;
    }

    public TElement? GetLastFocused(TWindow window)
    {
        return _lastFocused.TryGetValue(window, out TElement? element) ? element : null;
    }

    public bool Contains(TWindow window)
    {
        return _windows.Contains(window);
    }

    public void OnOpened(TWindow window, TWindow? owner = null)
    {
        _windows.Remove(window);
        _windows.Add(window);
        _owners[window] = owner;
        if (!_lastFocused.ContainsKey(window))
        {
            _lastFocused[window] = null;
        }
    }

    public void OnActivated(TWindow window)
    {
        _windows.Remove(window);
        _windows.Add(window);
        if (!_owners.ContainsKey(window))
        {
            _owners[window] = null;
        }
        if (!_lastFocused.ContainsKey(window))
        {
            _lastFocused[window] = null;
        }
    }

    public void OnFocused(TWindow window, TElement? element)
    {
        if (element is null)
        {
            return;
        }

        if (!_windows.Contains(window))
        {
            _windows.Add(window);
            if (!_owners.ContainsKey(window))
            {
                _owners[window] = null;
            }
        }

        _lastFocused[window] = element;
    }

    public (TWindow? TargetWindow, TElement? RestoreFocus) OnClosed(TWindow window)
    {
        _owners.TryGetValue(window, out TWindow? owner);
        _windows.Remove(window);
        _owners.Remove(window);
        _lastFocused.Remove(window);

        TWindow? target = null;
        if (owner is not null && _windows.Contains(owner))
        {
            target = owner;
            _windows.Remove(owner);
            _windows.Add(owner);
        }
        else if (_windows.Count > 0)
        {
            target = _windows[_windows.Count - 1];
        }

        if (target is null)
        {
            return (null, null);
        }

        _lastFocused.TryGetValue(target, out TElement? restore);
        return (target, restore);
    }
}
