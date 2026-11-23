using System.Collections.ObjectModel;
using Spaceful.App.Infrastructure;
using Spaceful.Core.Duplicates;
using Spaceful.Core.FileSystem;
using Spaceful.Core.Licensing;
using Spaceful.Core.Operations;

namespace Spaceful.App.ViewModels;

public abstract class DuplicateRowBase : ObservableObject;

public sealed class DuplicateGroupRow(DuplicateGroup group, int index) : DuplicateRowBase
{
    public DuplicateGroup Group { get; } = group;

    public string Title => $"{Group.Files[0].Name}";

    public string Detail => $"{Group.Files.Count} identical copies · {Fmt.Bytes(Group.Size)} each · {Fmt.Bytes(Group.ReclaimableBytes)} reclaimable";

    public string Glyph => Fmt.FileGlyph(Group.Files[0].Name);

    public bool IsFirst => index == 0;

    public override string ToString() => $"{Title}, {Detail}";
}

public sealed class DuplicateFileRow(DuplicateFile file, DuplicateGroup group, bool canSelect) : DuplicateRowBase
{
    public DuplicateFile File { get; } = file;

    public DuplicateGroup Group { get; } = group;

    public bool IsSelected { get; set => SetProperty(ref field, value); }

    public string Name => File.Name;

    public string Folder => File.Directory;

    public string Path => File.Path;

    public string ModifiedText => Fmt.DateAndTime(File.LastWriteUtc);

    /// <summary>Selection (and therefore removal) requires Premium.</summary>
    public bool CanSelect { get; } = canSelect;

    public override string ToString() => Path;
}

public sealed class DuplicatesViewModel : ScanViewModelBase
{
    private DuplicateScanResult? _result;

    public DuplicatesViewModel(AppServices services) : base(services)
    {
        var defaults = services.Settings.DefaultScanLocations.Count > 0
            ? services.Settings.DefaultScanLocations
            : [KnownFolders.Downloads, KnownFolders.Documents, KnownFolders.Pictures, KnownFolders.Desktop];
        foreach (var folder in defaults.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            Folders.Add(folder);
        }

        services.License.Changed += (_, _) => App.MainWindow.DispatcherQueue.TryEnqueue(() =>
        {
            OnPropertiesChanged(nameof(IsUnlocked), nameof(IsLocked));
            BuildRows();
        });
    }

    public ObservableCollection<string> Folders { get; } = [];

    public ObservableCollection<DuplicateRowBase> Rows { get; } = [];

    public bool IsUnlocked => Services.License.IsAvailable(Feature.DuplicateFinder);

    public bool IsLocked => !IsUnlocked;

    public bool CanUseAdvancedOptions => Services.License.IsAvailable(Feature.AdvancedScanOptions);

    /// <summary>Ignore files smaller than this (KB). Default skips tiny files that rarely matter.</summary>
    public double MinimumSizeKb { get; set => SetProperty(ref field, value); } = 100;

    public bool IncludeHidden { get; set => SetProperty(ref field, value); }

    /// <summary>Leave node_modules, .git and similar alone. A safety default, available to everyone.</summary>
    public bool SkipDependencyFolders { get; set => SetProperty(ref field, value); } = true;

    public bool HasFolders => Folders.Count > 0;

    public bool HasResult => _result is not null;

    public bool HasGroups => _result is { Groups.Count: > 0 };

    public bool ShowNoDuplicates => _result is { Groups.Count: 0 } && !IsScanning;

    public string HeadlineText => _result is null ? string.Empty :
        _result.Groups.Count == 0 ? "No duplicates found" :
        $"{Fmt.Bytes(_result.ReclaimableBytes)} could be reclaimed";

    public string SummaryText => _result is null ? string.Empty :
        $"{Fmt.Count(_result.DuplicateFileCount)} extra cop{(_result.DuplicateFileCount == 1 ? "y" : "ies")} in {Fmt.Count(_result.Groups.Count)} group{(_result.Groups.Count == 1 ? "" : "s")} · {Fmt.Files(_result.FilesExamined)} examined in {Fmt.Duration(_result.Duration)}" +
        (_result.FilesSkipped > 0 ? $" · {Fmt.Files(_result.FilesSkipped)} skipped (in use or unreadable)" : string.Empty);

    public string PreviewText => _result is null || IsUnlocked || _result.Groups.Count <= FreeTierLimits.DuplicateGroupsPreview
        ? string.Empty
        : $"Showing {FreeTierLimits.DuplicateGroupsPreview} of {Fmt.Count(_result.Groups.Count)} groups.";

    public string SelectionText { get; private set => SetProperty(ref field, value); } = "Nothing selected";

    public bool HasSelection { get; private set => SetProperty(ref field, value); }

    public async Task AddFolderAsync()
    {
        var folder = await Shell.PickFolderAsync(Services.WindowHandle());
        if (folder is null)
        {
            return;
        }

        if (Services.Protected.ShouldSkipByDefault(folder))
        {
            await Dialogs.InfoAsync("That folder is protected", "Spaceful doesn't look for duplicates inside Windows, Program Files or app data, because removing files there can break Windows or your apps.");
            return;
        }

        if (!Folders.Contains(folder, StringComparer.OrdinalIgnoreCase))
        {
            Folders.Add(folder);
            OnPropertyChanged(nameof(HasFolders));
        }
    }

    public void RemoveFolder(string folder)
    {
        Folders.Remove(folder);
        OnPropertyChanged(nameof(HasFolders));
    }

    public async Task ScanAsync()
    {
        if (Folders.Count == 0)
        {
            return;
        }

        var options = new DuplicateScanOptions
        {
            Roots = [.. Folders],
            MinimumSize = CanUseAdvancedOptions ? (long)Math.Max(1, MinimumSizeKb * 1024) : 100 * 1024,
            IncludeHidden = CanUseAdvancedOptions && IncludeHidden,
            SkipDependencyFolders = SkipDependencyFolders,
            Exclusions = Services.Settings.ScanExclusions,
        };

        var result = await RunScanAsync(
            Folders.Count == 1 ? $"Looking for duplicates in {AnalyzerViewModel.DisplayName(Folders[0])}" : $"Looking for duplicates in {Folders.Count} folders",
            (progress, pause, ct) => Services.Duplicates.FindAsync(options, progress, pause, ct));
        if (result is null)
        {
            OnPropertyChanged(nameof(ShowNoDuplicates));
            return;
        }

        _result = result;
        BuildRows();
        Notifier.ScanFinished("Duplicate search finished", HeadlineText);
    }

    private void BuildRows()
    {
        foreach (var row in Rows.OfType<DuplicateFileRow>())
        {
            row.PropertyChanged -= RowChanged;
        }

        Rows.Clear();
        if (_result is not null)
        {
            var groups = IsUnlocked ? _result.Groups : _result.Groups.Take(FreeTierLimits.DuplicateGroupsPreview);
            int index = 0;
            foreach (var group in groups)
            {
                Rows.Add(new DuplicateGroupRow(group, index++));
                foreach (var file in group.Files)
                {
                    var row = new DuplicateFileRow(file, group, IsUnlocked);
                    row.PropertyChanged += RowChanged;
                    Rows.Add(row);
                }
            }
        }

        OnPropertiesChanged(nameof(HasResult), nameof(HasGroups), nameof(ShowNoDuplicates), nameof(HeadlineText), nameof(SummaryText), nameof(PreviewText),
            nameof(IsUnlocked), nameof(IsLocked), nameof(CanUseAdvancedOptions));
        UpdateSelection();
    }

    private void RowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => UpdateSelection();

    private void UpdateSelection()
    {
        var selected = Rows.OfType<DuplicateFileRow>().Where(r => r.IsSelected).ToList();
        HasSelection = selected.Count > 0;
        SelectionText = selected.Count == 0
            ? "Nothing selected"
            : $"{selected.Count} selected · {Fmt.Bytes(selected.Sum(r => r.Group.Size))}";
    }

    /// <summary>Selects every copy except the most recently modified one in each group.</summary>
    public void KeepNewest() => SelectAllBut(g => g.OrderByDescending(r => r.File.LastWriteUtc).First());

    /// <summary>Selects every copy except the oldest one in each group (often the original).</summary>
    public void KeepOldest() => SelectAllBut(g => g.OrderBy(r => r.File.LastWriteUtc).First());

    /// <summary>Selects every copy except the one with the shortest path in each group.</summary>
    public void KeepShortestPath() => SelectAllBut(g => g.OrderBy(r => r.Path.Length).ThenBy(r => r.Path, StringComparer.OrdinalIgnoreCase).First());

    public void ClearSelection()
    {
        foreach (var row in Rows.OfType<DuplicateFileRow>())
        {
            row.IsSelected = false;
        }
    }

    private void SelectAllBut(Func<IEnumerable<DuplicateFileRow>, DuplicateFileRow> keeper)
    {
        if (!IsUnlocked)
        {
            _ = PremiumFlow.ShowUpgradeAsync(Services.License, "Selecting and removing duplicates is part of Spaceful Premium.");
            return;
        }

        foreach (var group in Rows.OfType<DuplicateFileRow>().GroupBy(r => r.Group))
        {
            var keep = keeper(group);
            foreach (var row in group)
            {
                row.IsSelected = !ReferenceEquals(row, keep);
            }
        }
    }

    public async Task RecycleSelectedAsync()
    {
        if (_result is null)
        {
            return;
        }

        if (!IsUnlocked)
        {
            await PremiumFlow.ShowUpgradeAsync(Services.License, "Removing duplicates is part of Spaceful Premium.");
            return;
        }

        var selectedRows = Rows.OfType<DuplicateFileRow>().Where(r => r.IsSelected).ToList();
        if (selectedRows.Count == 0)
        {
            return;
        }

        var selected = selectedRows.Select(r => r.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (FileOperationService.ValidateDuplicateSelection(_result.Groups, selected) is { } problem)
        {
            await Dialogs.InfoAsync("Keep at least one copy", problem);
            return;
        }

        if (!await Dialogs.ConfirmRecycleAsync([.. selected], selectedRows.Sum(r => r.Group.Size)))
        {
            return;
        }

        var expected = selectedRows.ToDictionary(
            r => r.Path,
            r => new ExpectedFileState(r.Path, r.Group.Size, r.File.LastWriteUtc),
            StringComparer.OrdinalIgnoreCase);
        var report = await Services.FileOperations.RecycleAsync([.. selected], expected);

        // Rebuild the result without removed files; groups left with one copy disappear.
        var removed = new HashSet<string>(report.Succeeded, StringComparer.OrdinalIgnoreCase);
        var groups = _result.Groups
            .Select(g => new DuplicateGroup { Hash = g.Hash, Size = g.Size, Files = g.Files.Where(f => !removed.Contains(f.Path)).ToList() })
            .Where(g => g.Files.Count > 1)
            .ToList();
        _result = new DuplicateScanResult
        {
            Groups = groups,
            FilesExamined = _result.FilesExamined,
            FilesHashed = _result.FilesHashed,
            FilesSkipped = _result.FilesSkipped,
            UnreadableFolders = _result.UnreadableFolders,
            Duration = _result.Duration,
        };
        BuildRows();
        await Dialogs.ReportAsync("moved to the Recycle Bin", report.Succeeded.Count, report.Failed);
    }
}
