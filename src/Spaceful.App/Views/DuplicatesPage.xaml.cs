using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Spaceful.App.Infrastructure;
using Spaceful.App.ViewModels;

namespace Spaceful.App.Views;

public sealed partial class DuplicatesPage : Page
{
    public DuplicatesPage()
    {
        ViewModel = App.Services.DuplicatesPage;
        InitializeComponent();
    }

    public DuplicatesViewModel ViewModel { get; }

    private void RemoveFolder_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string folder)
        {
            ViewModel.RemoveFolder(folder);
        }
    }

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

    private async void Unlock_Click(object sender, RoutedEventArgs e) =>
        await PremiumFlow.ShowUpgradeAsync(App.Services.License);
}

/// <summary>Chooses between group header rows and file rows in the flattened duplicate list.</summary>
public sealed partial class DuplicateTemplateSelector : DataTemplateSelector
{
    public DataTemplate? GroupTemplate { get; set; }

    public DataTemplate? FileTemplate { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) =>
        item is DuplicateGroupRow ? GroupTemplate : FileTemplate;

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}
