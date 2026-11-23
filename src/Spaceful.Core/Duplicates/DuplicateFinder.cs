using Spaceful.Core.FileSystem;
using Spaceful.Core.Scanning;

namespace Spaceful.Core.Duplicates;

public sealed class DuplicateScanOptions
{
    public required IReadOnlyList<string> Roots { get; init; }

    /// <summary>Files smaller than this are ignored. Zero-byte files are always ignored.</summary>
    public long MinimumSize { get; init; } = 1;

    public bool IncludeHidden { get; init; }

    /// <summary>Skip Windows, Program Files, ProgramData, AppData and similar. On by default.</summary>
    public bool SkipProtectedLocations { get; init; } = true;

    /// <summary>Skip node_modules, .git and similar tool-owned folders. On by default.</summary>
    public bool SkipDependencyFolders { get; init; } = true;

    /// <summary>User-configured folders to leave out.</summary>
    public IReadOnlyList<string> Exclusions { get; init; } = [];
}

public sealed class DuplicateFile
{
    public required string Path { get; init; }

    public required DateTime LastWriteUtc { get; init; }

    public string Name => System.IO.Path.GetFileName(Path);

    public string Directory => System.IO.Path.GetDirectoryName(Path) ?? string.Empty;
}

public sealed class DuplicateGroup
{
    public required string Hash { get; init; }

    /// <summary>Size of each copy in bytes.</summary>
    public required long Size { get; init; }

    public required IReadOnlyList<DuplicateFile> Files { get; init; }

    /// <summary>Space that would be recovered by keeping exactly one copy.</summary>
    public long ReclaimableBytes => Size * (Files.Count - 1);
}

public sealed class DuplicateScanResult
{
    public required IReadOnlyList<DuplicateGroup> Groups { get; init; }

    public long FilesExamined { get; init; }

    public long FilesHashed { get; init; }

    /// <summary>Files that could not be read (locked, permission denied, changed during scan).</summary>
    public int FilesSkipped { get; init; }

    public int UnreadableFolders { get; init; }

    public long ReclaimableBytes => Groups.Sum(g => g.ReclaimableBytes);

    public long DuplicateFileCount => Groups.Sum(g => (long)g.Files.Count - 1);

    public TimeSpan Duration { get; init; }
}

/// <summary>
/// Finds files with byte-identical content. Names are never considered.
/// Pipeline: enumerate → group by exact size → SHA-256 of first 64 KiB → full SHA-256.
/// Cloud placeholders, links and hard links to the same physical file are excluded,
/// so every reported group contains genuinely separate copies.
/// </summary>
public sealed class DuplicateFinder
{
    private readonly ProtectedLocations _protected;

    public DuplicateFinder(ProtectedLocations protectedLocations) => _protected = protectedLocations;

    public Task<DuplicateScanResult> FindAsync(
        DuplicateScanOptions options, IProgress<ScanProgress>? progress, PauseToken pause, CancellationToken cancellation)
    {
        var roots = new List<string>();
        foreach (var root in options.Roots)
        {
            if (!PathSafety.TryNormalize(root, out var n) || !Directory.Exists(n))
            {
                throw new ArgumentException("One of the selected folders is not available.", nameof(options));
            }

            roots.Add(n);
        }

        if (roots.Count == 0)
        {
            throw new ArgumentException("Add at least one folder to scan.", nameof(options));
        }

        return BackgroundWork.RunAsync(() => Find(roots, options, progress, pause, cancellation), cancellation);
    }

    internal DuplicateScanResult Find(
        IReadOnlyList<string> roots, DuplicateScanOptions options, IProgress<ScanProgress>? progress, PauseToken pause, CancellationToken cancellation)
    {
        var started = DateTime.UtcNow;
        var exclusions = options.Exclusions
            .Select(e => PathSafety.TryNormalize(e, out var n) ? n : null)
            .OfType<string>()
            .ToList();

        // 1. Enumerate candidate files, de-duplicating overlapping roots by path.
        var collector = new Collector(options.MinimumSize, progress);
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
                continue; // nested inside another selected root; already covered
            }

            new FileWalker(walkOptions, collector, pause, cancellation).Walk(root);
        }

        // 2. Only sizes shared by two or more files can contain duplicates.
        progress?.Report(new ScanProgress(ScanPhase.ComparingSizes, collector.Files.Count, collector.Folders, 0, null));
        var sizeGroups = collector.Files
            .GroupBy(f => f.Length)
            .Where(g => g.Count() > 1)
            .ToList();

        long totalWork = sizeGroups.Sum(g => g.Key * g.Count());
        long done = 0;
        long hashed = 0;
        int skipped = 0;
        var throttle = new ProgressThrottle(TimeSpan.FromMilliseconds(100));
        string? current = null;

        void Advance(long bytes)
        {
            done += bytes;
            if (progress is not null && throttle.ShouldReport())
            {
                progress.Report(new ScanProgress(ScanPhase.Hashing, collector.Files.Count, collector.Folders, 0, current, done, totalWork));
            }
        }

        var groups = new List<DuplicateGroup>();
        foreach (var sizeGroup in sizeGroups)
        {
            long size = sizeGroup.Key;

            // 3. Partial hash (first 64 KiB) eliminates most same-size non-duplicates cheaply.
            var partial = new Dictionary<string, List<Candidate>>(StringComparer.Ordinal);
            foreach (var file in sizeGroup)
            {
                current = file.Path;
                var outcome = TryHash(file, FileHasher.PartialHashBytes, pause, cancellation, Advance);
                if (outcome is null)
                {
                    skipped++;
                    continue;
                }

                hashed++;
                var candidate = file with { Identity = outcome.Identity };
                if (size <= FileHasher.PartialHashBytes)
                {
                    candidate = candidate with { FullHash = outcome.Hash };
                }

                (partial.TryGetValue(outcome.Hash, out var list) ? list : partial[outcome.Hash] = []).Add(candidate);
            }

            // Account for bytes we skipped hashing in progress (the rest of each file).
            foreach (var bucket in partial.Values)
            {
                if (bucket.Count < 2)
                {
                    Advance(Math.Max(0, size - FileHasher.PartialHashBytes) * bucket.Count);
                    continue;
                }

                // 4. Full hash confirms identical content.
                var full = new Dictionary<string, List<Candidate>>(StringComparer.Ordinal);
                foreach (var candidate in bucket)
                {
                    string? hash = candidate.FullHash;
                    if (hash is null)
                    {
                        current = candidate.Path;
                        var outcome = TryHash(candidate, long.MaxValue, pause, cancellation, b => Advance(Math.Max(0, b)));
                        if (outcome is null)
                        {
                            skipped++;
                            continue;
                        }

                        hash = outcome.Hash;
                    }

                    (full.TryGetValue(hash, out var list) ? list : full[hash] = []).Add(candidate);
                }

                foreach (var (hash, matches) in full)
                {
                    // Hard links / repeated paths to the same physical file are one file, not duplicates.
                    var distinct = matches
                        .GroupBy(m => m.Identity?.ToString() ?? m.Path, StringComparer.OrdinalIgnoreCase)
                        .Select(g => g.First())
                        .ToList();

                    if (distinct.Count < 2)
                    {
                        continue;
                    }

                    groups.Add(new DuplicateGroup
                    {
                        Hash = hash,
                        Size = size,
                        Files = distinct
                            .OrderBy(d => d.Path, StringComparer.OrdinalIgnoreCase)
                            .Select(d => new DuplicateFile { Path = d.Path, LastWriteUtc = d.LastWriteUtc })
                            .ToList(),
                    });
                }
            }
        }

        progress?.Report(new ScanProgress(ScanPhase.Finishing, collector.Files.Count, collector.Folders, 0, null, totalWork, totalWork));

        return new DuplicateScanResult
        {
            Groups = groups.OrderByDescending(g => g.ReclaimableBytes).ToList(),
            FilesExamined = collector.Files.Count,
            FilesHashed = hashed,
            FilesSkipped = skipped,
            UnreadableFolders = collector.Unreadable,
            Duration = DateTime.UtcNow - started,
        };
    }

    private static FileHasher.HashOutcome? TryHash(
        Candidate file, long maxBytes, PauseToken pause, CancellationToken cancellation, Action<long> onBytes)
    {
        try
        {
            var outcome = FileHasher.Hash(file.Path, maxBytes, pause, cancellation, onBytes);
            return outcome.Length == file.Length ? outcome : null; // changed since enumeration
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null; // locked or no permission: skip, never fail the whole scan
        }
    }

    internal sealed record Candidate(string Path, long Length, DateTime LastWriteUtc)
    {
        public FileIdentity? Identity { get; init; }

        public string? FullHash { get; init; }
    }

    private sealed class Collector(long minimumSize, IProgress<ScanProgress>? progress) : IFileWalkVisitor
    {
        private readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);
        private readonly ProgressThrottle _throttle = new(TimeSpan.FromMilliseconds(100));
        private long _bytes;

        public List<Candidate> Files { get; } = [];

        public long Folders { get; private set; }

        public int Unreadable { get; private set; }

        public bool OnEnterDirectory(string path, int depth)
        {
            Folders++;
            if (progress is not null && _throttle.ShouldReport())
            {
                progress.Report(new ScanProgress(ScanPhase.Enumerating, Files.Count, Folders, _bytes, path));
            }

            return true;
        }

        public void OnFile(string directory, in FileEntry file)
        {
            if (file.Length < Math.Max(1, minimumSize) || file.IsOnlineOnly || file.IsReparsePoint)
            {
                return;
            }

            string path = Path.Join(directory, file.Name);
            if (_seen.Add(path))
            {
                Files.Add(new Candidate(path, file.Length, file.LastWriteUtc));
                _bytes += file.Length;
            }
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
