namespace Spaceful.Core.FileSystem;

/// <summary>
/// Where Spaceful keeps its own data. When running as an MSIX package, Windows redirects
/// writes under %LOCALAPPDATA% into the package's private storage, so uninstalling removes it.
/// </summary>
public static class AppPaths
{
    private static string? _override;

    public static string DataDirectory =>
        _override ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Spaceful");

    public static string DatabasePath => Path.Combine(DataDirectory, "spaceful.db");

    public static string SettingsPath => Path.Combine(DataDirectory, "settings.json");

    public static string LogDirectory => Path.Combine(DataDirectory, "logs");

    /// <summary>Test hook: redirects all app data to a temporary directory.</summary>
    internal static void OverrideForTests(string? directory) => _override = directory;

    /// <summary>
    /// Redirects app data to another folder. Only called by Debug builds of the app (for isolated
    /// end-to-end tests); Release builds never call it.
    /// </summary>
    public static void UseDirectoryForDevelopment(string directory)
    {
        if (PathSafety.TryNormalize(directory, out var normalized))
        {
            _override = normalized;
        }
    }

    public static void EnsureCreated()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(LogDirectory);
    }
}
