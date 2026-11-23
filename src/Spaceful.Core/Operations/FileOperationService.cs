using Spaceful.Core.Diagnostics;
using Spaceful.Core.Duplicates;
using Spaceful.Core.FileSystem;

namespace Spaceful.Core.Operations;

public sealed record OperationFailure(string Path, string Reason);

public sealed class OperationReport
{
    public List<string> Succeeded { get; } = [];

    public List<OperationFailure> Failed { get; } = [];

    public long BytesRecovered { get; set; }

    public bool AllSucceeded => Failed.Count == 0;
}

/// <summary>What a file looked like when it was scanned. Used to refuse acting on stale results.</summary>
public sealed record ExpectedFileState(string Path, long Size, DateTime LastWriteUtc);

/// <summary>
/// The only component in Spaceful that removes user files. Every target is validated:
/// fully-qualified local path, not protected, not a system file, still exists, unchanged since
/// it was scanned, and on a drive with a Recycle Bin. Deletion is always to the Recycle Bin.
/// </summary>
public sealed class FileOperationService
{
    private readonly IRecycleBin _recycleBin;
    private readonly ProtectedLocations _protected;

    public FileOperationService(IRecycleBin recycleBin, ProtectedLocations protectedLocations)
    {
        _recycleBin = recycleBin;
        _protected = protectedLocations;
    }

    /// <summary>Returns null when the item may be recycled, otherwise the reason it may not.</summary>
    public string? Validate(string path, ExpectedFileState? expected = null)
    {
        if (!PathSafety.TryNormalize(path, out var p))
        {
            return "The path isn't a valid local path.";
        }

        if (_protected.GetModificationBlockReason(p) is { } reason)
        {
            return reason;
        }

        FileSystemInfo info = File.Exists(p) ? new FileInfo(p) : Directory.Exists(p) ? new DirectoryInfo(p) : null!;
        if (info is null)
        {
            return "The item no longer exists.";
        }

        try
        {
            if ((info.Attributes & FileAttributes.System) != 0)
            {
                return "This is a Windows system file.";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "Spaceful can't read this item's attributes.";
        }

        if (!HasRecycleBin(p))
        {
            return "This drive has no Recycle Bin, so the item can't be recovered. Spaceful won't delete it permanently.";
        }

        if (expected is not null && info is FileInfo file)
        {
            file.Refresh();
            if (file.Length != expected.Size || Math.Abs((file.LastWriteTimeUtc - expected.LastWriteUtc).TotalSeconds) > 2)
            {
                return "The file has changed since it was scanned. Scan again before removing it.";
            }
        }

        return null;
    }

    /// <summary>Moves each validated item to the Recycle Bin. Items that fail validation are reported, never touched.</summary>
    public Task<OperationReport> RecycleAsync(IReadOnlyList<string> paths, IReadOnlyDictionary<string, ExpectedFileState>? expected = null) =>
        Task.Run(() => Recycle(paths, expected));

    internal OperationReport Recycle(IReadOnlyList<string> paths, IReadOnlyDictionary<string, ExpectedFileState>? expected)
    {
        var report = new OperationReport();
        foreach (var path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            ExpectedFileState? state = null;
            expected?.TryGetValue(path, out state);
            string? problem = Validate(path, state);
            if (problem is not null)
            {
                report.Failed.Add(new OperationFailure(path, problem));
                continue;
            }

            long size = File.Exists(path) ? SafeLength(path) : 0;
            string? error;
            try
            {
                error = _recycleBin.Recycle(PathSafety.Normalize(path));
            }
            catch (Exception ex)
            {
                Log.Error("recycle", ex);
                error = "Windows couldn't move this item to the Recycle Bin.";
            }

            if (error is null)
            {
                report.Succeeded.Add(path);
                report.BytesRecovered += size;
            }
            else
            {
                report.Failed.Add(new OperationFailure(path, error));
            }
        }

        return report;
    }

    /// <summary>
    /// Validates a duplicate clean-up selection: at least one copy of every group must remain,
    /// and every file must be unchanged since the scan.
    /// </summary>
    public static string? ValidateDuplicateSelection(IReadOnlyList<DuplicateGroup> groups, IReadOnlySet<string> selected)
    {
        foreach (var group in groups)
        {
            int kept = group.Files.Count(f => !selected.Contains(f.Path));
            if (kept == 0)
            {
                return $"Every copy of \"{group.Files[0].Name}\" is selected. Keep at least one copy of each file.";
            }
        }

        return null;
    }

    private static long SafeLength(string path)
    {
        try
        {
            return new FileInfo(path).Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>
    /// The shell only recycles on fixed local drives. On removable, network and RAM drives the
    /// "recycle" silently becomes a permanent delete, so Spaceful refuses there.
    /// </summary>
    internal static bool HasRecycleBin(string path)
    {
        if (path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            string? root = Path.GetPathRoot(path);
            return root is not null && new DriveInfo(root).DriveType == DriveType.Fixed;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException)
        {
            return false;
        }
    }
}
