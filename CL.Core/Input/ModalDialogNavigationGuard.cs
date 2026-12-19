using System;
using System.Collections.Generic;
using System.Threading;

namespace CL.Core.Input;

public sealed class ModalDialogNavigationGuard
{
    public static ModalDialogNavigationGuard Shared { get; } = new();

    private readonly object _sync = new();
    private readonly HashSet<object> _activeModals = new(ReferenceEqualityComparer.Instance);

    public int ActiveModalCount
    {
        get
        {
            lock (_sync)
            {
                return _activeModals.Count;
            }
        }
    }

    public bool HasActiveModal => ActiveModalCount > 0;

    public IDisposable EnterModal(object? dialogKey = null)
    {
        object key = dialogKey ?? new object();
        lock (_sync)
        {
            _activeModals.Add(key);
        }

        return new ModalScopeToken(this, key);
    }

    public bool ExitModal(object? dialogKey)
    {
        if (dialogKey == null)
        {
            return false;
        }

        lock (_sync)
        {
            return _activeModals.Remove(dialogKey);
        }
    }

    public bool CanSwitchMainTabs(bool isMainWindowTarget, int focusScopeDepth)
    {
        return isMainWindowTarget && focusScopeDepth == 0 && !HasActiveModal;
    }

    public void Clear()
    {
        lock (_sync)
        {
            _activeModals.Clear();
        }
    }

    private sealed class ModalScopeToken : IDisposable
    {
        private readonly ModalDialogNavigationGuard _owner;
        private readonly object _key;
        private int _disposed;

        public ModalScopeToken(ModalDialogNavigationGuard owner, object key)
        {
            _owner = owner;
            _key = key;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _owner.ExitModal(_key);
            }
        }
    }
}
