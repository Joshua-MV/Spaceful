using Spaceful.Core.FileSystem;

namespace Spaceful.Core.Organisation;

/// <summary>One proposed move. Nothing happens until the user reviews and applies the plan.</summary>
public sealed class PlannedMove
{
    public required string Source { get; init; }

    public required string Destination { get; init; }

    public required long Size { get; init; }

    public required DateTime LastWriteUtc { get; init; }

    public string FileName => Path.GetFileName(Source);

    public string DestinationFolderName => Path.GetFileName(Path.GetDirectoryName(Destination)) ?? string.Empty;

    /// <summary>True when the destination name differs from the source name (to avoid overwriting).</summary>
    public bool IsRenamed => !string.Equals(Path.GetFileName(Source), Path.GetFileName(Destination), StringComparison.OrdinalIgnoreCase);
}

public sealed class OrganisationPlan
{
    public required string RuleId { get; init; }

    public required string RuleTitle { get; init; }

    public required string Root { get; init; }

    public required IReadOnlyList<PlannedMove> Moves { get; init; }

    public long TotalBytes => Moves.Sum(m => m.Size);
}

public enum RuleTarget
{
    /// <summary>The rule always works on the user's Downloads folder.</summary>
    Downloads,

    /// <summary>The user chooses the folder.</summary>
    ChosenFolder,
}

/// <summary>
/// A smart organisation rule. Rules only ever look at files directly inside the chosen folder
/// (not sub-folders), only propose moves into new sub-folders of that same folder, and never
/// overwrite: name clashes get " (2)", " (3)"… suffixes. Every applied plan can be undone.
/// </summary>
public abstract class OrganisationRule
{
    /// <summary>Extensions of files that may still be downloading.</summary>
    private static readonly string[] InProgressExtensions = [".crdownload", ".part", ".partial", ".download", ".tmp", ".opdownload", ".!ut"];

    public abstract string Id { get; }

    public abstract string Title { get; }

    public abstract string Description { get; }

    public abstract RuleTarget Target { get; }

    /// <summary>Segoe Fluent Icons glyph for the rule.</summary>
    public abstract string Glyph { get; }

    /// <summary>Returns the destination sub-folder name for a file, or null to leave it alone.</summary>
    protected abstract string? Classify(FileInfo file, DateTime nowUtc);

    public OrganisationPlan CreatePlan(string folder, DateTime nowUtc, CancellationToken cancellation = default)
    {
        string root = PathSafety.Normalize(folder);
        var moves = new List<PlannedMove>();
        var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var directory = new DirectoryInfo(root);
        var options = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = false, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
        foreach (var file in directory.EnumerateFiles("*", options).OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            cancellation.ThrowIfCancellationRequested();

            if (IsUnsafeToMove(file, nowUtc))
            {
                continue;
            }

            string? folderName = Classify(file, nowUtc);
            if (folderName is null || !PathSafety.IsSafeName(folderName))
            {
                continue;
            }

            string targetDir = Path.Join(root, folderName);
            string destination = UniqueDestination(targetDir, file.Name, claimed);

            // Defence in depth: the destination must stay inside the chosen folder.
            if (!PathSafety.IsStrictlyWithin(destination, root))
            {
                continue;
            }

            claimed.Add(destination);
            moves.Add(new PlannedMove { Source = file.FullName, Destination = destination, Size = file.Length, LastWriteUtc = file.LastWriteTimeUtc });
        }

        return new OrganisationPlan { RuleId = Id, RuleTitle = Title, Root = root, Moves = moves };
    }

    private static bool IsUnsafeToMove(FileInfo file, DateTime nowUtc)
    {
        if ((file.Attributes & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0)
        {
            return true;
        }

        // Probably still being written (for example, an active download).
        if (nowUtc - file.LastWriteTimeUtc < TimeSpan.FromMinutes(2))
        {
            return true;
        }

        string ext = file.Extension;
        return InProgressExtensions.Any(e => string.Equals(e, ext, StringComparison.OrdinalIgnoreCase)) ||
               file.Name.StartsWith("~$", StringComparison.Ordinal) ||
               string.Equals(file.Name, "desktop.ini", StringComparison.OrdinalIgnoreCase);
    }

    internal static string UniqueDestination(string targetDir, string fileName, ISet<string> claimed)
    {
        string candidate = Path.Join(targetDir, fileName);
        if (!File.Exists(candidate) && !Directory.Exists(candidate) && !claimed.Contains(candidate))
        {
            return candidate;
        }

        string stem = Path.GetFileNameWithoutExtension(fileName);
        string ext = Path.GetExtension(fileName);
        for (int i = 2; i < 10_000; i++)
        {
            candidate = Path.Join(targetDir, $"{stem} ({i}){ext}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate) && !claimed.Contains(candidate))
            {
                return candidate;
            }
        }

        throw new IOException("Couldn't find a free file name.");
    }

    public static IReadOnlyList<OrganisationRule> All { get; } =
    [
        new ImagesInDownloadsRule(),
        new DocumentsInDownloadsRule(),
        new OldInstallersRule(),
        new GroupByTypeRule(),
        new StaleFilesRule(),
    ];
}

public sealed class ImagesInDownloadsRule : OrganisationRule
{
    public override string Id => "downloads-images";

    public override string Title => "Images in Downloads";

    public override string Description => "Gather photos, screenshots and other images in Downloads into an Images folder.";

    public override RuleTarget Target => RuleTarget.Downloads;

    public override string Glyph => "";

    protected override string? Classify(FileInfo file, DateTime nowUtc) =>
        FileCategories.FromExtension(file.Extension) == FileCategory.Images ? "Images" : null;
}

public sealed class DocumentsInDownloadsRule : OrganisationRule
{
    public override string Id => "downloads-documents";

    public override string Title => "Documents in Downloads";

    public override string Description => "Gather PDFs, spreadsheets, presentations and text files in Downloads into a Documents folder.";

    public override RuleTarget Target => RuleTarget.Downloads;

    public override string Glyph => "";

    protected override string? Classify(FileInfo file, DateTime nowUtc) =>
        FileCategories.FromExtension(file.Extension) == FileCategory.Documents ? "Documents" : null;
}

public sealed class OldInstallersRule : OrganisationRule
{
    public static readonly TimeSpan Age = TimeSpan.FromDays(30);

    public override string Id => "downloads-old-installers";

    public override string Title => "Old installers";

    public override string Description => "Set aside installers and disk images in Downloads that are more than 30 days old, ready for you to review.";

    public override RuleTarget Target => RuleTarget.Downloads;

    public override string Glyph => "";

    protected override string? Classify(FileInfo file, DateTime nowUtc) =>
        FileCategories.FromExtension(file.Extension) == FileCategory.Installers && nowUtc - file.LastWriteTimeUtc > Age
            ? "Old installers"
            : null;
}

public sealed class GroupByTypeRule : OrganisationRule
{
    public override string Id => "group-by-type";

    public override string Title => "Sort a folder by type";

    public override string Description => "Move every loose file in a folder into sub-folders such as Documents, Images, Video and Archives.";

    public override RuleTarget Target => RuleTarget.ChosenFolder;

    public override string Glyph => "";

    protected override string? Classify(FileInfo file, DateTime nowUtc) =>
        FileCategories.FolderName(FileCategories.FromExtension(file.Extension));
}

public sealed class StaleFilesRule : OrganisationRule
{
    public int Days { get; set; } = 365;

    public override string Id => "stale-files";

    public override string Title => "Files you haven't touched";

    public override string Description => "Move loose files that haven't been modified for a long time into an Archive folder.";

    public override RuleTarget Target => RuleTarget.ChosenFolder;

    public override string Glyph => "";

    protected override string? Classify(FileInfo file, DateTime nowUtc) =>
        nowUtc - file.LastWriteTimeUtc > TimeSpan.FromDays(Math.Clamp(Days, 30, 3650)) ? "Archive" : null;
}
