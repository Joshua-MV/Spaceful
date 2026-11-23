using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Spaceful.App.ViewModels;

namespace Spaceful.App.Views;

public sealed partial class OrganisePage : Page
{
    public OrganisePage()
    {
        ViewModel = App.Services.OrganisePage;
        InitializeComponent();
    }

    public OrganiseViewModel ViewModel { get; }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.LoadHistory();
        if (e.Parameter is not string parameter)
        {
            return;
        }

        if (ViewModel.Rules.FirstOrDefault(r => r.Rule.Id == parameter) is { } rule)
        {
            ViewModel.SelectedRule = rule;
        }
        else if (Directory.Exists(parameter))
        {
            // Opened from Explore with a folder: start with "Sort a folder by type" on that folder.
            ViewModel.SelectedRule = ViewModel.Rules.First(r => r.Rule is Spaceful.Core.Organisation.GroupByTypeRule);
            await ViewModel.UseFolderAsync(parameter);
        }
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e) => ViewModel.SelectAll(true);

    private void SelectNone_Click(object sender, RoutedEventArgs e) => ViewModel.SelectAll(false);

    private async void Undo_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is BatchRow row)
        {
            await ViewModel.UndoAsync(row);
        }
    }
}
