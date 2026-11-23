using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Spaceful.App.Infrastructure;
using Spaceful.App.ViewModels;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace Spaceful.App.Views;

public sealed partial class ExplorerPage : Page
{
    public ExplorerPage()
    {
        ViewModel = App.Services.Explorer;
        InitializeComponent();
        ApplyViewMode();
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ExplorerViewModel.IsGridView))
            {
                ApplyViewMode();
            }
        };
    }

    public ExplorerViewModel ViewModel { get; }

    private ListViewBase ActiveList => ViewModel.IsGridView ? GridMode : ListMode;

    private IReadOnlyList<ExplorerItem> SelectedItems => ActiveList.SelectedItems.OfType<ExplorerItem>().ToList();

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is string path && path.Length > 0)
        {
            await ViewModel.NavigateAsync(path);
        }
        else if (ViewModel.CurrentPath is null)
        {
            await ViewModel.NavigateAsync(Spaceful.Core.FileSystem.KnownFolders.UserProfile);
        }
    }

    private async void Places_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is QuickLocation place)
        {
            await ViewModel.NavigateAsync(place.Path);
        }
    }

    private async void Crumbs_ItemClicked(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs args)
    {
        if (args.Item is Crumb crumb)
        {
            await ViewModel.NavigateAsync(crumb.Path);
        }
    }

    private void Items_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ViewModel.Selected = ActiveList.SelectedItems.Count == 1 ? ActiveList.SelectedItem as ExplorerItem : ActiveList.SelectedItems.LastOrDefault() as ExplorerItem;

    private async void Items_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is ExplorerItem item)
        {
            await ViewModel.OpenAsync(item);
        }
    }

    private async void Items_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Enter when ViewModel.Selected is { } item:
                e.Handled = true;
                await ViewModel.OpenAsync(item);
                break;
            case VirtualKey.Back:
                e.Handled = true;
                await ViewModel.GoUpAsync();
                break;
            case VirtualKey.Delete:
                e.Handled = true;
                await ViewModel.RecycleAsync(SelectedItems);
                break;
        }
    }

    private void ItemMenu_Opening(object sender, object e)
    {
        var item = ViewModel.Selected;
        MenuOpen.IsEnabled = ViewModel.CanOpenSelected;
        MenuAnalyse.Visibility = item is { IsFolder: true } ? Visibility.Visible : Visibility.Collapsed;
        if (item is null && sender is MenuFlyout flyout)
        {
            flyout.Hide();
        }
    }

    private async void MenuOpen_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Selected is { } item)
        {
            await ViewModel.OpenAsync(item);
        }
    }

    private void MenuReveal_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Selected is { } item)
        {
            Shell.Reveal(item.FullPath);
        }
    }

    private void MenuAnalyse_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Selected is { IsFolder: true } item)
        {
            App.MainWindow.Navigate("analyzer", item.FullPath);
        }
    }

    private void MenuCopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Selected is { } item)
        {
            var package = new DataPackage();
            package.SetText(item.FullPath);
            Clipboard.SetContent(package);
        }
    }

    private async void MenuRecycle_Click(object sender, RoutedEventArgs e) => await ViewModel.RecycleAsync(SelectedItems);

    private async void DetailsOpen_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Selected is { } item)
        {
            await ViewModel.OpenAsync(item);
        }
    }

    private void DetailsAnalyse_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Selected is { IsFolder: true } item)
        {
            App.MainWindow.Navigate("analyzer", item.FullPath);
        }
    }

    private void DetailsOrganise_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Selected is { IsFolder: true } item)
        {
            App.MainWindow.Navigate("organise", item.FullPath);
        }
    }

    private async void DetailsRecycle_Click(object sender, RoutedEventArgs e) => await ViewModel.RecycleAsync(SelectedItems);

    private void DetailsReveal_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Selected is { } item)
        {
            Shell.Reveal(item.FullPath);
        }
    }

    private void FocusSearch_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        SearchBox.Focus(FocusState.Keyboard);
        args.Handled = true;
    }

    /// <summary>Hides the details pane on narrow windows so the file list keeps a usable width.</summary>
    private void Page_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool wide = e.NewSize.Width >= 980;
        DetailsColumn.Width = wide ? new GridLength(280) : new GridLength(0);
        DetailsPane.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyViewMode()
    {
        ListMode.Visibility = ViewModel.IsGridView ? Visibility.Collapsed : Visibility.Visible;
        GridMode.Visibility = ViewModel.IsGridView ? Visibility.Visible : Visibility.Collapsed;
    }
}
