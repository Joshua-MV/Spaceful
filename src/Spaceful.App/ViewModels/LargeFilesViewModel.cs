using System.Collections.ObjectModel;
using Spaceful.App.Infrastructure;
using Spaceful.Core.FileSystem;
using Spaceful.Core.Formatting;
using Spaceful.Core.LargeFiles;
using Spaceful.Core.Licensing;
using Spaceful.Core.Operations;

namespace Spaceful.App.ViewModels;

public sealed class LargeFileRow : ObservableObject
{
    public LargeFileRow(LargeFile file) => File = file;

    public LargeFile File { get; }

    public bool IsSelected { get; set => SetProperty(ref field, value); }

    public string Name => File.Name;

    public string Folder => File.Directory;

    public string Path => File.Path;

    public string SizeText => Fmt.Bytes(File.Size);

    public string ModifiedText => Fmt.Date(File.LastWriteUtc);

    public string TypeText => FileCategories.DisplayName(File.Category);

    public string Glyph => Fmt.CategoryGlyph(File.Category);

    public override string ToString() => $"{Name}, {SizeText}";
}

public sealed record ThresholdOption(int Megabytes)
{
    public override string ToString() => Label;

    public string Label => Megabytes >= 1024 ? $"{Megabytes / 1024.0:0.#} GB and larger" : $"{Megabytes} MB and larger";
}

public sealed class LargeFilesViewModel : ScanViewModelBase
{
    private List<LargeFile> _all = [];

    public LargeFilesViewModel(AppServices services) : base(services)
    {
        Location = services.Settings.DefaultScanLocations.FirstOrDefault() ?? KnownFolders.UserProfile;
        SelectedThreshold = Thresholds.FirstOrDefault(t => t.Megabytes == services.Settings.LargeFileThresholdMb) ?? Thresholds[1];
        CustomThresholdMb = services.Settings.LargeFileThresholdMb;
        services.License.Changed += (_, _) => App.MainWindow.DispatcherQueue.TryEnqueue(() =>
        {
            OnPropertiesChanged(nameof(IsAdvanced), nameof(IsLimited));
            ApplyFilter();
        });
    }

    public IReadOnlyList<ThresholdOption> Thresholds { get; } = FreeTierLimits.LargeFileThresholdsMb.Select(m => new ThresholdOption(m)).ToList();

    public IReadOnlyList<string> CategoryFilters { get; } = ["All types", .. FileCategories.All.Select(FileCategories.DisplayName)];

    public IReadOnlyList<string> AgeFilters { get; } = ["Any time", "Not modified in 6 months", "Not modified in 1 year", "Not modified in 2 years"];

    public ObservableCollection<LargeFileRow> Results { get; } = [];

    public string Location { get; set => SetProperty(ref field, value); }

    public ThresholdOption SelectedThreshold { get; set => SetProperty(ref field, value); }

    /// <summary>Premium: any threshold in MB.</summary>
    public double CustomThresholdMb { get; set => SetProperty(ref field, value); }

    public int CategoryFilterIndex
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                ApplyFilter();
            }
        }
    }

    public int AgeFilterIndex
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                ApplyFilter();
            }
        }
    }

    public bool IsAdvanced => Services.License.IsAvailable(Feature.AdvancedLargeFileFilters);

    public bool IsLimited => !Services.License.IsAvailable(Feature.UnlimitedAnalysisResults);

    public bool HasScanned { get; private set => SetProperty(ref field, value); }

    public bool HasResults => Results.Count > 0;

    public bool ShowNoResults => HasScanned && Results.Count == 0 && !IsScanning;

    public string SummaryText { get; private set => SetProperty(ref field, value); } = string.Empty;

    public string HiddenByLimitText { get; private set => SetProperty(ref field, value); } = string.Empty;

    public bool HasHiddenByLimit => HiddenByLimitText.Length > 0;

    public string SelectionText { get; private set => SetProperty(ref field, value); } = string.Empty;

    public bool HasSelection => Results.Any(r => r.IsSelected);

    public async Task ChooseLocationAsync()
    {
        var folder = await Shell.PickFolderAsync(Services.WindowHandle());
        if (folder is not null)
        {
            Location = folder;
        }
    }

    public async Task ScanAsync()
    {
        long minimum = ByteSize.FromMegabytes(IsAdvanced ? Math.Max(1, CustomThresholdMb) : SelectedThreshold.Megabytes);
        var options = new LargeFileOptions
        {
            Roots = [Location],
            MinimumSize = minimum,
            IncludeHidden = Services.Settings.IncludeHiddenFiles,
            Exclusions = Services.Settings.ScanExclusions,
        };

        var result = await RunScanAsync(
            $"Looking for large files in {AnalyzerViewModel.DisplayName(Location)}",
            (progress, pause, ct) => Services.LargeFiles.FindAsync(options, progress, pause, ct));
        if (result is null)
        {
            OnPropertyChanged(nameof(ShowNoResults));
            return;
        }

        _all = [.. result.Files];
        HasScanned = true;
        ApplyFilter();
        Notifier.ScanFinished("Large file search finished", $"Found {Fmt.Files(result.Files.Count)} totalling {Fmt.Bytes(result.TotalBytes)}.");
    }

    public void ApplyFilter()
    {
        IEnumerable<LargeFile> query = _all;
        if (IsAdvanced)
        {
            if (CategoryFilterIndex > 0)
            {
                var category = FileCategories.All[CategoryFilterIndex - 1];
                query = query.Where(f => f.Category == category);
            }

            int days = AgeFilterIndex switch { 1 => 182, 2 => 365, 3 => 730, _ => 0 };
            if (days > 0)
            {
                var cutoff = DateTime.UtcNow.AddDays(-days);
                query = query.Where(f => f.LastWriteUtc < cutoff);
            }
        }

        var list = query.ToList();
        var shown = IsLimited ? list.Take(FreeTierLimits.LargeFileResults).ToList() : list;

        foreach (var row in Results)
        {
            row.PropertyChanged -= RowChanged;
        }

        Results.Clear();
        foreach (var file in shown)
        {
            var row = new LargeFileRow(file);
            row.PropertyChanged += RowChanged;
            Results.Add(row);
        }

        SummaryText = list.Count == 0 ? string.Empty : $"{Fmt.Files(list.Count)} · {Fmt.Bytes(list.Sum(f => f.Size))} in total";
        HiddenByLimitText = list.Count > shown.Count ? $"Showing the {shown.Count} largest of {Fmt.Count(list.Count)}." : string.Empty;
        OnPropertiesChanged(nameof(HasResults), nameof(ShowNoResults), nameof(HasHiddenByLimit));
        UpdateSelection();
    }

    private void RowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => UpdateSelection();

    private void UpdateSelection()
    {
        var selected = Results.Where(r => r.IsSelected).ToList();
        SelectionText = selected.Count == 0 ? string.Empty : $"{selected.Count} selected · {Fmt.Bytes(selected.Sum(r => r.File.Size))}";
        OnPropertyChanged(nameof(HasSelection));
    }

    public void ClearSelection()
    {
        foreach (var row in Results)
        {
            row.IsSelected = false;
        }
    }

    public Task RecycleSelectedAsync()
    {
        var selected = Results.Where(r => r.IsSelected).ToList();
        if (selected.Count > 1 && !Services.License.IsAvailable(Feature.BatchOperations))
        {
            return PremiumFlow.ShowUpgradeAsync(Services.License, "Removing several files at once is part of Spaceful Premium. You can still remove files one at a time.");
        }

        return RecycleAsync(selected);
    }

    public Task RecycleOneAsync(LargeFileRow row) => RecycleAsync([row]);

    private async Task RecycleAsync(IReadOnlyList<LargeFileRow> rows)
    {
        if (rows.Count == 0)
        {
            return;
        }

        var paths = rows.Select(r => r.Path).ToList();
        if (!await Dialogs.ConfirmRecycleAsync(paths, rows.Sum(r => r.File.Size)))
        {
            return;
        }

        var expected = rows.ToDictionary(r => r.Path, r => new ExpectedFileState(r.Path, r.File.Size, r.File.LastWriteUtc), StringComparer.OrdinalIgnoreCase);
        OperationReport report = await Services.FileOperations.RecycleAsync(paths, expected);

        var removed = new HashSet<string>(report.Succeeded, StringComparer.OrdinalIgnoreCase);
        _all.RemoveAll(f => removed.Contains(f.Path));
        ApplyFilter();
        await Dialogs.ReportAsync("moved to the Recycle Bin", report.Succeeded.Count, report.Failed);
    }
}
