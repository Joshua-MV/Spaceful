using System.Text.Json;
using System.Text.Json.Serialization;
using Spaceful.Core.Diagnostics;
using Spaceful.Core.Formatting;
using Spaceful.Core.FileSystem;

namespace Spaceful.Core.Settings;

public enum ThemePreference
{
    System,
    Light,
    Dark,
}

public enum StartPage
{
    Dashboard,
    Explorer,
    Analyzer,
}

/// <summary>
/// User preferences. Deliberately contains nothing security-relevant: licence state is never
/// stored here (or anywhere on disk), so editing this file cannot unlock anything.
/// </summary>
public sealed class AppSettings
{
    public int SchemaVersion { get; set; } = 1;

    public ThemePreference Theme { get; set; } = ThemePreference.System;

    public SizeUnitSystem SizeUnits { get; set; } = SizeUnitSystem.Binary;

    public List<string> DefaultScanLocations { get; set; } = [];

    public List<string> ScanExclusions { get; set; } = [];

    public bool IncludeHiddenFiles { get; set; }

    public StartPage StartPage { get; set; } = StartPage.Dashboard;

    public bool RememberWindowSize { get; set; } = true;

    public int WindowWidth { get; set; }

    public int WindowHeight { get; set; }

    public bool NotifyWhenScanCompletes { get; set; } = true;

    public bool RememberHistory { get; set; } = true;

    public int LargeFileThresholdMb { get; set; } = 500;

    public int StaleFileDays { get; set; } = 365;

    /// <summary>Clamps values and drops invalid paths so a hand-edited or damaged file can't misbehave.</summary>
    public AppSettings Sanitize()
    {
        if (!Enum.IsDefined(Theme)) Theme = ThemePreference.System;
        if (!Enum.IsDefined(SizeUnits)) SizeUnits = SizeUnitSystem.Binary;
        if (!Enum.IsDefined(StartPage)) StartPage = StartPage.Dashboard;
        DefaultScanLocations = CleanPaths(DefaultScanLocations);
        ScanExclusions = CleanPaths(ScanExclusions);
        LargeFileThresholdMb = Math.Clamp(LargeFileThresholdMb, 1, 1024 * 1024);
        StaleFileDays = Math.Clamp(StaleFileDays, 30, 3650);
        WindowWidth = WindowWidth is >= 640 and <= 10000 ? WindowWidth : 0;
        WindowHeight = WindowHeight is >= 480 and <= 10000 ? WindowHeight : 0;
        return this;
    }

    private static List<string> CleanPaths(List<string>? paths) =>
        (paths ?? [])
            .Select(p => PathSafety.TryNormalize(p, out var n) ? n : null)
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(50)
            .ToList();
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;

/// <summary>Loads and atomically saves <see cref="AppSettings"/> as JSON.</summary>
public sealed class SettingsStore
{
    private readonly string _path;
    private readonly Lock _gate = new();

    public SettingsStore(string path) => _path = path;

    public AppSettings Load()
    {
        lock (_gate)
        {
            if (!File.Exists(_path))
            {
                return new AppSettings();
            }

            try
            {
                var info = new FileInfo(_path);
                if (info.Length > 1024 * 1024)
                {
                    throw new InvalidDataException("Settings file is implausibly large.");
                }

                string json = File.ReadAllText(_path);
                var settings = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.AppSettings);
                return (settings ?? new AppSettings()).Sanitize();
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                Log.Error("settings-load", ex);
                TryBackupCorrupt();
                return new AppSettings();
            }
        }
    }

    public void Save(AppSettings settings)
    {
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                string temp = _path + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(settings, SettingsJsonContext.Default.AppSettings));
                File.Move(temp, _path, overwrite: true); // atomic replace on NTFS
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Error("settings-save", ex);
            }
        }
    }

    private void TryBackupCorrupt()
    {
        try
        {
            File.Move(_path, _path + ".corrupt", overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("settings-backup", ex);
        }
    }
}
