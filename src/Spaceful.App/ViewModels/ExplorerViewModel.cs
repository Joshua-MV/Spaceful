using System.Collections.ObjectModel;
using Spaceful.App.Infrastructure;
using Spaceful.Core.Diagnostics;
using Spaceful.Core.FileSystem;
using Spaceful.Core.Licensing;

namespace Spaceful.App.ViewModels;

public sealed class ExplorerItem
{
    public required string Name { get; init; }

    public required string FullPath { get; init; }

    public required bool IsFolder { get; init; }

    public long Size { get; init; }

    public DateTime LastWriteUtc { get; init; }

    public DateTime CreatedUtc { get; init; }

    public FileAttributes Attributes { get; init; }

    public string Extension => IsFolder ? string.Empty : Path.GetExtension(Name).ToLowerInvariant();

    public string Glyph => IsFolder ? Fmt.FolderGlyph : Fmt.FileGlyph(Name);

    public string SizeText => IsFolder ? string.Empty : Fmt.Bytes(Size);

    public string ModifiedText => Fmt.DateAndTime(LastWriteUtc);

    public override string ToString() => Name;

    public string TypeText => IsFolder ? "Folder" :
        Extension.Length == 0 ? "File" : $"{Extension.TrimStart('.').ToUpperInvariant()} · {FileCategories.DisplayName(FileCategories.FromExtension(Extension))}";
}

public sealed record Crumb(string Name, string Path)
{
    /// <summary>BreadcrumbBar displays items via ToString().</summary>
    public override string ToString() => Name;
}

public sealed record QuickLocation(string Name, string Path, string Glyph)
{
    public override string ToString() => Name;
}

public enum ExplorerSort
{
    Name,
    Size,
    Modified,
    Type,
}

public sealed class ExplorerViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly Stack<string> _back = new();
    private readonly Stack<string> _forward = new();
    private List<ExplorerItem> _all = [];
    private CancellationTokenSource? _loading;

    public ExplorerViewModel(AppServices services)
    {
        _services = services;
        foreach (var (name, path) in KnownFolders.QuickAccess())
        {
            QuickLocations.Add(new QuickLocation(name, path, name switch
            {
                "Home" => "",
                "Desktop" => "",
                "Documents" => "",
                "Downloads" => "",
                "Pictures" => "",
                "Music" => "",
                "Videos" => "",
                _ => "",
            }));
        }

        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.IsReady && drive.DriveType is DriveType.Fixed or DriveType.Removable)
                {
                    string label = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? "Local Disk" : drive.VolumeLabel;
                    QuickLocations.Add(new QuickLocation($"{label} ({drive.Name.TrimEnd('\\')})", drive.RootDirectory.FullName, ""));
                }
            }
            catch (IOException)
            {
            }
        }
    }

    public ObservableCollection<QuickLocation> QuickLocations { get; } = [];

    public ObservableCollection<ExplorerItem> Items { get; } = [];

    public ObservableCollection<Crumb> Crumbs { get; } = [];

    public ObservableCollection<string> ExtensionFilters { get; } = ["All types"];

    public string? CurrentPath { get; private set => SetProperty(ref field, value); }

    public bool IsLoading { get; private set => SetProperty(ref field, value); }

    public string ErrorMessage { get; private set => SetProperty(ref field, value); } = string.Empty;

    public bool HasError => ErrorMessage.Length > 0;

    public bool IsEmptyFolder => !IsLoading && !HasError && CurrentPath is not null && Items.Count == 0;

    public bool CanGoBack => _back.Count > 0;

    public bool CanGoForward => _forward.Count > 0;

    public bool CanGoUp => CurrentPath is not null && Path.GetDirectoryName(CurrentPath) is not null;

    public string StatusText { get; private set => SetProperty(ref field, value); } = string.Empty;

    public string SearchText
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                ApplyView();
            }
        }
    } = string.Empty;

    public int ExtensionFilterIndex
    {
        get;
        set
        {
            if (SetProperty(ref field, Math.Max(0, value)))
            {
                ApplyView();
            }
        }
    }

    public int SortIndex
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                ApplyView();
            }
        }
    }

    public bool SortDescending
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                ApplyView();
            }
        }
    }

    public bool IsGridView { get; set => SetProperty(ref field, value); }

    public ExplorerItem? Selected
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertiesChanged(nameof(HasSelection), nameof(SelectedIsFolder), nameof(SelectedName), nameof(SelectedType), nameof(SelectedSize), nameof(SelectedModified),
                    nameof(SelectedCreated), nameof(SelectedAttributes), nameof(SelectedPath), nameof(SelectedGlyph), nameof(CanOpenSelected));
            }
        }
    }

    public bool HasSelection => Selected is not null;

    public bool SelectedIsFolder => Selected is { IsFolder: true };

    public string SelectedName => Selected?.Name ?? string.Empty;

    public string SelectedGlyph => Selected?.Glyph ?? Fmt.FolderGlyph;

    public string SelectedType => Selected?.TypeText ?? string.Empty;

    public string SelectedSize => Selected is { IsFolder: false } s ? $"{Fmt.Bytes(s.Size)} ({Fmt.Count(s.Size)} bytes)" : "—";

    public string SelectedModified => Selected is null ? string.Empty : Fmt.DateAndTime(Selected.LastWriteUtc);

    public string SelectedCreated => Selected is null ? string.Empty : Fmt.DateAndTime(Selected.CreatedUtc);

    public string SelectedPath => Selected?.FullPath ?? string.Empty;

    public string SelectedAttributes
    {
        get
        {
            if (Selected is null)
            {
                return string.Empty;
            }

            var flags = new List<string>();
            var a = Selected.Attributes;
            if ((a & FileAttributes.ReadOnly) != 0) flags.Add("Read-only");
            if ((a & FileAttributes.Hidden) != 0) flags.Add("Hidden");
            if ((a & FileAttributes.System) != 0) flags.Add("System");
            if ((a & FileAttributes.Compressed) != 0) flags.Add("Compressed");
            if ((a & FileAttributes.Encrypted) != 0) flags.Add("Encrypted");
            if ((a & FileAttributes.ReparsePoint) != 0) flags.Add("Link or cloud file");
            return flags.Count == 0 ? "None" : string.Join(", ", flags);
        }
    }

    public bool CanOpenSelected => Selected is not null && (Selected.IsFolder || !FileCategories.IsExecutableOrScript(Selected.Name));

    public async Task NavigateAsync(string path, bool recordHistory = true)
    {
        if (!PathSafety.TryNormalize(path, out var target))
        {
            return;
        }

        if (recordHistory && CurrentPath is not null && !string.Equals(CurrentPath, target, StringComparison.OrdinalIgnoreCase))
        {
            _back.Push(CurrentPath);
            _forward.Clear();
        }

        _loading?.Cancel();
        var cts = _loading = new CancellationTokenSource();

        CurrentPath = target;
        BuildCrumbs(target);
        IsLoading = true;
        ErrorMessage = string.Empty;
        Selected = null;
        OnPropertiesChanged(nameof(HasError), nameof(CanGoBack), nameof(CanGoForward), nameof(CanGoUp), nameof(IsEmptyFolder));

        try
        {
            bool includeHidden = _services.Settings.IncludeHiddenFiles;
            var items = await Task.Run(() => Read(target, includeHidden, cts.Token), cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            _all = items;
            RebuildExtensionFilters();
            ApplyView();
            try
            {
                _services.History.AddRecentLocation(target);
            }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
            {
                Log.Error("recent-add", ex);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (UnauthorizedAccessException)
        {
            SetError("You don't have permission to open this folder.");
        }
        catch (DirectoryNotFoundException)
        {
            SetError("This folder doesn't exist any more.");
        }
        catch (IOException)
        {
            SetError("Windows couldn't read this folder. The drive may be disconnected.");
        }
        finally
        {
            if (ReferenceEquals(_loading, cts))
            {
                IsLoading = false;
                OnPropertyChanged(nameof(IsEmptyFolder));
            }
        }
    }

    public Task GoBackAsync()
    {
        if (_back.Count == 0 || CurrentPath is null)
        {
            return Task.CompletedTask;
        }

        _forward.Push(CurrentPath);
        return NavigateAsync(_back.Pop(), recordHistory: false);
    }

    public Task GoForwardAsync()
    {
        if (_forward.Count == 0 || CurrentPath is null)
        {
            return Task.CompletedTask;
        }

        _back.Push(CurrentPath);
        return NavigateAsync(_forward.Pop(), recordHistory: false);
    }

    public Task GoUpAsync() =>
        CurrentPath is not null && Path.GetDirectoryName(CurrentPath) is { } parent ? NavigateAsync(parent) : Task.CompletedTask;

    public Task RefreshAsync() => CurrentPath is null ? Task.CompletedTask : NavigateAsync(CurrentPath, recordHistory: false);

    public async Task OpenAsync(ExplorerItem item)
    {
        if (item.IsFolder)
        {
            await NavigateAsync(item.FullPath);
            return;
        }

        if (!Shell.TryOpen(item.FullPath, out var error))
        {
            await Dialogs.InfoAsync("Can't open this file", error ?? string.Empty);
        }
    }

    public async Task RecycleAsync(IReadOnlyList<ExplorerItem> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        if (items.Count > 1 && !_services.License.IsAvailable(Feature.BatchOperations))
        {
            await PremiumFlow.ShowUpgradeAsync(_services.License, "Removing several items at once is part of Spaceful Premium. You can still remove items one at a time.");
            return;
        }

        foreach (var item in items)
        {
            if (_services.FileOperations.Validate(item.FullPath) is { } reason)
            {
                await Dialogs.InfoAsync($"“{item.Name}” can't be removed", reason);
                return;
            }
        }

        if (!await Dialogs.ConfirmRecycleAsync(items.Select(i => i.FullPath).ToList(), items.Where(i => !i.IsFolder).Sum(i => i.Size)))
        {
            return;
        }

        var expected = items.Where(i => !i.IsFolder).ToDictionary(
            i => i.FullPath,
            i => new Spaceful.Core.Operations.ExpectedFileState(i.FullPath, i.Size, i.LastWriteUtc),
            StringComparer.OrdinalIgnoreCase);
        var report = await _services.FileOperations.RecycleAsync(items.Select(i => i.FullPath).ToList(), expected);
        await RefreshAsync();
        await Dialogs.ReportAsync("moved to the Recycle Bin", report.Succeeded.Count, report.Failed);
    }

    private void SetError(string message)
    {
        _all = [];
        Items.Clear();
        ErrorMessage = message;
        StatusText = string.Empty;
        OnPropertiesChanged(nameof(HasError), nameof(IsEmptyFolder));
    }

    private static List<ExplorerItem> Read(string path, bool includeHidden, CancellationToken ct)
    {
        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = false,
            AttributesToSkip = includeHidden ? 0 : FileAttributes.Hidden | FileAttributes.System,
        };

        // Touch the directory first so permission errors surface as exceptions, not an empty list.
        using (var probe = Directory.EnumerateFileSystemEntries(path).GetEnumerator())
        {
            probe.MoveNext();
        }

        var list = new List<ExplorerItem>();
        foreach (var info in new DirectoryInfo(path).EnumerateFileSystemInfos("*", options))
        {
            ct.ThrowIfCancellationRequested();
            bool isFolder = info is DirectoryInfo;
            list.Add(new ExplorerItem
            {
                Name = info.Name,
                FullPath = info.FullName,
                IsFolder = isFolder,
                Size = info is FileInfo f ? f.Length : 0,
                LastWriteUtc = info.LastWriteTimeUtc,
                CreatedUtc = info.CreationTimeUtc,
                Attributes = info.Attributes,
            });
        }

        return list;
    }

    private void RebuildExtensionFilters()
    {
        string? previous = ExtensionFilterIndex > 0 && ExtensionFilterIndex < ExtensionFilters.Count ? ExtensionFilters[ExtensionFilterIndex] : null;
        ExtensionFilters.Clear();
        ExtensionFilters.Add("All types");
        foreach (var ext in _all.Where(i => !i.IsFolder && i.Extension.Length > 0).Select(i => i.Extension).Distinct().Order(StringComparer.OrdinalIgnoreCase))
        {
            ExtensionFilters.Add(ext);
        }

        int index = previous is null ? 0 : ExtensionFilters.IndexOf(previous);
        ExtensionFilterIndex = Math.Max(0, index);

        // Re-raise so the ComboBox reselects after its items were replaced.
        OnPropertyChanged(nameof(ExtensionFilterIndex));
    }

    private void ApplyView()
    {
        IEnumerable<ExplorerItem> query = _all;
        if (SearchText.Length > 0)
        {
            query = query.Where(i => i.Name.Contains(SearchText, StringComparison.CurrentCultureIgnoreCase));
        }

        if (ExtensionFilterIndex > 0 && ExtensionFilterIndex < ExtensionFilters.Count)
        {
            string ext = ExtensionFilters[ExtensionFilterIndex];
            query = query.Where(i => string.Equals(i.Extension, ext, StringComparison.OrdinalIgnoreCase));
        }

        var sort = (ExplorerSort)SortIndex;
        IOrderedEnumerable<ExplorerItem> ordered = query.OrderByDescending(i => i.IsFolder); // folders first, always
        ordered = (sort, SortDescending) switch
        {
            (ExplorerSort.Size, false) => ordered.ThenBy(i => i.Size),
            (ExplorerSort.Size, true) => ordered.ThenByDescending(i => i.Size),
            (ExplorerSort.Modified, false) => ordered.ThenBy(i => i.LastWriteUtc),
            (ExplorerSort.Modified, true) => ordered.ThenByDescending(i => i.LastWriteUtc),
            (ExplorerSort.Type, false) => ordered.ThenBy(i => i.Extension, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
            (ExplorerSort.Type, true) => ordered.ThenByDescending(i => i.Extension, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
            (_, true) => ordered.ThenByDescending(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
            _ => ordered.ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
        };

        Items.Clear();
        foreach (var item in ordered)
        {
            Items.Add(item);
        }

        int folders = _all.Count(i => i.IsFolder);
        int files = _all.Count - folders;
        StatusText = Items.Count == _all.Count
            ? $"{Fmt.Folders(folders)} · {Fmt.Files(files)} · {Fmt.Bytes(_all.Sum(i => i.Size))}"
            : $"Showing {Fmt.Count(Items.Count)} of {Fmt.Count(_all.Count)} items";
        OnPropertyChanged(nameof(IsEmptyFolder));
    }

    private void BuildCrumbs(string path)
    {
        Crumbs.Clear();
        string? root = Path.GetPathRoot(path);
        if (root is null)
        {
            return;
        }

        Crumbs.Add(new Crumb(root.TrimEnd('\\'), root));
        string current = root;
        foreach (var part in path[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Join(current, part);
            Crumbs.Add(new Crumb(part, current));
        }
    }
}
