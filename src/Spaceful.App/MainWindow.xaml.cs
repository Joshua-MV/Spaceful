using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Spaceful.App.Infrastructure;
using Spaceful.App.Views;
using Spaceful.Core.Licensing;
using Spaceful.Core.Settings;
using Windows.Graphics;
using Windows.System;

namespace Spaceful.App;

public sealed partial class MainWindow : Window
{
    private static readonly Dictionary<string, Type> Pages = new()
    {
        ["dashboard"] = typeof(DashboardPage),
        ["explorer"] = typeof(ExplorerPage),
        ["analyzer"] = typeof(AnalyzerPage),
        ["largefiles"] = typeof(LargeFilesPage),
        ["duplicates"] = typeof(DuplicatesPage),
        ["organise"] = typeof(OrganisePage),
        ["settings"] = typeof(SettingsPage),
    };

    private bool _suppressNavigation;

    public MainWindow()
    {
        InitializeComponent();
    }

    public void Initialize()
    {
        var services = App.Services;

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Spaceful.ico"));
        SystemBackdrop = new MicaBackdrop();

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = 760;
            presenter.PreferredMinimumHeight = 560;
        }

        RestoreWindowSize(services.Settings);
        ApplyTheme(services.Settings.Theme);
        RootGrid.ActualThemeChanged += (_, _) => UpdateCaptionButtons();
        RegisterShortcuts();

        DevBadge.Visibility = services.IsDevelopmentLicensing ? Visibility.Visible : Visibility.Collapsed;
#if DEBUG
        // Store screenshots are taken from a Debug build; hide the developer badge for them.
        if (Environment.GetEnvironmentVariable("SPACEFUL_SCREENSHOT_MODE") == "1")
        {
            DevBadge.Visibility = Visibility.Collapsed;
        }
#endif
        services.License.Changed += (_, snapshot) => DispatcherQueue.TryEnqueue(() => UpdateLicenseBadge(snapshot));
        UpdateLicenseBadge(services.License.Current);

        RootGrid.Loaded += async (_, _) =>
        {
            Dialogs.Root = RootGrid.XamlRoot;
            try
            {
                await services.License.RefreshAsync();
            }
            catch (OperationCanceledException)
            {
            }
        };

        Activated += (_, e) => Notifier.WindowIsActive = e.WindowActivationState != WindowActivationState.Deactivated;
        Closed += (_, _) =>
        {
            SaveWindowSize();
            Notifier.Shutdown();
        };
        Notifier.Initialize();

        Navigate(services.Settings.StartPage switch
        {
            StartPage.Explorer => "explorer",
            StartPage.Analyzer => "analyzer",
            _ => "dashboard",
        });
    }

    /// <summary>Navigates to a page by tag, optionally passing a parameter (e.g. a path).</summary>
    public void Navigate(string tag, object? parameter = null)
    {
        if (!Pages.TryGetValue(tag, out var type))
        {
            return;
        }

        if (ContentFrame.CurrentSourcePageType != type || parameter is not null)
        {
            ContentFrame.Navigate(type, parameter, new EntranceNavigationTransitionInfo());
        }

        _suppressNavigation = true;
        Nav.SelectedItem = Nav.MenuItems.Concat(Nav.FooterMenuItems)
            .OfType<NavigationViewItem>()
            .FirstOrDefault(i => (string)i.Tag == tag);
        _suppressNavigation = false;
    }

    public void ApplyTheme(ThemePreference preference)
    {
        var theme = preference switch
        {
            ThemePreference.Light => ElementTheme.Light,
            ThemePreference.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
        RootGrid.RequestedTheme = theme;
        Dialogs.Theme = theme;
        UpdateCaptionButtons();
    }

    private void UpdateCaptionButtons()
    {
        bool dark = RootGrid.ActualTheme == ElementTheme.Dark;
        var bar = AppWindow.TitleBar;
        bar.ButtonBackgroundColor = Colors.Transparent;
        bar.ButtonInactiveBackgroundColor = Colors.Transparent;
        bar.ButtonForegroundColor = dark ? Colors.White : Colors.Black;
        bar.ButtonInactiveForegroundColor = dark ? Windows.UI.Color.FromArgb(255, 0x8A, 0x88, 0x84) : Windows.UI.Color.FromArgb(255, 0x8E, 0x8A, 0x83);
        bar.ButtonHoverBackgroundColor = dark ? Windows.UI.Color.FromArgb(24, 255, 255, 255) : Windows.UI.Color.FromArgb(18, 0, 0, 0);
        bar.ButtonHoverForegroundColor = dark ? Colors.White : Colors.Black;
        bar.ButtonPressedBackgroundColor = dark ? Windows.UI.Color.FromArgb(36, 255, 255, 255) : Windows.UI.Color.FromArgb(28, 0, 0, 0);
    }

    private void UpdateLicenseBadge(LicenseSnapshot snapshot)
    {
        if (snapshot.IsPremium)
        {
            LicenseText.Text = "Premium";
            LicenseText.Style = (Style)Application.Current.Resources["SpacefulPillAccentTextStyle"];
            ToolTipService.SetToolTip(LicenseButton, "Spaceful Premium is active");
        }
        else
        {
            LicenseText.Text = "Free · Upgrade";
            LicenseText.Style = (Style)Application.Current.Resources["SpacefulPillTextStyle"];
            ToolTipService.SetToolTip(LicenseButton, "See what Spaceful Premium adds");
        }

        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(LicenseButton, $"Licence: {LicenseText.Text}");
    }

    private async void LicenseButton_Click(object sender, RoutedEventArgs e)
    {
        if (App.Services.License.Current.IsPremium)
        {
            Navigate("settings");
            return;
        }

        await PremiumFlow.ShowUpgradeAsync(App.Services.License);
    }

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_suppressNavigation || args.SelectedItemContainer?.Tag is not string tag)
        {
            return;
        }

        Navigate(tag);
    }

    private void RegisterShortcuts()
    {
        void Add(VirtualKey key, string tag)
        {
            var accelerator = new KeyboardAccelerator { Key = key, Modifiers = VirtualKeyModifiers.Control };
            accelerator.Invoked += (_, e) =>
            {
                Navigate(tag);
                e.Handled = true;
            };
            RootGrid.KeyboardAccelerators.Add(accelerator);
        }

        Add(VirtualKey.Number1, "dashboard");
        Add(VirtualKey.Number2, "explorer");
        Add(VirtualKey.Number3, "analyzer");
        Add(VirtualKey.Number4, "largefiles");
        Add(VirtualKey.Number5, "duplicates");
        Add(VirtualKey.Number6, "organise");
        Add((VirtualKey)188, "settings"); // Ctrl+, (VK_OEM_COMMA)
        RootGrid.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
    }

    private void RestoreWindowSize(AppSettings settings)
    {
        double scale = GetDpiScale();
        int width = settings.RememberWindowSize && settings.WindowWidth > 0 ? settings.WindowWidth : (int)(1280 * scale);
        int height = settings.RememberWindowSize && settings.WindowHeight > 0 ? settings.WindowHeight : (int)(820 * scale);

        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        width = Math.Min(width, area.Width);
        height = Math.Min(height, area.Height);
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
    }

    private void SaveWindowSize()
    {
        var settings = App.Services.Settings;
        if (!settings.RememberWindowSize || AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized or OverlappedPresenterState.Minimized })
        {
            return;
        }

        settings.WindowWidth = AppWindow.Size.Width;
        settings.WindowHeight = AppWindow.Size.Height;
        App.Services.SaveSettings();
    }

    private double GetDpiScale()
    {
        try
        {
            return GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        }
        catch (EntryPointNotFoundException)
        {
            return 1.0;
        }
    }

    [System.Runtime.InteropServices.LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(IntPtr hwnd);
}
