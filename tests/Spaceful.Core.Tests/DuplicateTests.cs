using Spaceful.Core.Duplicates;
using Spaceful.Core.FileSystem;
using Spaceful.Core.Scanning;

namespace Spaceful.Core.Tests;

public class FileHasherTests
{
    [Fact]
    public void Sha256_matches_known_vector()
    {
        using var t = new TempTree();
        string path = t.Text("abc.txt", "abc");
        Assert.Equal("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD", FileHasher.HashAll(path));
    }

    [Fact]
    public void Partial_hash_reads_only_the_prefix()
    {
        using var t = new TempTree();
        var a = new byte[200_000];
        var b = new byte[200_000];
        b[^1] = 1; // differs only at the very end
        string pa = t.File("a.bin", a);
        string pb = t.File("b.bin", b);

        Assert.Equal(
            FileHasher.Hash(pa, FileHasher.PartialHashBytes, PauseToken.None, default).Hash,
            FileHasher.Hash(pb, FileHasher.PartialHashBytes, PauseToken.None, default).Hash);
        Assert.NotEqual(FileHasher.HashAll(pa), FileHasher.HashAll(pb));
    }

    [Fact]
    public void Hashing_a_file_locked_by_another_writer_still_works_for_readers()
    {
        using var t = new TempTree();
        string path = t.File("open.bin", 1000);
        using var holder = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        Assert.NotNull(FileHasher.HashAll(path));
    }
}

public class DuplicateFinderTests
{
    private static DuplicateScanResult Find(TempTree t, long minSize = 1, params string[] roots) =>
        new DuplicateFinder(t.Protection()).Find(
            roots.Length == 0 ? [t.Root] : roots,
            new DuplicateScanOptions { Roots = roots.Length == 0 ? [t.Root] : roots, MinimumSize = minSize },
            null, PauseToken.None, default);

    [Fact]
    public void Groups_identical_content_regardless_of_name()
    {
        using var t = new TempTree();
        var content = "The same bytes in three places"u8.ToArray();
        t.File(@"a\report.pdf", content);
        t.File(@"b\copy of report.pdf", content);
        t.File(@"c\totally-different-name.bin", content);
        t.Text(@"d\unique.txt", "something else entirely....");

        var r = Find(t);

        var group = Assert.Single(r.Groups);
        Assert.Equal(3, group.Files.Count);
        Assert.Equal(content.Length * 2, group.ReclaimableBytes);
        Assert.Equal(2, r.DuplicateFileCount);
    }

    [Fact]
    public void Same_name_different_content_is_not_a_duplicate()
    {
        using var t = new TempTree();
        t.Text(@"one\notes.txt", "version one");
        t.Text(@"two\notes.txt", "version two");
        Assert.Empty(Find(t).Groups);
    }

    [Fact]
    public void Same_size_different_content_is_not_a_duplicate()
    {
        using var t = new TempTree();
        t.File("x.bin", 5000, 0x01);
        t.File("y.bin", 5000, 0x02);
        Assert.Empty(Find(t).Groups);
    }

    [Fact]
    public void Large_files_differing_after_partial_hash_region_are_not_duplicates()
    {
        using var t = new TempTree();
        var a = new byte[300_000];
        var b = new byte[300_000];
        b[250_000] = 9;
        t.File("a.bin", a);
        t.File("b.bin", b);
        t.File("c.bin", (byte[])a.Clone());

        var group = Assert.Single(Find(t).Groups);
        Assert.Equal(["a.bin", "c.bin"], group.Files.Select(f => f.Name));
    }

    [Fact]
    public void Hard_links_to_one_file_are_not_reported_as_duplicates()
    {
        using var t = new TempTree();
        string original = t.File("original.bin", 4096, 0x33);
        string link = t.Path_("hardlink.bin");
        Assert.True(TestNative.CreateHardLink(link, original, IntPtr.Zero));

        Assert.Empty(Find(t).Groups);
    }

    [Fact]
    public void Empty_files_and_files_below_minimum_are_ignored()
    {
        using var t = new TempTree();
        t.File("e1", 0);
        t.File("e2", 0);
        t.File("s1", 10);
        t.File("s2", 10);
        Assert.Empty(Find(t, minSize: 11).Groups);
        Assert.Single(Find(t, minSize: 1).Groups); // the 10-byte pair; zero-byte files never count
    }

    [Fact]
    public void Overlapping_roots_do_not_double_count()
    {
        using var t = new TempTree();
        t.File(@"x\a.bin", 100, 7);
        t.File(@"x\b.bin", 100, 7);
        var r = Find(t, 1, t.Root, t.Path_("x"));
        Assert.Equal(2, Assert.Single(r.Groups).Files.Count);
    }

    [Fact]
    public void Junctions_are_not_followed()
    {
        using var t = new TempTree();
        t.File(@"real\a.bin", 100, 7);
        t.Junction("alias", t.Path_("real"));
        Assert.Empty(Find(t).Groups);
    }

    [Fact]
    public void Protected_locations_are_skipped_by_default()
    {
        using var t = new TempTree();
        t.File(@"user\a.bin", 100, 7);
        t.File(@"system\a.bin", 100, 7);
        var finder = new DuplicateFinder(new ProtectedLocations([t.Path_("system")], [], []));
        var r = finder.Find([t.Root], new DuplicateScanOptions { Roots = [t.Root] }, null, PauseToken.None, default);
        Assert.Empty(r.Groups);
    }

    [Fact]
    public void Cancellation_is_honoured()
    {
        using var t = new TempTree();
        t.File("a.bin", 100, 7);
        t.File("b.bin", 100, 7);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() =>
            new DuplicateFinder(t.Protection()).Find([t.Root], new DuplicateScanOptions { Roots = [t.Root] }, null, PauseToken.None, cts.Token));
    }

    [Fact]
    public void Reports_progress_through_phases()
    {
        using var t = new TempTree();
        t.File("a.bin", 100, 7);
        t.File("b.bin", 100, 7);
        var phases = new List<ScanPhase>();
        var progress = new SyncProgress<ScanProgress>(p => phases.Add(p.Phase));
        new DuplicateFinder(t.Protection()).Find([t.Root], new DuplicateScanOptions { Roots = [t.Root] }, progress, PauseToken.None, default);
        Assert.Contains(ScanPhase.ComparingSizes, phases);
        Assert.Equal(ScanPhase.Finishing, phases[^1]);
    }

    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}

public class DependencyFolderTests
{
    [Fact]
    public void Clean_up_scans_skip_dependency_folders_by_default()
    {
        using var t = new TempTree();
        t.File(@"app\node_modules\lib\a.dll", 5000, 3);
        t.File(@"app2\node_modules\lib\a.dll", 5000, 3);
        t.File(@"repo\.git\objects\pack.bin", 5000, 4);
        t.File(@"copy\pack.bin", 5000, 4);

        var finder = new DuplicateFinder(t.Protection());
        Assert.Empty(finder.Find([t.Root], new DuplicateScanOptions { Roots = [t.Root] }, null, PauseToken.None, default).Groups);

        var all = finder.Find([t.Root], new DuplicateScanOptions { Roots = [t.Root], SkipDependencyFolders = false }, null, PauseToken.None, default);
        Assert.Equal(2, all.Groups.Count);

        var large = new Spaceful.Core.LargeFiles.LargeFileFinder(t.Protection())
            .Find([t.Root], new Spaceful.Core.LargeFiles.LargeFileOptions { Roots = [t.Root], MinimumSize = 1 }, null, PauseToken.None, default);
        Assert.Equal(["pack.bin"], large.Files.Select(f => f.Name));
    }

    [Theory]
    [InlineData(@"C:\code\app\node_modules", true)]
    [InlineData(@"C:\code\app\.git\", true)]
    [InlineData(@"C:\Users\me\Documents", false)]
    [InlineData(@"C:\Users\me\node_modules_backup", false)]
    public void Recognises_dependency_folders(string path, bool expected) =>
        Assert.Equal(expected, DependencyFolders.IsDependencyFolder(path));
}
