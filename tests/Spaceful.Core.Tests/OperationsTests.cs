using Spaceful.Core.Duplicates;
using Spaceful.Core.FileSystem;
using Spaceful.Core.Operations;

namespace Spaceful.Core.Tests;

/// <summary>Records what would be recycled, and actually deletes inside the temp tree only.</summary>
internal sealed class FakeRecycleBin(string allowedRoot) : IRecycleBin
{
    public List<string> Recycled { get; } = [];

    public string? FailWith { get; set; }

    public string? Recycle(string path)
    {
        Assert.True(PathSafety.IsStrictlyWithin(path, allowedRoot), "Test attempted to delete outside its temp tree");
        if (FailWith is not null)
        {
            return FailWith;
        }

        Recycled.Add(path);
        File.Delete(path);
        return null;
    }
}

public class FileOperationServiceTests
{
    [Fact]
    public void Recycles_valid_files_and_reports_bytes()
    {
        using var t = new TempTree();
        string a = t.File("a.bin", 1234);
        var bin = new FakeRecycleBin(t.Root);
        var service = new FileOperationService(bin, t.Protection());

        var report = service.Recycle([a], null);

        Assert.True(report.AllSucceeded);
        Assert.Equal(1234, report.BytesRecovered);
        Assert.False(File.Exists(a));
    }

    [Fact]
    public void Refuses_protected_locations_drive_roots_and_missing_files()
    {
        using var t = new TempTree();
        string guarded = t.File(@"guarded\keep.bin", 10);
        var bin = new FakeRecycleBin(t.Root);
        var service = new FileOperationService(bin, t.Protection(t.Path_("guarded")));

        var report = service.Recycle([guarded, @"C:\", t.Path_("missing.bin"), "relative.txt"], null);

        Assert.Empty(bin.Recycled);
        Assert.Equal(4, report.Failed.Count);
        Assert.True(File.Exists(guarded));
    }

    [Fact]
    public void Refuses_system_files()
    {
        using var t = new TempTree();
        string sys = t.File("sys.bin", 10);
        File.SetAttributes(sys, FileAttributes.System);
        var bin = new FakeRecycleBin(t.Root);
        var report = new FileOperationService(bin, t.Protection()).Recycle([sys], null);
        Assert.Contains("system", Assert.Single(report.Failed).Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(bin.Recycled);
    }

    [Fact]
    public void Refuses_files_changed_since_scan()
    {
        using var t = new TempTree();
        string path = t.File("changing.bin", 100);
        var expected = new ExpectedFileState(path, 100, File.GetLastWriteTimeUtc(path));
        File.WriteAllBytes(path, new byte[150]); // changed after the scan

        var bin = new FakeRecycleBin(t.Root);
        var report = new FileOperationService(bin, t.Protection())
            .Recycle([path], new Dictionary<string, ExpectedFileState> { [path] = expected });

        Assert.Contains("changed", Assert.Single(report.Failed).Reason, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void Reports_recycle_bin_errors_per_file()
    {
        using var t = new TempTree();
        string a = t.File("locked.bin", 10);
        var bin = new FakeRecycleBin(t.Root) { FailWith = "The file is open in another app." };
        var report = new FileOperationService(bin, t.Protection()).Recycle([a], null);
        Assert.Equal("The file is open in another app.", Assert.Single(report.Failed).Reason);
        Assert.True(File.Exists(a));
    }

    [Fact]
    public void Duplicate_selection_must_keep_one_copy_per_group()
    {
        var group = new DuplicateGroup
        {
            Hash = "H",
            Size = 10,
            Files =
            [
                new DuplicateFile { Path = @"C:\x\a.bin", LastWriteUtc = DateTime.UtcNow },
                new DuplicateFile { Path = @"C:\y\a.bin", LastWriteUtc = DateTime.UtcNow },
            ],
        };

        Assert.Null(FileOperationService.ValidateDuplicateSelection([group], new HashSet<string> { @"C:\x\a.bin" }));
        Assert.NotNull(FileOperationService.ValidateDuplicateSelection([group], new HashSet<string> { @"C:\x\a.bin", @"C:\y\a.bin" }));
    }

    [Fact]
    public void Network_paths_have_no_recycle_bin()
    {
        Assert.False(FileOperationService.HasRecycleBin(@"\\server\share\file.txt"));
    }

    /// <summary>
    /// Exercises the real Windows Recycle Bin. Opt-in (set SPACEFUL_RUN_RECYCLE_TESTS=1) because it
    /// leaves a tiny test file in the current user's Recycle Bin.
    /// </summary>
    [Fact]
    public void Real_recycle_bin_round_trip()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("SPACEFUL_RUN_RECYCLE_TESTS") == "1", "Set SPACEFUL_RUN_RECYCLE_TESTS=1 to run.");
        using var t = new TempTree();
        string path = t.Text("spaceful-recycle-test.txt", "safe to delete");
        Assert.Null(new ShellRecycleBin().Recycle(path));
        Assert.False(File.Exists(path));
    }
}
