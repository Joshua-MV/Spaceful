using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Spaceful.App.Controls;
using Spaceful.App.Infrastructure;
using Spaceful.App.ViewModels;
using Spaceful.Core.Analysis;

namespace Spaceful.App.Views;

public sealed partial class AnalyzerPage : Page
{
    public AnalyzerPage()
    {
        ViewModel = App.Services.AnalyzerPage;
        InitializeComponent();
        ViewModel.PropertyChanged += OnViewModelChanged;
        Map.EntryInvoked += (_, entry) =>
        {
            if (entry.Tag is FolderNode node)
            {
                ViewModel.DrillInto(node);
            }
        };
        Map.EntryBlocked += async (_, entry) =>
        {
            if (entry.Tag is FolderNode && !ViewModel.CanDrillDown)
            {
                await PremiumFlow.ShowUpgradeAsync(App.Services.License, "Opening folders inside the storage map is part of Spaceful Premium.");
            }
        };
        ActualThemeChanged += (_, _) => ViewModel.RefreshLists();
    }

    public AnalyzerViewModel ViewModel { get; }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (ViewModel.Drives.Count == 0)
        {
            ViewModel.LoadDrives();
        }

        RenderMap();
        if (e.Parameter is string path && path.Length > 0 && !ViewModel.IsScanning)
        {
            await ViewModel.AnalyzeAsync(path);
        }
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AnalyzerViewModel.Current) or nameof(AnalyzerViewModel.CanDrillDown))
        {
            RenderMap();
        }
    }

    private void RenderMap()
    {
        var node = ViewModel.Current;
        if (node is null)
        {
            Map.SetEntries([]);
            return;
        }

        bool canDrill = ViewModel.CanDrillDown;
        var entries = node.Children
            .Select(c => new TreemapEntry(c.Name, c.Size, c, canDrill && c.Children.Count > 0))
            .ToList();
        if (node.DirectFileBytes > 0)
        {
            entries.Add(new TreemapEntry(node.Parent is null ? "Files at top level" : "Files in this folder", node.DirectFileBytes, "files", false));
        }

        Map.SetEntries(entries);
    }

    private async void DriveList_ItemInvoked(ItemsView sender, ItemsViewItemInvokedEventArgs args)
    {
        if (args.InvokedItem is DriveOption drive)
        {
            await ViewModel.AnalyzeAsync(drive.Root);
        }
    }

    private async void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        var folder = await Shell.PickFolderAsync(App.Services.WindowHandle());
        if (folder is not null)
        {
            await ViewModel.AnalyzeAsync(folder);
        }
    }

    private void Trail_ItemClicked(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs args)
    {
        if (args.Item is FolderNode node)
        {
            ViewModel.ShowTrail(node);
        }
    }

    private void ListTab_Checked(object sender, RoutedEventArgs e)
    {
        if (FolderList is null || (sender as FrameworkElement)?.Tag is not string tag)
        {
            return; // fires during InitializeComponent before the lists exist
        }

        int index = int.Parse(tag, System.Globalization.CultureInfo.InvariantCulture);
        FolderList.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        FileList.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        TypeList.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        ExtensionList.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void Unlock_Click(object sender, RoutedEventArgs e) =>
        await PremiumFlow.ShowUpgradeAsync(App.Services.License);

    private async void ExportHtml_Click(object sender, RoutedEventArgs e) => await ViewModel.ExportAsync(html: true);

    private async void ExportCsv_Click(object sender, RoutedEventArgs e) => await ViewModel.ExportAsync(html: false);

    private void Reveal_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string path)
        {
            Shell.Reveal(path);
        }
    }

    private async void Open_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string path && !Shell.TryOpen(path, out var error))
        {
            await Dialogs.InfoAsync("Can't open this file", error ?? string.Empty);
        }
    }

    private async void ShowInMap_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string path)
        {
            return;
        }

        if (!ViewModel.CanDrillDown)
        {
            await PremiumFlow.ShowUpgradeAsync(App.Services.License, "Opening folders inside the storage map is part of Spaceful Premium.");
            return;
        }

        ViewModel.ShowPath(path);
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string path)
        {
            App.MainWindow.Navigate("explorer", path);
        }
    }

    private async void AnalyseFolder_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string path)
        {
            await ViewModel.AnalyzeAsync(path);
        }
    }
}
