using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Spaceful.App.Infrastructure;
using Spaceful.App.ViewModels;

namespace Spaceful.App.Views;

public sealed partial class LargeFilesPage : Page
{
    public LargeFilesPage()
    {
        ViewModel = App.Services.LargeFilesPage;
        InitializeComponent();
    }

    public LargeFilesViewModel ViewModel { get; }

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

    private async void RecycleOne_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is LargeFileRow row)
        {
            await ViewModel.RecycleOneAsync(row);
        }
    }

    private async void Unlock_Click(object sender, RoutedEventArgs e) =>
        await PremiumFlow.ShowUpgradeAsync(App.Services.License);
}
