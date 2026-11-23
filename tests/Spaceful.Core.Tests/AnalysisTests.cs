using System.Security.AccessControl;
using System.Security.Principal;
using Spaceful.Core.Analysis;
using Spaceful.Core.FileSystem;
using Spaceful.Core.LargeFiles;
using Spaceful.Core.Scanning;

namespace Spaceful.Core.Tests;

public class StorageAnalyzerTests
{
    private static AnalysisResult Analyze(string root, CancellationToken ct = default) =>
        StorageAnalyzer.Analyze(root, new AnalysisOptions(), null, PauseToken.None, ct);

    [Fact]
    public void Computes_exact_totals_and_tree()
    {
        using var t = new TempTree();
        t.File(@"a.txt", 100);
        t.File(@"photos\one.jpg", 1000);
        t.File(@"photos\two.png", 2000);
        t.File(@"photos\2024\three.jpg", 4000);
        t.File(@"video\clip.mp4", 8000);
        t.Dir(@"empty");

        var r = Analyze(t.Root);

        Assert.Equal(15_100, r.TotalBytes);
        Assert.Equal(5, r.FileCount);
        Assert.Equal(4, r.FolderCount); // photos, photos\2024, video, empty
        Assert.Equal(0, r.UnreadableFolderCount);

        var photos = r.Root.Children.Single(c => c.Name == "photos");
        Assert.Equal(7000, photos.Size);
        Assert.Equal(3, photos.FileCount);
        Assert.Equal(1, photos.FolderCount);
        Assert.Equal(3000, photos.DirectFileBytes);

        // Children are sorted largest first.
        Assert.Equal(["video", "photos", "empty"], r.Root.Children.Select(c => c.Name));

        Assert.Equal(7000, r.BytesFor(FileCategory.Images));
        Assert.Equal(8000, r.BytesFor(FileCategory.Video));
        Assert.Equal(100, r.BytesFor(FileCategory.Documents));
        Assert.Equal(r.TotalBytes, r.Categories.Sum(c => c.Bytes));

        Assert.Equal("clip.mp4", r.LargestFiles[0].Name);
        Assert.Equal(Path.Combine(t.Root, "video", "clip.mp4"), r.LargestFiles[0].FullPath, ignoreCase: true);

        var largestFolders = r.GetLargestFolders(2);
        Assert.Equal(["video", "photos"], largestFolders.Select(f => f.Name));
    }

    [Fact]
    public void Does_not_follow_junction_loops()
    {
        using var t = new TempTree();
        t.File(@"data\file.bin", 500);
        t.Junction(@"data\loop", t.Root); // points back up the tree
        t.Junction(@"elsewhere", t.Path_("data"));

        var r = Analyze(t.Root);

        Assert.Equal(500, r.TotalBytes); // counted once, never via the links
        Assert.Equal(1, r.FileCount);
        Assert.Equal(2, r.LinksSkipped);
    }

    [Fact]
    public void Reports_inaccessible_folders_and_continues()
    {
        using var t = new TempTree();
        t.File(@"ok\a.bin", 10);
        string locked = t.Dir("locked");
        t.File(@"locked\secret.bin", 999);

        var info = new DirectoryInfo(locked);
        var sid = WindowsIdentity.GetCurrent().User!;
        var security = info.GetAccessControl();
        var deny = new FileSystemAccessRule(sid, FileSystemRights.ListDirectory, AccessControlType.Deny);
        security.AddAccessRule(deny);
        info.SetAccessControl(security);
        try
        {
            var r = Analyze(t.Root);
            Assert.Equal(1, r.UnreadableFolderCount);
            Assert.Equal(10, r.TotalBytes);
            Assert.True(r.Root.Children.Single(c => c.Name == "locked").IsUnreadable);
            Assert.Contains(locked, r.UnreadableSamples, StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            security.RemoveAccessRule(deny);
            info.SetAccessControl(security);
        }
    }

    [Fact]
    public void Cancellation_stops_the_scan()
    {
        using var t = new TempTree();
        t.File("a.bin", 10);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => Analyze(t.Root, cts.Token));
    }

    [Fact]
    public async Task Async_scan_can_be_cancelled_while_paused()
    {
        using var t = new TempTree();
        for (int i = 0; i < 20; i++)
        {
            t.File($@"d{i}\f.bin", 10);
        }

        using var pause = new PauseTokenSource();
        using var cts = new CancellationTokenSource();
        pause.Pause();
        var task = new StorageAnalyzer().AnalyzeAsync(t.Root, new AnalysisOptions(), null, pause.Token, cts.Token);
        await Task.Delay(150, TestContext.Current.CancellationToken);
        Assert.False(task.IsCompleted); // blocked by pause
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }

    [Fact]
    public async Task Paused_scan_resumes_and_completes()
    {
        using var t = new TempTree();
        t.File(@"x\f.bin", 42);
        using var pause = new PauseTokenSource();
        pause.Pause();
        var task = new StorageAnalyzer().AnalyzeAsync(t.Root, new AnalysisOptions(), null, pause.Token, TestContext.Current.CancellationToken);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.False(task.IsCompleted);
        pause.Resume();
        var r = await task;
        Assert.Equal(42, r.TotalBytes);
    }

    [Fact]
    public async Task Rejects_invalid_and_missing_paths()
    {
        var analyzer = new StorageAnalyzer();
        await Assert.ThrowsAsync<ArgumentException>(() => analyzer.AnalyzeAsync("relative", new AnalysisOptions(), null, PauseToken.None, default));
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => analyzer.AnalyzeAsync(@"C:\definitely\not\here\" + Guid.NewGuid(), new AnalysisOptions(), null, PauseToken.None, default));
    }

    [Fact]
    public void Handles_a_large_directory()
    {
        using var t = new TempTree();
        for (int d = 0; d < 20; d++)
        {
            for (int f = 0; f < 250; f++)
            {
                t.File($@"dir{d}\file{f}.dat", 1 + f);
            }
        }

        var r = Analyze(t.Root);
        Assert.Equal(5000, r.FileCount);
        Assert.Equal(20L * Enumerable.Range(1, 250).Sum(), r.TotalBytes);
    }

    [Fact]
    public void Hidden_files_are_included_in_analysis_by_default()
    {
        using var t = new TempTree();
        string hidden = t.File("hidden.bin", 300);
        File.SetAttributes(hidden, FileAttributes.Hidden);
        Assert.Equal(300, Analyze(t.Root).TotalBytes);
    }
}

public class TreemapTests
{
    [Fact]
    public void Areas_are_proportional_and_within_bounds()
    {
        var items = new[] { ("a", 600L), ("b", 300L), ("c", 60L), ("d", 30L), ("e", 10L) };
        var bounds = new TreemapRect(0, 0, 400, 250);
        var layout = Treemap.Layout(items.Select(i => (i.Item1, i.Item2)), bounds);

        Assert.Equal(5, layout.Count);
        double total = items.Sum(i => i.Item2);
        foreach (var cell in layout)
        {
            double expected = bounds.Area * cell.Weight / total;
            Assert.InRange(cell.Bounds.Area, expected * 0.999, expected * 1.001);
            Assert.True(cell.Bounds.X >= -0.001 && cell.Bounds.Y >= -0.001);
            Assert.True(cell.Bounds.X + cell.Bounds.Width <= 400.001);
            Assert.True(cell.Bounds.Y + cell.Bounds.Height <= 250.001);
        }

        // No overlaps.
        for (int i = 0; i < layout.Count; i++)
        {
            for (int j = i + 1; j < layout.Count; j++)
            {
                var a = layout[i].Bounds;
                var b = layout[j].Bounds;
                double ox = Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X);
                double oy = Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y);
                Assert.False(ox > 0.01 && oy > 0.01, $"{layout[i].Item} overlaps {layout[j].Item}");
            }
        }
    }

    [Fact]
    public void Ignores_zero_weights_and_empty_bounds()
    {
        Assert.Empty(Treemap.Layout(new[] { ("a", 0L) }, new TreemapRect(0, 0, 10, 10)));
        Assert.Empty(Treemap.Layout(new[] { ("a", 5L) }, new TreemapRect(0, 0, 0, 10)));
    }
}

public class LargeFileFinderTests
{
    [Fact]
    public void Finds_files_at_or_above_threshold_largest_first()
    {
        using var t = new TempTree();
        t.File("small.txt", 100);
        t.File(@"a\big.iso", 5000);
        t.File(@"b\medium.mp4", 2000);
        t.File(@"b\edge.zip", 1000);

        var finder = new LargeFileFinder(t.Protection());
        var result = finder.Find([t.Root], new LargeFileOptions { Roots = [t.Root], MinimumSize = 1000 }, null, PauseToken.None, default);

        Assert.Equal(["big.iso", "medium.mp4", "edge.zip"], result.Files.Select(f => f.Name));
        Assert.Equal(FileCategory.Installers, result.Files[0].Category);
        Assert.Equal(4, result.FilesExamined);
        Assert.False(result.Truncated);
    }

    [Fact]
    public void Respects_max_results_and_exclusions()
    {
        using var t = new TempTree();
        for (int i = 1; i <= 10; i++)
        {
            t.File($"f{i}.bin", i * 100);
        }

        t.File(@"skip\huge.bin", 99_999);
        var finder = new LargeFileFinder(t.Protection());
        var result = finder.Find([t.Root], new LargeFileOptions { Roots = [t.Root], MinimumSize = 1, MaxResults = 3, Exclusions = [t.Path_("skip")] }, null, PauseToken.None, default);

        Assert.Equal(["f10.bin", "f9.bin", "f8.bin"], result.Files.Select(f => f.Name));
        Assert.True(result.Truncated);
    }
}

public class CategoryTests
{
    [Fact]
    public void Files_in_system_areas_count_as_apps_and_system()
    {
        using var t = new TempTree();
        t.File(@"Program Files\Tool\readme.pdf", 100);
        t.File(@"Users\me\report.pdf", 200);
        t.File(@"Games\data.pak", 300);

        var options = new AnalysisOptions { IsSystemArea = dir => dir.EndsWith("Program Files", StringComparison.OrdinalIgnoreCase) };
        var r = StorageAnalyzer.Analyze(t.Root, options, null, PauseToken.None, default);

        Assert.Equal(400, r.BytesFor(FileCategory.AppsAndSystem)); // the PDF in Program Files + game data
        Assert.Equal(200, r.BytesFor(FileCategory.Documents));
    }

    [Fact]
    public void Every_category_has_a_display_and_folder_name()
    {
        foreach (var c in FileCategories.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(FileCategories.DisplayName(c)));
            Assert.True(PathSafety.IsSafeName(FileCategories.FolderName(c)));
        }
    }
}
