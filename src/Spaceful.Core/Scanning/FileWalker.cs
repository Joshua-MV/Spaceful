using System.IO.Enumeration;

namespace Spaceful.Core.Scanning;

/// <summary>A file seen during a walk. Directory entries are reported separately.</summary>
public readonly record struct FileEntry(string Name, long Length, FileAttributes Attributes, DateTime LastWriteUtc)
{
    // Cloud placeholder attributes not present in the FileAttributes enum.
    private const FileAttributes RecallOnOpen = (FileAttributes)0x00040000;
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x00400000;

    /// <summary>
    /// True for cloud placeholders (OneDrive "online-only" files). They occupy no local disk
    /// space, and reading them would trigger a download, so Spaceful never hashes them.
    /// </summary>
    public bool IsOnlineOnly =>
        (Attributes & (RecallOnDataAccess | RecallOnOpen | FileAttributes.Offline)) != 0;

    public bool IsReparsePoint => (Attributes & FileAttributes.ReparsePoint) != 0;

    public bool IsHiddenOrSystem => (Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0;
}

public enum SkipReason
{
    AccessDenied,
    NotFound,
    IoError,
    Link,
    Excluded,
    TooDeep,
    Hidden,
}

/// <summary>Receives callbacks while <see cref="FileWalker"/> traverses a tree. Called on the walking thread.</summary>
public interface IFileWalkVisitor
{
    /// <summary>Called before a directory's contents are read. Return false to skip it.</summary>
    bool OnEnterDirectory(string path, int depth);

    void OnFile(string directory, in FileEntry file);

    /// <summary>Called after the directory (and all descendants) have been visited, including when it was unreadable.</summary>
    void OnExitDirectory(string path);

    /// <summary>The directory was entered but its contents could not be read.</summary>
    void OnDirectoryUnreadable(string path, SkipReason reason);

    /// <summary>The directory was deliberately not entered (link, exclusion, depth).</summary>
    void OnDirectorySkipped(string path, SkipReason reason);
}

public sealed class WalkOptions
{
    /// <summary>Include files and folders marked Hidden or System.</summary>
    public bool IncludeHidden { get; init; } = true;

    /// <summary>Hard depth limit; a defence-in-depth guard against reparse loops the link check misses.</summary>
    public int MaxDepth { get; init; } = 256;

    /// <summary>Optional predicate for directories that must not be entered.</summary>
    public Func<string, bool>? ShouldSkipDirectory { get; init; }
}

/// <summary>
/// Depth-first directory traversal built on <see cref="FileSystemEnumerable{TResult}"/> (FindFirstFileEx
/// with large fetch), which avoids allocating a FileInfo per entry.
/// Safety properties:
///  • Symbolic links, junctions and volume mount points are never followed, so loops are impossible.
///  • Cloud-file directories (also reparse points) are followed because they are real folders.
///  • Inaccessible directories are reported and skipped, never retried with elevation.
///  • Each directory's handle is closed before descending, so open handles stay at one.
/// </summary>
public sealed class FileWalker
{
    private static readonly EnumerationOptions Enumeration = new()
    {
        IgnoreInaccessible = false,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
        AttributesToSkip = 0,
        MatchType = MatchType.Simple,
        BufferSize = 64 * 1024,
    };

    private readonly WalkOptions _options;
    private readonly IFileWalkVisitor _visitor;
    private readonly PauseToken _pause;
    private readonly CancellationToken _cancellation;

    public FileWalker(WalkOptions options, IFileWalkVisitor visitor, PauseToken pause, CancellationToken cancellation)
    {
        _options = options;
        _visitor = visitor;
        _pause = pause;
        _cancellation = cancellation;
    }

    public void Walk(string root)
    {
        if (!_visitor.OnEnterDirectory(root, 0))
        {
            return;
        }

        WalkDirectory(root, 0);
        _visitor.OnExitDirectory(root);
    }

    private readonly record struct RawEntry(string Name, bool IsDirectory, long Length, FileAttributes Attributes, DateTime LastWriteUtc);

    private void WalkDirectory(string path, int depth)
    {
        _cancellation.ThrowIfCancellationRequested();
        _pause.WaitIfPaused(_cancellation);

        List<RawEntry> entries;
        try
        {
            entries = Read(path);
        }
        catch (UnauthorizedAccessException)
        {
            _visitor.OnDirectoryUnreadable(path, SkipReason.AccessDenied);
            return;
        }
        catch (DirectoryNotFoundException)
        {
            _visitor.OnDirectoryUnreadable(path, SkipReason.NotFound);
            return;
        }
        catch (IOException)
        {
            _visitor.OnDirectoryUnreadable(path, SkipReason.IoError);
            return;
        }

        bool includeHidden = _options.IncludeHidden;

        // Files first, so a folder's direct size is known before its children are visited.
        foreach (var e in entries)
        {
            if (e.IsDirectory)
            {
                continue;
            }

            var file = new FileEntry(e.Name, e.Length, e.Attributes, e.LastWriteUtc);
            if (!includeHidden && file.IsHiddenOrSystem)
            {
                continue;
            }

            _visitor.OnFile(path, file);
        }

        foreach (var e in entries)
        {
            if (!e.IsDirectory)
            {
                continue;
            }

            string child = Path.Join(path, e.Name);

            if (!includeHidden && (e.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0)
            {
                _visitor.OnDirectorySkipped(child, SkipReason.Hidden);
                continue;
            }

            if ((e.Attributes & FileAttributes.ReparsePoint) != 0 && IsLink(child))
            {
                _visitor.OnDirectorySkipped(child, SkipReason.Link);
                continue;
            }

            if (depth + 1 > _options.MaxDepth)
            {
                _visitor.OnDirectorySkipped(child, SkipReason.TooDeep);
                continue;
            }

            if (_options.ShouldSkipDirectory?.Invoke(child) == true)
            {
                _visitor.OnDirectorySkipped(child, SkipReason.Excluded);
                continue;
            }

            if (_visitor.OnEnterDirectory(child, depth + 1))
            {
                WalkDirectory(child, depth + 1);
                _visitor.OnExitDirectory(child);
            }
        }
    }

    private static List<RawEntry> Read(string path)
    {
        var enumerable = new FileSystemEnumerable<RawEntry>(
            path,
            static (ref FileSystemEntry entry) => new RawEntry(
                entry.FileName.ToString(),
                entry.IsDirectory,
                entry.IsDirectory ? 0 : entry.Length,
                entry.Attributes,
                entry.LastWriteTimeUtc.UtcDateTime),
            Enumeration);

        return [.. enumerable];
    }

    /// <summary>
    /// Distinguishes name-surrogate reparse points (symlinks, junctions, mount points) from
    /// cloud-file folders. Anything we cannot classify is treated as a link and not followed.
    /// </summary>
    internal static bool IsLink(string directory)
    {
        try
        {
            return new DirectoryInfo(directory).LinkTarget is not null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return true;
        }
    }
}
