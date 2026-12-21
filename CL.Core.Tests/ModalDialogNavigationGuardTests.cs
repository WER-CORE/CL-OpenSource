using System;
using CL.Core.Input;
using Xunit;

namespace CL.Core.Tests;

public class ModalDialogNavigationGuardTests
{
    [Fact]
    public void CanSwitchMainTabs_AllowsOnlyWhenMainWindowUnscopedAndNoActiveModals()
    {
        var guard = new ModalDialogNavigationGuard();

        Assert.True(guard.CanSwitchMainTabs(isMainWindowTarget: true, focusScopeDepth: 0));
        Assert.False(guard.CanSwitchMainTabs(isMainWindowTarget: false, focusScopeDepth: 0));
        Assert.False(guard.CanSwitchMainTabs(isMainWindowTarget: true, focusScopeDepth: 1));
    }

    [Fact]
    public void NestedModals_KeepMainTabsBlockedUntilAllModalsClose()
    {
        var guard = new ModalDialogNavigationGuard();
        var outerDialog = new object();
        var innerDialog = new object();

        using (guard.EnterModal(outerDialog))
        {
            Assert.Equal(1, guard.ActiveModalCount);
            Assert.True(guard.HasActiveModal);
            Assert.False(guard.CanSwitchMainTabs(isMainWindowTarget: true, focusScopeDepth: 0));

            using (guard.EnterModal(innerDialog))
            {
                Assert.Equal(2, guard.ActiveModalCount);
                Assert.False(guard.CanSwitchMainTabs(isMainWindowTarget: true, focusScopeDepth: 0));
            }

            Assert.Equal(1, guard.ActiveModalCount);
            Assert.True(guard.HasActiveModal);
            Assert.False(guard.CanSwitchMainTabs(isMainWindowTarget: true, focusScopeDepth: 0));
        }

        Assert.Equal(0, guard.ActiveModalCount);
        Assert.False(guard.HasActiveModal);
        Assert.True(guard.CanSwitchMainTabs(isMainWindowTarget: true, focusScopeDepth: 0));
    }

    [Fact]
    public void DoubleDisposeAndExceptionExit_AreIdempotentAndNeverLeaveTabsStuck()
    {
        var guard = new ModalDialogNavigationGuard();
        var dialogKey = new object();
        IDisposable? token = null;

        Assert.Throws<InvalidOperationException>((Action)(() =>
        {
            token = guard.EnterModal(dialogKey);
            try
            {
                Assert.Equal(1, guard.ActiveModalCount);
                throw new InvalidOperationException("simulated dialog error");
            }
            finally
            {
                token.Dispose();
            }
        }));

        Assert.Equal(0, guard.ActiveModalCount);
        Assert.True(guard.CanSwitchMainTabs(isMainWindowTarget: true, focusScopeDepth: 0));

        token?.Dispose();
        Assert.False(guard.ExitModal(dialogKey));
        Assert.Equal(0, guard.ActiveModalCount);
        Assert.True(guard.CanSwitchMainTabs(isMainWindowTarget: true, focusScopeDepth: 0));
    }
}
