using Spaceful.Core.Data;
using Spaceful.Core.Organisation;

namespace Spaceful.Core.Tests;

public class OrganisationTests
{
    private static readonly DateTime Now = DateTime.UtcNow;

    private static void Age(string path, int days) => File.SetLastWriteTimeUtc(path, Now.AddDays(-days));

    [Fact]
    public void Group_by_type_plans_moves_into_category_folders()
    {
        using var t = new TempTree();
        Age(t.File("photo.jpg", 10), 5);
        Age(t.File("report.pdf", 10), 5);
        Age(t.File("archive.zip", 10), 5);
        Age(t.File("mystery.xyz", 10), 5);
        Age(t.File(@"sub\nested.jpg", 10), 5); // sub-folders are never touched

        var plan = new GroupByTypeRule().CreatePlan(t.Root, Now);

        var byName = plan.Moves.ToDictionary(m => m.FileName, m => m.DestinationFolderName);
        Assert.Equal(4, plan.Moves.Count);
        Assert.Equal("Images", byName["photo.jpg"]);
        Assert.Equal("Documents", byName["report.pdf"]);
        Assert.Equal("Archives", byName["archive.zip"]);
        Assert.Equal("Other files", byName["mystery.xyz"]);
        Assert.All(plan.Moves, m => Assert.StartsWith(t.Root, m.Destination, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Never_plans_overwrites()
    {
        using var t = new TempTree();
        Age(t.File("pic.png", 10), 5);
        Age(t.File(@"Images\pic.png", 99), 5); // already exists at destination

        var move = Assert.Single(new ImagesInDownloadsRule().CreatePlan(t.Root, Now).Moves);
        Assert.Equal("pic (2).png", Path.GetFileName(move.Destination));
        Assert.True(move.IsRenamed);
    }

    [Fact]
    public void Skips_partial_downloads_recent_hidden_and_system_files()
    {
        using var t = new TempTree();
        Age(t.File("big.iso.crdownload", 10), 5);
        t.File("just-now.jpg", 10); // modified seconds ago
        string hidden = t.File("hidden.jpg", 10);
        Age(hidden, 5);
        File.SetAttributes(hidden, FileAttributes.Hidden);
        Age(t.File("~$lockfile.docx", 10), 5);

        Assert.Empty(new GroupByTypeRule().CreatePlan(t.Root, Now).Moves);
    }

    [Fact]
    public void Old_installers_rule_uses_age()
    {
        using var t = new TempTree();
        Age(t.File("old-setup.exe", 10), 90);
        Age(t.File("new-setup.msi", 10), 3);
        var move = Assert.Single(new OldInstallersRule().CreatePlan(t.Root, Now).Moves);
        Assert.Equal("old-setup.exe", move.FileName);
        Assert.Equal("Old installers", move.DestinationFolderName);
    }

    [Fact]
    public void Stale_rule_respects_days()
    {
        using var t = new TempTree();
        Age(t.File("ancient.txt", 10), 800);
        Age(t.File("recent.txt", 10), 100);
        var plan = new StaleFilesRule { Days = 365 }.CreatePlan(t.Root, Now);
        Assert.Equal("ancient.txt", Assert.Single(plan.Moves).FileName);
    }

    [Fact]
    public void Apply_then_undo_restores_everything()
    {
        using var t = new TempTree();
        string a = t.File("a.jpg", 10);
        string b = t.File("b.pdf", 20);
        Age(a, 5);
        Age(b, 5);

        using var db = SpacefulDatabase.OpenInMemory();
        var executor = new OrganisationExecutor(db, t.Protection());
        var plan = new GroupByTypeRule().CreatePlan(t.Root, Now);

        var applied = executor.Apply(plan, plan.Moves);
        Assert.Equal(2, applied.Moved);
        Assert.False(File.Exists(a));
        Assert.True(File.Exists(t.Path_("Images", "a.jpg")));
        Assert.Single(executor.GetHistory());

        var undone = executor.Undo(applied.BatchId);
        Assert.Equal(2, undone.Restored);
        Assert.Empty(undone.Failed);
        Assert.True(File.Exists(a));
        Assert.True(File.Exists(b));
        Assert.False(Directory.Exists(t.Path_("Images"))); // created folders removed when empty
        Assert.Empty(executor.GetHistory());
    }

    [Fact]
    public void Apply_does_not_overwrite_a_file_that_appeared_after_planning()
    {
        using var t = new TempTree();
        string a = t.File("a.jpg", 10);
        Age(a, 5);
        using var db = SpacefulDatabase.OpenInMemory();
        var executor = new OrganisationExecutor(db, t.Protection());
        var plan = new GroupByTypeRule().CreatePlan(t.Root, Now);

        string intruder = t.File(@"Images\a.jpg", 77);
        var applied = executor.Apply(plan, plan.Moves);

        Assert.Equal(0, applied.Moved);
        Assert.Single(applied.Failed);
        Assert.True(File.Exists(a));
        Assert.Equal(77, new FileInfo(intruder).Length);
    }

    [Fact]
    public void Undo_leaves_files_alone_when_original_name_is_taken()
    {
        using var t = new TempTree();
        string a = t.File("a.jpg", 10);
        Age(a, 5);
        using var db = SpacefulDatabase.OpenInMemory();
        var executor = new OrganisationExecutor(db, t.Protection());
        var plan = new GroupByTypeRule().CreatePlan(t.Root, Now);
        var applied = executor.Apply(plan, plan.Moves);

        t.File("a.jpg", 5); // user created a new file with the old name
        var undone = executor.Undo(applied.BatchId);

        Assert.Equal(0, undone.Restored);
        Assert.Single(undone.Failed);
        Assert.True(File.Exists(t.Path_("Images", "a.jpg")));
    }

    [Fact]
    public void Apply_refuses_moves_outside_the_plan_root()
    {
        using var t = new TempTree();
        string inside = t.Dir("inside");
        string outsideFile = t.File("outside.jpg", 10);
        Age(outsideFile, 5);
        using var db = SpacefulDatabase.OpenInMemory();
        var executor = new OrganisationExecutor(db, t.Protection());

        var forged = new OrganisationPlan
        {
            RuleId = "x",
            RuleTitle = "x",
            Root = inside,
            Moves = [new PlannedMove { Source = outsideFile, Destination = Path.Combine(inside, "..", "stolen.jpg"), Size = 10, LastWriteUtc = Now }],
        };

        Assert.Equal(0, executor.Apply(forged, forged.Moves).Moved);
        Assert.True(File.Exists(outsideFile));
    }

    [Fact]
    public void Apply_refuses_protected_roots()
    {
        using var t = new TempTree();
        using var db = SpacefulDatabase.OpenInMemory();
        var executor = new OrganisationExecutor(db, t.Protection(t.Root));
        var plan = new OrganisationPlan { RuleId = "x", RuleTitle = "x", Root = t.Root, Moves = [] };
        Assert.Throws<InvalidOperationException>(() => executor.Apply(plan, plan.Moves));
    }
}
