using Microsoft.UI.Xaml;
using Spaceful.App.Infrastructure;
using Spaceful.Core.Diagnostics;

namespace Spaceful.App;

public partial class App : Application
{
    private MainWindow? _window;

    public App()
    {
        InitializeComponent();
        UnhandledException += OnUnhandledException;
    }

    /// <summary>The composition root, available once the main window exists.</summary>
    public static AppServices Services { get; private set; } = null!;

    public static MainWindow MainWindow => ((App)Current)._window!;

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
#if DEBUG
        // End-to-end tests run against an isolated data folder so they never touch real history or settings.
        if (Environment.GetEnvironmentVariable("SPACEFUL_DATA_DIR") is { Length: > 0 } dataDir)
        {
            Spaceful.Core.FileSystem.AppPaths.UseDirectoryForDevelopment(dataDir);
        }
#endif
        _window = new MainWindow();
        Services = new AppServices(() => WinRT.Interop.WindowNative.GetWindowHandle(_window));
        _window.Initialize();
        _window.Activate();
    }

    private static void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        // Record the type only (no message or stack, which may contain paths) and keep running
        // where it is safe to do so. Scans and file operations handle their own errors.
        Log.Error("unhandled", e.Exception);
#if DEBUG
        // Developer builds only: full detail to diagnose crashes. Release builds never record this.
        Log.Info("unhandled-debug", e.Exception.ToString().Replace(Environment.NewLine, " | "));
#endif
        e.Handled = true;
    }
}
