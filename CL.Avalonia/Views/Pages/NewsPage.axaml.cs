using System;
using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CL_CLegendary_Launcher_.Avalonia.ViewModels.Pages;
using Microsoft.Extensions.DependencyInjection;

namespace CL_CLegendary_Launcher_.Avalonia.Views.Pages;

public partial class NewsPage : UserControl
{
    public static readonly StyledProperty<Control?> BackgroundVisualProperty =
        AvaloniaProperty.Register<NewsPage, Control?>(nameof(BackgroundVisual));

    public Control? BackgroundVisual
    {
        get => GetValue(BackgroundVisualProperty);
        set => SetValue(BackgroundVisualProperty, value);
    }

    private NewsPageViewModel? _boundVm;

    public NewsPage()
    {
        InitializeComponent();
    }

    public bool TryHandleBack()
    {
        if (_boundVm is { IsArticleOpen: true } && _boundVm.BackToListCommand.CanExecute(null))
        {
            _boundVm.BackToListCommand.Execute(null);
            FocusFirstNewsCard();
            return true;
        }

        return false;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_boundVm != null)
        {
            _boundVm.PropertyChanged -= OnVmPropertyChanged;
            _boundVm.NewsCards.CollectionChanged -= OnNewsCardsChanged;
        }

        _boundVm = DataContext as NewsPageViewModel;

        if (_boundVm != null)
        {
            _boundVm.PropertyChanged += OnVmPropertyChanged;
            _boundVm.NewsCards.CollectionChanged += OnNewsCardsChanged;
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        if (DataContext == null && Application.Current is App app && app.ServiceProvider != null)
        {
            DataContext = app.ServiceProvider.GetService<NewsPageViewModel>();
        }

        if (DataContext is NewsPageViewModel vm)
        {
            _ = vm.InitializeAsync();
            if (!vm.IsArticleOpen)
            {
                FocusFirstNewsCard();
            }
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);

        if (DataContext is NewsPageViewModel vm)
        {
            vm.Cleanup();
        }
    }

    private void OnNewsCardsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_boundVm is { IsArticleOpen: false } && _boundVm.NewsCards.Count > 0)
        {
            FocusFirstNewsCard();
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_boundVm == null) return;

        if (e.PropertyName == nameof(NewsPageViewModel.IsArticleOpen))
        {
            if (_boundVm.IsArticleOpen)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    TopLevel.GetTopLevel(this)?.FocusManager?.Focus(NewsArticleScrollViewer, NavigationMethod.Directional, KeyModifiers.None);
                }, DispatcherPriority.Loaded);
            }
            else
            {
                FocusFirstNewsCard();
            }
        }
    }

    private void FocusFirstNewsCard()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (ListNews.ItemCount <= 0) return;
            ListNews.UpdateLayout();
            Button? cardButton = ListNews.FindDescendantOfType<Button>();
            if (cardButton is { IsEffectivelyEnabled: true, IsVisible: true })
            {
                TopLevel.GetTopLevel(this)?.FocusManager?.Focus(cardButton, NavigationMethod.Directional, KeyModifiers.None);
            }
        }, DispatcherPriority.Loaded);
    }
}
