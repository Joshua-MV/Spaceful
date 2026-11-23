using System.Diagnostics;
using System.Reflection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Spaceful.App.Infrastructure;
using Spaceful.Core.Diagnostics;
using Spaceful.Core.FileSystem;
using Spaceful.Core.Formatting;
using Spaceful.Core.Licensing;
using Spaceful.Core.Settings;

namespace Spaceful.App.Views;

public sealed partial class SettingsPage : Page
{
    private readonly AppServices _services = App.Services;
    private bool _loading;

    public SettingsPage()
    {
        InitializeComponent();
    }

    private void OnLicenseChanged(object? sender, LicenseSnapshot snapshot) =>
        DispatcherQueue.TryEnqueue(() => ShowLicense(snapshot));

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _services.License.Changed -= OnLicenseChanged;
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _services.License.Changed += OnLicenseChanged;
        _loading = true;
        var s = _services.Settings;
        ThemeBox.SelectedIndex = (int)s.Theme;
        UnitsBox.SelectedIndex = (int)s.SizeUnits;
        StartPageBox.SelectedIndex = (int)s.StartPage;
        HiddenToggle.IsOn = s.IncludeHiddenFiles;
        WindowToggle.IsOn = s.RememberWindowSize;
        NotifyToggle.IsOn = s.NotifyWhenScanCompletes;
        HistoryToggle.IsOn = s.RememberHistory;
        DataFolderText.Text = AppPaths.DataDirectory;
        VersionText.Text = $"Version {Version()}";
        RenderPaths(LocationsPanel, s.DefaultScanLocations, "No default locations — Spaceful suggests your common folders.");
        RenderPaths(ExclusionsPanel, s.ScanExclusions, "No folders excluded.");
        SetupDeveloperSection();
        _loading = false;

        ShowLicense(_services.License.Current);
        var product = await _services.License.GetProductAsync();
        if (product is not null && !_services.License.Current.IsPremium)
        {
            LicenseDetail.Text = $"Unlock every feature for {product.FormattedPrice}, once. No subscription.";
        }
    }

    private void ShowLicense(LicenseSnapshot snapshot)
    {
        if (snapshot.IsPremium)
        {
            LicenseTitle.Text = "Premium is active";
            LicenseDetail.Text = "Thank you for supporting Spaceful. Your licence is managed by Microsoft Store.";
            BuyButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            LicenseTitle.Text = "Free";
            LicenseDetail.Text = snapshot.LastQueryStatus switch
            {
                StoreQueryStatus.NotAvailable => "Microsoft Store licensing is only available in the Store version of Spaceful.",
                StoreQueryStatus.NetworkError => "Couldn't reach Microsoft Store to check your licence. Spaceful will check again next time.",
                _ => "Unlock duplicates, smart organisation, full analysis and reports with a one-time purchase.",
            };
            BuyButton.Visibility = Visibility.Visible;
        }
    }

    private void RenderPaths(StackPanel panel, List<string> paths, string emptyText)
    {
        panel.Children.Clear();
        if (paths.Count == 0)
        {
            panel.Children.Add(Dialogs.Styled(emptyText, "SpacefulCaptionStyle"));
            return;
        }

        foreach (var path in paths.ToList())
        {
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = Dialogs.Styled(path, "SpacefulCellStyle");
            row.Children.Add(text);
            var remove = new Button
            {
                Content = new FontIcon { Glyph = "", FontSize = 10 },
                Style = (Style)Application.Current.Resources["SpacefulIconButtonStyle"],
                Width = 28,
                Height = 28,
            };
            ToolTipService.SetToolTip(remove, "Remove");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(remove, $"Remove {path}");
            remove.Click += (_, _) =>
            {
                paths.Remove(path);
                _services.SaveSettings();
                RenderPaths(panel, paths, emptyText);
            };
            Grid.SetColumn(remove, 1);
            row.Children.Add(remove);
            panel.Children.Add(row);
        }
    }

    private async void AddLocation_Click(object sender, RoutedEventArgs e)
    {
        var folder = await Shell.PickFolderAsync(_services.WindowHandle());
        if (folder is not null && !_services.Settings.DefaultScanLocations.Contains(folder, StringComparer.OrdinalIgnoreCase))
        {
            _services.Settings.DefaultScanLocations.Add(folder);
            _services.SaveSettings();
            RenderPaths(LocationsPanel, _services.Settings.DefaultScanLocations, string.Empty);
        }
    }

    private async void AddExclusion_Click(object sender, RoutedEventArgs e)
    {
        var folder = await Shell.PickFolderAsync(_services.WindowHandle());
        if (folder is not null && !_services.Settings.ScanExclusions.Contains(folder, StringComparer.OrdinalIgnoreCase))
        {
            _services.Settings.ScanExclusions.Add(folder);
            _services.SaveSettings();
            RenderPaths(ExclusionsPanel, _services.Settings.ScanExclusions, string.Empty);
        }
    }

    private void ThemeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ThemeBox.SelectedIndex < 0)
        {
            return;
        }

        _services.Settings.Theme = (ThemePreference)ThemeBox.SelectedIndex;
        _services.SaveSettings();
        App.MainWindow.ApplyTheme(_services.Settings.Theme);
    }

    private void UnitsBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || UnitsBox.SelectedIndex < 0)
        {
            return;
        }

        _services.Settings.SizeUnits = (SizeUnitSystem)UnitsBox.SelectedIndex;
        _services.SaveSettings();
        _services.AnalyzerPage.RefreshLists();
    }

    private void StartPageBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || StartPageBox.SelectedIndex < 0)
        {
            return;
        }

        _services.Settings.StartPage = (StartPage)StartPageBox.SelectedIndex;
        _services.SaveSettings();
    }

    private void HiddenToggle_Toggled(object sender, RoutedEventArgs e) => Save(() => _services.Settings.IncludeHiddenFiles = HiddenToggle.IsOn);

    private void WindowToggle_Toggled(object sender, RoutedEventArgs e) => Save(() => _services.Settings.RememberWindowSize = WindowToggle.IsOn);

    private void NotifyToggle_Toggled(object sender, RoutedEventArgs e) => Save(() => _services.Settings.NotifyWhenScanCompletes = NotifyToggle.IsOn);

    private void HistoryToggle_Toggled(object sender, RoutedEventArgs e) => Save(() => _services.Settings.RememberHistory = HistoryToggle.IsOn);

    private void Save(Action apply)
    {
        if (_loading)
        {
            return;
        }

        apply();
        _services.SaveSettings();
    }

    private async void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        if (!await Dialogs.ConfirmAsync("Clear history?", "Recent folders and past analysis totals will be removed from this PC.", "Clear"))
        {
            return;
        }

        try
        {
            _services.History.Clear();
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
        {
            Log.Error("history-clear", ex);
            await Dialogs.InfoAsync("Couldn't clear history", "Please try again.");
        }
    }

    private void OpenDataFolder_Click(object sender, RoutedEventArgs e)
    {
        AppPaths.EnsureCreated();
        Process.Start(new ProcessStartInfo(Shell.ExplorerPath) { ArgumentList = { AppPaths.DataDirectory }, UseShellExecute = false })?.Dispose();
    }

    private async void Buy_Click(object sender, RoutedEventArgs e) => await PremiumFlow.ShowUpgradeAsync(_services.License);

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        RestoreButton.IsEnabled = false;
        try
        {
            await PremiumFlow.RestoreAsync(_services.License);
        }
        finally
        {
            RestoreButton.IsEnabled = true;
        }
    }

    private static string Version()
    {
        try
        {
            var v = Windows.ApplicationModel.Package.Current.Id.Version;
            return $"{v.Major}.{v.Minor}.{v.Build}";
        }
        catch (InvalidOperationException)
        {
            return Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
        }
    }

#if SPACEFUL_DEV_LICENSING
    private void SetupDeveloperSection()
    {
        if (_services.StoreGateway is not Licensing.Development.DevelopmentStoreGateway dev)
        {
            return;
        }

        DeveloperSection.Visibility = Visibility.Visible;
        if (ScenarioBox.Items.Count == 0)
        {
            foreach (var scenario in Enum.GetValues<Licensing.Development.DevScenario>())
            {
                ScenarioBox.Items.Add(scenario.ToString());
            }
        }

        ScenarioBox.SelectedIndex = (int)dev.Scenario;
    }

    private void ScenarioBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_services.StoreGateway is Licensing.Development.DevelopmentStoreGateway dev && ScenarioBox.SelectedIndex >= 0)
        {
            dev.Scenario = (Licensing.Development.DevScenario)ScenarioBox.SelectedIndex;
        }
    }

    private async void ResetDev_Click(object sender, RoutedEventArgs e)
    {
        if (_services.StoreGateway is Licensing.Development.DevelopmentStoreGateway dev)
        {
            dev.Scenario = Licensing.Development.DevScenario.PurchaseSucceeds;
            ScenarioBox.SelectedIndex = 0;
            dev.Reset();
            await _services.License.RefreshAsync();
        }
    }
#else
    private void SetupDeveloperSection()
    {
    }

    private void ScenarioBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
    }

    private void ResetDev_Click(object sender, RoutedEventArgs e)
    {
    }
#endif
}
