using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Spaceful.App.Controls;
using Spaceful.App.ViewModels;
using Spaceful.Core.Organisation;

namespace Spaceful.App.Views;

public sealed partial class DashboardPage : Page
{
    public DashboardPage()
    {
        ViewModel = App.Services.Dashboard;
        InitializeComponent();
        ActualThemeChanged += (_, _) => Refresh();
    }

    public DashboardViewModel ViewModel { get; }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Refresh();
    }

    private void Refresh()
    {
        ViewModel.Refresh();
        BreakdownBar.SetSegments(
            ViewModel.Breakdown.Select(c => new Segment(c.Bytes, c.Swatch, $"{c.Name}: {c.SizeText}")),
            ViewModel.BreakdownTotal);
    }

    private void AnalyseSystem_Click(object sender, RoutedEventArgs e) => App.MainWindow.Navigate("analyzer", ViewModel.SystemDriveRoot);

    private void LargeFiles_Click(object sender, RoutedEventArgs e) => App.MainWindow.Navigate("largefiles");

    private void Duplicates_Click(object sender, RoutedEventArgs e) => App.MainWindow.Navigate("duplicates");

    private void TidyDownloads_Click(object sender, RoutedEventArgs e) => App.MainWindow.Navigate("organise", new ImagesInDownloadsRule().Id);

    private void RecentAnalysis_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is RecentAnalysisRow row)
        {
            App.MainWindow.Navigate("analyzer", row.Path);
        }
    }

    private void RecentLocation_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is RecentLocationRow row)
        {
            App.MainWindow.Navigate("explorer", row.Path);
        }
    }
}
