using Spaceful.Core.Analysis;
using Spaceful.Core.FileSystem;
using Spaceful.Core.Scanning;

namespace Spaceful.Core.LargeFiles;

public sealed class LargeFileOptions
{
    public required IReadOnlyList<string> Roots { get; init; }

    public long MinimumSize { get; init; } = 500L * 1024 * 1024;

    /// <summary>Maximum results retained (largest first).</summary>
    public int MaxResults { get; init; } = 2000;

    public bool IncludeHidden { get; init; }

    public bool SkipProtectedLocations { get; init; } = true;

    /// <summary>Skip node_modules, .git and similar tool-owned folders. On by default.</summary>
    public bool SkipDependencyFolders { get; init; } = true;

    public IReadOnlyList<string> Exclusions { get; init; } = [];
}

public sealed record LargeFile(string Path, long Size, DateTime LastWriteUtc, FileCategory Category)
{
    public string Name => System.IO.Path.GetFileName(Path);

    public string Directory => System.IO.Path.GetDirectoryName(Path) ?? string.Empty;

    public string Extension => System.IO.Path.GetExtension(Path);
}

public sealed class LargeFileResult
{
    public required IReadOnlyList<LargeFile> Files { get; init; }

    public long FilesExamined { get; init; }

    /// <summary>True when more files matched than <see cref="LargeFileOptions.MaxResults"/>.</summary>
    public bool Truncated { get; init; }

    public int UnreadableFolders { get; init; }

    public long TotalBytes => Files.Sum(f => f.Size);
}

/// <summary>Finds files at or above a size threshold. Read-only.</summary>
public sealed class LargeFileFinder
{
    private readonly ProtectedLocations _protected;

    public LargeFileFinder(ProtectedLocations protectedLocations) => _protected = protectedLocations;

    public Task<LargeFileResult> FindAsync(
        LargeFileOptions options, IProgress<ScanProgress>? progress, PauseToken pause, CancellationToken cancellation)
    {
        var roots = options.Roots
            .Select(r => PathSafety.TryNormalize(r, out var n) && Directory.Exists(n) ? n : throw new ArgumentException("A selected folder is not available.", nameof(options)))
            .ToList();
        if (roots.Count == 0)
        {
            throw new ArgumentException("Choose a folder to search.", nameof(options));
        }

        return BackgroundWork.RunAsync(() => Find(roots, options, progress, pause, cancellation), cancellation);
    }

    internal LargeFileResult Find(
        IReadOnlyList<string> roots, LargeFileOptions options, IProgress<ScanProgress>? progress, PauseToken pause, CancellationToken cancellation)
    {
        var exclusions = options.Exclusions.Select(e => PathSafety.TryNormalize(e, out var n) ? n : null).OfType<string>().ToList();
        var visitor = new Visitor(options, progress);
        var walkOptions = new WalkOptions
        {
            IncludeHidden = options.IncludeHidden,
            ShouldSkipDirectory = dir =>
                (options.SkipProtectedLocations && _protected.ShouldSkipByDefault(dir)) ||
                (options.SkipDependencyFolders && DependencyFolders.IsDependencyFolder(dir)) ||
                exclusions.Any(e => PathSafety.IsSameOrWithin(dir, e)),
        };

        foreach (var root in roots)
        {
            if (roots.Any(other => !ReferenceEquals(other, root) && PathSafety.IsStrictlyWithin(root, other)))
            {
                continue;
            }

            new FileWalker(walkOptions, visitor, pause, cancellation).Walk(root);
        }

        return new LargeFileResult
        {
            Files = visitor.Top.ToSortedDescending(),
            FilesExamined = visitor.Files,
            Truncated = visitor.Matches > options.MaxResults,
            UnreadableFolders = visitor.Unreadable,
        };
    }

    private sealed class Visitor(LargeFileOptions options, IProgress<ScanProgress>? progress) : IFileWalkVisitor
    {
        private readonly ProgressThrottle _throttle = new(TimeSpan.FromMilliseconds(100));
        private readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);
        private long _folders;
        private long _bytes;

        public TopN<LargeFile> Top { get; } = new(options.MaxResults);

        public long Files { get; private set; }

        public long Matches { get; private set; }

        public int Unreadable { get; private set; }

        public bool OnEnterDirectory(string path, int depth)
        {
            _folders++;
            if (progress is not null && _throttle.ShouldReport())
            {
                progress.Report(new ScanProgress(ScanPhase.Enumerating, Files, _folders, _bytes, path));
            }

            return true;
        }

        public void OnFile(string directory, in FileEntry file)
        {
            Files++;
            _bytes += file.IsOnlineOnly ? 0 : file.Length;
            if (file.Length < options.MinimumSize || file.IsOnlineOnly || file.IsReparsePoint)
            {
                return;
            }

            string path = Path.Join(directory, file.Name);
            if (!_seen.Add(path))
            {
                return;
            }

            Matches++;
            Top.Add(new LargeFile(path, file.Length, file.LastWriteUtc, FileCategories.FromFileName(file.Name)), file.Length);
        }

        public void OnExitDirectory(string path)
        {
        }

        public void OnDirectoryUnreadable(string path, SkipReason reason) => Unreadable++;

        public void OnDirectorySkipped(string path, SkipReason reason)
        {
        }
    }
}
