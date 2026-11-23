namespace Spaceful.Core.Analysis;

/// <summary>
/// One folder in an analysed tree. Full paths are derived from the parent chain rather than
/// stored, which keeps a whole-drive tree (hundreds of thousands of folders) compact.
/// </summary>
public sealed class FolderNode
{
    private static readonly IReadOnlyList<FolderNode> NoChildren = [];
    private readonly string? _rootPath;
    private List<FolderNode>? _children;

    internal FolderNode(string name, FolderNode? parent, string? rootPath = null)
    {
        Name = name;
        Parent = parent;
        _rootPath = rootPath;
        Depth = parent is null ? 0 : parent.Depth + 1;
    }

    public string Name { get; }

    public FolderNode? Parent { get; }

    public int Depth { get; }

    public IReadOnlyList<FolderNode> Children => _children ?? NoChildren;

    /// <summary>Total bytes stored locally in this folder and all descendants.</summary>
    public long Size { get; internal set; }

    /// <summary>Bytes of files directly inside this folder.</summary>
    public long DirectFileBytes { get; internal set; }

    public int DirectFileCount { get; internal set; }

    /// <summary>Total files in this folder and all descendants.</summary>
    public long FileCount { get; internal set; }

    /// <summary>Total sub-folders beneath this folder.</summary>
    public long FolderCount { get; internal set; }

    /// <summary>True when the folder's contents could not be read (for example, access denied).</summary>
    public bool IsUnreadable { get; internal set; }

    public string FullPath => Parent is null ? _rootPath ?? Name : Path.Join(Parent.FullPath, Name);

    /// <summary>Display name (used by breadcrumb controls).</summary>
    public override string ToString() => Name;

    internal void AddChild(FolderNode child) => (_children ??= []).Add(child);

    internal void SortChildrenBySize() => _children?.Sort(static (a, b) => b.Size.CompareTo(a.Size));

    internal void TrimExcess() => _children?.TrimExcess();
}

/// <summary>A file retained in the "largest files" list.</summary>
public sealed record LargeFileHit(FolderNode Folder, string Name, long Size, DateTime LastWriteUtc)
{
    public string FullPath => Path.Join(Folder.FullPath, Name);

    public string Extension => Path.GetExtension(Name);
}

public sealed record CategoryStat(Spaceful.Core.FileSystem.FileCategory Category, long Bytes, long Files);

public sealed record ExtensionStat(string Extension, long Bytes, long Files);
