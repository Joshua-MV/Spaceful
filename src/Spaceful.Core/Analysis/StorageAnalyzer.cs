using System.Diagnostics;
using Spaceful.Core.FileSystem;
using Spaceful.Core.Scanning;

namespace Spaceful.Core.Analysis;

public sealed class AnalysisOptions
{
    /// <summary>How many of the largest files to retain.</summary>
    public int LargestFileCount { get; init; } = 500;

    /// <summary>Analysis includes hidden and system files by default so totals match the disk.</summary>
    public bool IncludeHidden { get; init; } = true;

    public Func<string, bool>? ShouldSkipDirectory { get; init; }

    /// <summary>
    /// Folders whose files count as "Apps & system" whatever their extension (Windows, Program Files,
    /// ProgramData, AppData). Evaluated once per folder and inherited by sub-folders.
    /// </summary>
    public Func<string, bool>? IsSystemArea { get; init; }
}

/// <summary>The complete, immutable result of analysing a folder or drive.</summary>
public sealed class AnalysisResult
{
    internal AnalysisResult(FolderNode root) => Root = root;

    public FolderNode Root { get; }

    public string RootPath => Root.FullPath;

    public long TotalBytes => Root.Size;

    public long FileCount => Root.FileCount;

    public long FolderCount => Root.FolderCount;

    public int UnreadableFolderCount { get; internal set; }

    /// <summary>Up to 50 unreadable folder paths for display. Never logged or transmitted.</summary>
    public List<string> UnreadableSamples { get; } = [];

    public int LinksSkipped { get; internal set; }

    public int ExcludedFolders { get; internal set; }

    /// <summary>Cloud placeholder files: not counted in totals because they use no local space.</summary>
    public long OnlineOnlyFiles { get; internal set; }

    public long OnlineOnlyBytes { get; internal set; }

    public IReadOnlyList<CategoryStat> Categories { get; internal set; } = [];

    public IReadOnlyList<ExtensionStat> Extensions { get; internal set; } = [];

    public IReadOnlyList<LargeFileHit> LargestFiles { get; internal set; } = [];

    public TimeSpan Duration { get; internal set; }

    public DateTime CompletedUtc { get; internal set; }

    /// <summary>The largest folders anywhere in the tree (excluding the root), largest first.</summary>
    public List<FolderNode> GetLargestFolders(int count)
    {
        var top = new TopN<FolderNode>(count);
        var stack = new Stack<FolderNode>();
        foreach (var child in Root.Children)
        {
            stack.Push(child);
        }

        while (stack.Count > 0)
        {
            var node = stack.Pop();

            // Children can never be larger than their parent, so prune once below the threshold.
            if (node.Size <= top.Threshold)
            {
                continue;
            }

            top.Add(node, node.Size);
            foreach (var child in node.Children)
            {
                stack.Push(child);
            }
        }

        return top.ToSortedDescending();
    }

    public long BytesFor(FileCategory category) =>
        Categories.FirstOrDefault(c => c.Category == category)?.Bytes ?? 0;
}

/// <summary>
/// Read-only storage analysis. Produces exact logical sizes for every readable file, a folder
/// tree for the treemap, per-category and per-extension totals, and the largest files.
/// </summary>
public sealed class StorageAnalyzer
{
    public Task<AnalysisResult> AnalyzeAsync(
        string path,
        AnalysisOptions options,
        IProgress<ScanProgress>? progress,
        PauseToken pause,
        CancellationToken cancellation)
    {
        if (!PathSafety.TryNormalize(path, out var root))
        {
            throw new ArgumentException("Choose a valid folder or drive to analyse.", nameof(path));
        }

        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException("The selected folder no longer exists.");
        }

        return BackgroundWork.RunAsync(() => Analyze(root, options, progress, pause, cancellation), cancellation);
    }

    /// <summary>Synchronous core, used directly by tests.</summary>
    internal static AnalysisResult Analyze(
        string root, AnalysisOptions options, IProgress<ScanProgress>? progress, PauseToken pause, CancellationToken cancellation)
    {
        var watch = Stopwatch.StartNew();
        var visitor = new Visitor(root, options, progress);
        var walker = new FileWalker(
            new WalkOptions { IncludeHidden = options.IncludeHidden, ShouldSkipDirectory = options.ShouldSkipDirectory },
            visitor,
            pause,
            cancellation);

        walker.Walk(root);
        cancellation.ThrowIfCancellationRequested();

        progress?.Report(visitor.Snapshot(ScanPhase.Finishing, null));
        var result = visitor.Build();
        result.Duration = watch.Elapsed;
        result.CompletedUtc = DateTime.UtcNow;
        return result;
    }

    private sealed class Visitor : IFileWalkVisitor
    {
        private readonly string _rootPath;
        private readonly AnalysisOptions _options;
        private readonly IProgress<ScanProgress>? _progress;
        private readonly ProgressThrottle _throttle = new(TimeSpan.FromMilliseconds(100));
        private readonly Stack<FolderNode> _stack = new();
        private readonly Stack<bool> _systemArea = new();
        private readonly long[] _categoryBytes = new long[FileCategories.All.Count];
        private readonly long[] _categoryFiles = new long[FileCategories.All.Count];
        private readonly Dictionary<string, (long Bytes, long Files)> _extensions = new(StringComparer.OrdinalIgnoreCase);
        private readonly TopN<LargeFileHit> _largest;
        private FolderNode? _root;
        private long _files;
        private long _folders;
        private long _bytes;
        private int _unreadable;
        private int _links;
        private int _excluded;
        private long _onlineFiles;
        private long _onlineBytes;
        private readonly List<string> _unreadableSamples = [];

        public Visitor(string rootPath, AnalysisOptions options, IProgress<ScanProgress>? progress)
        {
            _rootPath = rootPath;
            _options = options;
            _progress = progress;
            _largest = new TopN<LargeFileHit>(options.LargestFileCount);
        }

        public bool OnEnterDirectory(string path, int depth)
        {
            FolderNode node;
            if (_stack.Count == 0)
            {
                node = new FolderNode(_rootPath, null, _rootPath);
                _root = node;
            }
            else
            {
                var parent = _stack.Peek();
                node = new FolderNode(Path.GetFileName(path), parent);
                parent.AddChild(node);
                _folders++;
            }

            _stack.Push(node);
            _systemArea.Push((_systemArea.Count > 0 && _systemArea.Peek()) || _options.IsSystemArea?.Invoke(path) == true);
            if (_progress is not null && _throttle.ShouldReport())
            {
                _progress.Report(Snapshot(ScanPhase.Enumerating, path));
            }

            return true;
        }

        public void OnFile(string directory, in FileEntry file)
        {
            var node = _stack.Peek();
            _files++;
            node.DirectFileCount++;

            if (file.IsOnlineOnly)
            {
                _onlineFiles++;
                _onlineBytes += file.Length;
                return;
            }

            long length = file.Length;
            node.DirectFileBytes += length;
            _bytes += length;

            string ext = Path.GetExtension(file.Name);
            int category = (int)(_systemArea.Peek() ? FileCategory.AppsAndSystem : FileCategories.FromExtension(ext));
            _categoryBytes[category] += length;
            _categoryFiles[category]++;

            string key = ext.Length == 0 ? string.Empty : ext.ToLowerInvariant();
            ref var slot = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(_extensions, key, out _);
            slot = (slot.Bytes + length, slot.Files + 1);

            if (length > _largest.Threshold)
            {
                _largest.Add(new LargeFileHit(node, file.Name, length, file.LastWriteUtc), length);
            }
        }

        public void OnExitDirectory(string path)
        {
            var node = _stack.Pop();
            _systemArea.Pop();
            node.Size += node.DirectFileBytes;
            node.FileCount += node.DirectFileCount;
            node.SortChildrenBySize();
            node.TrimExcess();

            if (node.Parent is { } parent)
            {
                parent.Size += node.Size;
                parent.FileCount += node.FileCount;
                parent.FolderCount += node.FolderCount + 1;
            }
        }

        public void OnDirectoryUnreadable(string path, SkipReason reason)
        {
            _unreadable++;
            if (_stack.Count > 0)
            {
                _stack.Peek().IsUnreadable = true;
            }

            if (_unreadableSamples.Count < 50)
            {
                _unreadableSamples.Add(path);
            }
        }

        public void OnDirectorySkipped(string path, SkipReason reason)
        {
            if (reason == SkipReason.Link)
            {
                _links++;
            }
            else
            {
                _excluded++;
            }
        }

        public ScanProgress Snapshot(ScanPhase phase, string? current) =>
            new(phase, _files, _folders, _bytes, current);

        public AnalysisResult Build()
        {
            var root = _root ?? new FolderNode(_rootPath, null, _rootPath);
            var result = new AnalysisResult(root)
            {
                UnreadableFolderCount = _unreadable,
                LinksSkipped = _links,
                ExcludedFolders = _excluded,
                OnlineOnlyFiles = _onlineFiles,
                OnlineOnlyBytes = _onlineBytes,
                LargestFiles = _largest.ToSortedDescending(),
                Categories = FileCategories.All
                    .Select(c => new CategoryStat(c, _categoryBytes[(int)c], _categoryFiles[(int)c]))
                    .OrderByDescending(c => c.Bytes)
                    .ToList(),
                Extensions = _extensions
                    .Select(kv => new ExtensionStat(kv.Key, kv.Value.Bytes, kv.Value.Files))
                    .OrderByDescending(e => e.Bytes)
                    .ToList(),
            };
            result.UnreadableSamples.AddRange(_unreadableSamples);
            return result;
        }
    }
}
