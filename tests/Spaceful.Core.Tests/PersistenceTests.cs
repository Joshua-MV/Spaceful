using Spaceful.Core.Data;
using Spaceful.Core.FileSystem;
using Spaceful.Core.Formatting;
using Spaceful.Core.Settings;

namespace Spaceful.Core.Tests;

public class DatabaseTests
{
    [Fact]
    public void Stores_and_reads_history_with_awkward_paths()
    {
        using var t = new TempTree();
        using var db = SpacefulDatabase.Open(t.Path_("spaceful.db"));
        var history = new HistoryRepository(db);
        string tricky = t.Dir("it's a \"test\"; DROP TABLE x;--".Replace("\"", string.Empty));

        history.AddAnalysis(tricky, 1234, 5, 2, new Dictionary<FileCategory, long> { [FileCategory.Images] = 1000, [FileCategory.Other] = 234 });
        history.AddRecentLocation(tricky);

        var latest = Assert.Single(history.GetRecentAnalyses());
        Assert.Equal(tricky, latest.Path, ignoreCase: true);
        Assert.Equal(1000, latest.Categories[FileCategory.Images]);
        Assert.Equal(0, latest.Categories[FileCategory.Video]);
        Assert.Single(history.GetRecentLocations());
        Assert.NotNull(history.GetLatestForPath(tricky));

        history.Clear();
        Assert.Empty(history.GetRecentAnalyses());
        Assert.Empty(history.GetRecentLocations());
    }

    [Fact]
    public void History_can_be_disabled()
    {
        using var db = SpacefulDatabase.OpenInMemory();
        var history = new HistoryRepository(db) { Enabled = false };
        history.AddRecentLocation(@"C:\Temp");
        Assert.Empty(history.GetRecentLocations());
    }

    [Fact]
    public void Recovers_from_a_corrupted_database()
    {
        using var t = new TempTree();
        string path = t.Path_("spaceful.db");
        File.WriteAllBytes(path, System.Text.Encoding.ASCII.GetBytes("this is definitely not a sqlite database file, just garbage bytes......"));

        using var db = SpacefulDatabase.Open(path);

        Assert.True(db.WasRecovered);
        Assert.NotEmpty(Directory.GetFiles(t.Root, "spaceful.db.corrupt-*"));
        var history = new HistoryRepository(db);
        history.AddRecentLocation(t.Root);
        Assert.Single(history.GetRecentLocations());
    }

    [Fact]
    public void Reopening_keeps_data()
    {
        using var t = new TempTree();
        string path = t.Path_("spaceful.db");
        using (var db = SpacefulDatabase.Open(path))
        {
            new HistoryRepository(db).AddRecentLocation(t.Root);
        }

        using var again = SpacefulDatabase.Open(path);
        Assert.False(again.WasRecovered);
        Assert.Single(new HistoryRepository(again).GetRecentLocations());
    }

    [Fact]
    public void Decodes_malformed_category_data_safely()
    {
        var decoded = HistoryRepository.DecodeCategories("12,abc,-5");
        Assert.Equal(12, decoded[FileCategory.Documents]);
        Assert.Equal(0, decoded[FileCategory.Images]);
        Assert.Equal(0, decoded[FileCategory.Video]);
        Assert.Equal(FileCategories.All.Count, decoded.Count);
    }
}

public class SettingsStoreTests
{
    [Fact]
    public void Round_trips_settings()
    {
        using var t = new TempTree();
        var store = new SettingsStore(t.Path_("settings.json"));
        var s = new AppSettings { Theme = ThemePreference.Dark, SizeUnits = SizeUnitSystem.Decimal, ScanExclusions = [t.Root] };
        store.Save(s);

        var loaded = store.Load();
        Assert.Equal(ThemePreference.Dark, loaded.Theme);
        Assert.Equal(SizeUnitSystem.Decimal, loaded.SizeUnits);
        Assert.Equal([t.Root], loaded.ScanExclusions);
    }

    [Fact]
    public void Corrupt_settings_fall_back_to_defaults_and_are_backed_up()
    {
        using var t = new TempTree();
        string path = t.Text("settings.json", "{ not json at all");
        var loaded = new SettingsStore(path).Load();
        Assert.Equal(ThemePreference.System, loaded.Theme);
        Assert.True(File.Exists(path + ".corrupt"));
    }

    [Fact]
    public void Sanitize_clamps_values_and_drops_bad_paths()
    {
        using var t = new TempTree();
        string path = t.Text("settings.json", """
            { "Theme": "Dark", "StaleFileDays": 5, "LargeFileThresholdMb": -3,
              "ScanExclusions": ["relative\\path", "\\\\.\\PhysicalDrive0", "C:\\Valid", "c:\\valid\\"],
              "WindowWidth": 99999 }
            """);
        var s = new SettingsStore(path).Load();
        Assert.Equal(30, s.StaleFileDays);
        Assert.Equal(1, s.LargeFileThresholdMb);
        Assert.Equal([@"C:\Valid"], s.ScanExclusions);
        Assert.Equal(0, s.WindowWidth);
    }

    [Fact]
    public void Settings_contain_no_licence_state()
    {
        var names = typeof(AppSettings).GetProperties().Select(p => p.Name.ToLowerInvariant());
        Assert.DoesNotContain(names, n => n.Contains("premium") || n.Contains("licen") || n.Contains("purchase"));
    }
}

public class ByteSizeTests
{
    [Theory]
    [InlineData(0, "0 bytes")]
    [InlineData(1, "1 byte")]
    [InlineData(1023, "1,023 bytes")]
    [InlineData(1024, "1.00 KB")]
    [InlineData(1536, "1.50 KB")]
    [InlineData(10L * 1024 * 1024, "10.0 MB")]
    [InlineData(500L * 1024 * 1024 * 1024, "500 GB")]
    public void Formats_binary(long bytes, string expected)
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-GB");
        try
        {
            Assert.Equal(expected, ByteSize.Format(bytes, SizeUnitSystem.Binary));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void Formats_decimal()
    {
        Assert.StartsWith("1", ByteSize.Format(1000, SizeUnitSystem.Decimal));
        Assert.EndsWith("KB", ByteSize.Format(1000, SizeUnitSystem.Decimal));
        Assert.Equal("—", ByteSize.Format(-1, SizeUnitSystem.Decimal));
    }
}
