using System.Collections.ObjectModel;
using Spaceful.App.Infrastructure;
using Spaceful.Core.Analysis;
using Spaceful.Core.FileSystem;
using Spaceful.Core.Licensing;
using Spaceful.Core.Reports;
using Spaceful.Core.Scanning;

namespace Spaceful.App.ViewModels;

public sealed record DriveOption(string Root, string Label, long Used, long Total)
{
    public override string ToString() => Label;

    public string Title => Label;

    public string Detail => $"{Fmt.Bytes(Used)} used of {Fmt.Bytes(Total)}";

    public double UsedFraction => Total > 0 ? (double)Used / Total : 0;
}

public sealed class AnalyzerViewModel : ScanViewModelBase
{
    private long _expectedBytes;

    public AnalyzerViewModel(AppServices services) : base(services)
    {
        services.License.Changed += (_, _) => App.MainWindow.DispatcherQueue.TryEnqueue(RefreshLists);
    }

    public ObservableCollection<DriveOption> Drives { get; } = [];

    public ObservableCollection<FolderRow> LargestFolders { get; } = [];

    public ObservableCollection<FileRow> LargestFiles { get; } = [];

    public ObservableCollection<CategoryRow> Categories { get; } = [];

    public ObservableCollection<ExtensionRow> Extensions { get; } = [];

    /// <summary>Path from the analysed root to the folder currently shown in the treemap.</summary>
    public ObservableCollection<FolderNode> Trail { get; } = [];

    public AnalysisResult? Result { get; private set => SetProperty(ref field, value); }

    public FolderNode? Current { get; private set => SetProperty(ref field, value); }

    public bool HasResult => Result is not null;

    public bool ShowEmptyState => Result is null && !IsScanning;

    public bool IsLimited => !Services.License.IsAvailable(Feature.UnlimitedAnalysisResults);

    public bool CanDrillDown => Services.License.IsAvailable(Feature.TreemapDrillDown);

    public string TotalText => Result is null ? string.Empty : Fmt.Bytes(Result.TotalBytes);

    public string FilesText => Result is null ? string.Empty : Fmt.Count(Result.FileCount);

    public string FoldersText => Result is null ? string.Empty : Fmt.Count(Result.FolderCount);

    public string SummaryText => Result is null
        ? string.Empty
        : $"{Result.RootPath} · analysed {Fmt.RelativeLower(Result.CompletedUtc)} in {Fmt.Duration(Result.Duration)}";

    public string NoticeText
    {
        get
        {
            if (Result is null)
            {
                return string.Empty;
            }

            var parts = new List<string>();
            if (Result.UnreadableFolderCount > 0)
            {
                parts.Add($"{Fmt.Count(Result.UnreadableFolderCount)} folder{(Result.UnreadableFolderCount == 1 ? "" : "s")} couldn't be read because Windows denied access. Their contents aren't included in these totals.");
            }

            if (Result.OnlineOnlyFiles > 0)
            {
                parts.Add($"{Fmt.Files(Result.OnlineOnlyFiles)} ({Fmt.Bytes(Result.OnlineOnlyBytes)}) are online-only cloud files and use no space on this PC, so they're not counted.");
            }

            if (Result.LinksSkipped > 0)
            {
                parts.Add($"{Fmt.Count(Result.LinksSkipped)} linked folder{(Result.LinksSkipped == 1 ? " was" : "s were")} skipped so nothing is counted twice.");
            }

            return string.Join(" ", parts);
        }
    }

    public bool HasNotice => NoticeText.Length > 0;

    public void LoadDrives()
    {
        Drives.Clear();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady || drive.DriveType is not (DriveType.Fixed or DriveType.Removable))
                {
                    continue;
                }

                string label = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? "Local Disk" : drive.VolumeLabel;
                Drives.Add(new DriveOption(drive.RootDirectory.FullName, $"{label} ({drive.Name.TrimEnd('\\')})", drive.TotalSize - drive.TotalFreeSpace, drive.TotalSize));
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    public async Task AnalyzeAsync(string path)
    {
        if (!PathSafety.TryNormalize(path, out var root))
        {
            ErrorMessage = "Choose a valid folder or drive to analyse.";
            OnPropertyChanged(nameof(HasError));
            return;
        }

        _expectedBytes = PathSafety.IsDriveRoot(root) ? Drives.FirstOrDefault(d => string.Equals(d.Root, root, StringComparison.OrdinalIgnoreCase))?.Used ?? 0 : 0;
        OnPropertyChanged(nameof(ShowEmptyState));

        var options = new AnalysisOptions
        {
            IncludeHidden = true,
            IsSystemArea = Services.Protected.ShouldSkipByDefault,
            ShouldSkipDirectory = Services.Settings.ScanExclusions.Count == 0
                ? null
                : dir => Services.Settings.ScanExclusions.Any(e => PathSafety.IsSameOrWithin(dir, e)),
        };

        var result = await RunScanAsync(
            $"Analysing {DisplayName(root)}",
            (progress, pause, ct) => Services.Analyzer.AnalyzeAsync(root, options, progress, pause, ct));

        OnPropertyChanged(nameof(ShowEmptyState));
        if (result is null)
        {
            return;
        }

        Result = result;
        Trail.Clear();
        Trail.Add(result.Root);
        Current = result.Root;
        RefreshLists();

        try
        {
            Services.History.AddAnalysis(
                result.RootPath, result.TotalBytes, result.FileCount, result.FolderCount,
                result.Categories.ToDictionary(c => c.Category, c => c.Bytes));
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
        {
            Core.Diagnostics.Log.Error("history-add", ex);
        }

        Notifier.ScanFinished("Storage analysis finished", $"{DisplayName(root)}: {Fmt.Bytes(result.TotalBytes)} in {Fmt.Files(result.FileCount)}.");
    }

    protected override void OnScanningChanged() => OnPropertyChanged(nameof(ShowEmptyState));

    protected override void OnProgress(ScanProgress p)
    {
        base.OnProgress(p);
        if (p.Phase == ScanPhase.Enumerating && _expectedBytes > 0)
        {
            SetFraction((double)p.BytesScanned / _expectedBytes);
        }
    }

    /// <summary>Shows a sub-folder in the treemap. Premium only beyond the top level.</summary>
    public bool DrillInto(FolderNode node)
    {
        if (!CanDrillDown || node.Children.Count == 0 && node.DirectFileCount == 0)
        {
            return false;
        }

        Trail.Clear();
        for (var n = node; n is not null; n = n.Parent)
        {
            Trail.Insert(0, n);
        }

        Current = node;
        return true;
    }

    public void ShowTrail(FolderNode node) => DrillInto(node);

    /// <summary>Finds a folder in the analysed tree by path and shows it in the map (keyboard-accessible route into the treemap).</summary>
    public bool ShowPath(string path)
    {
        if (Result is null || !PathSafety.IsSameOrWithin(path, Result.RootPath))
        {
            return false;
        }

        var node = Result.Root;
        string rest = PathSafety.Normalize(path)[PathSafety.Normalize(Result.RootPath).Length..].Trim('\\');
        foreach (var part in rest.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            var next = node.Children.FirstOrDefault(c => string.Equals(c.Name, part, StringComparison.OrdinalIgnoreCase));
            if (next is null)
            {
                break;
            }

            node = next;
        }

        return DrillInto(node);
    }

    public void Up()
    {
        if (Current?.Parent is { } parent)
        {
            DrillInto(parent);
        }
    }

    public void RefreshLists()
    {
        OnPropertiesChanged(nameof(HasResult), nameof(IsLimited), nameof(CanDrillDown), nameof(TotalText), nameof(FilesText),
            nameof(FoldersText), nameof(SummaryText), nameof(NoticeText), nameof(HasNotice), nameof(ShowEmptyState));

        LargestFolders.Clear();
        LargestFiles.Clear();
        Categories.Clear();
        Extensions.Clear();
        if (Result is null)
        {
            return;
        }

        int limit = IsLimited ? FreeTierLimits.AnalysisListItems : 500;
        double total = Math.Max(1, Result.TotalBytes);

        foreach (var folder in Result.GetLargestFolders(limit))
        {
            LargestFolders.Add(new FolderRow(folder.Name, folder.FullPath, folder.Size, folder.FileCount, folder.Size / total));
        }

        foreach (var file in Result.LargestFiles.Take(limit))
        {
            LargestFiles.Add(new FileRow(file.Name, file.FullPath, file.Size, file.LastWriteUtc));
        }

        foreach (var c in Result.Categories.Where(c => c.Files > 0))
        {
            Categories.Add(new CategoryRow(c.Category, c.Bytes, c.Files, c.Bytes / total, Swatches.For(c.Category)));
        }

        foreach (var e in Result.Extensions.Take(limit))
        {
            Extensions.Add(new ExtensionRow(e.Extension, e.Bytes, e.Files, e.Bytes / total));
        }
    }

    public async Task ExportAsync(bool html)
    {
        if (Result is null)
        {
            return;
        }

        if (!Services.License.IsAvailable(Feature.ExportReports))
        {
            await PremiumFlow.ShowUpgradeAsync(Services.License, "Exporting storage reports is part of Spaceful Premium.");
            return;
        }

        string name = $"Spaceful report {DateTime.Now:yyyy-MM-dd}";
        string? target = html
            ? await Shell.PickSaveFileAsync(Services.WindowHandle(), name, "Web page", ".html")
            : await Shell.PickSaveFileAsync(Services.WindowHandle(), name, "CSV spreadsheet", ".csv");
        if (target is null)
        {
            return;
        }

        try
        {
            string content = html ? ReportExporter.ToHtml(Result) : ReportExporter.ToCsv(Result);
            await File.WriteAllTextAsync(target, content, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            Shell.Reveal(target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await Dialogs.InfoAsync("Couldn't save the report", "Spaceful couldn't write to that location. Choose another folder and try again.");
        }
    }

    public static string DisplayName(string path) =>
        PathSafety.IsDriveRoot(path) ? path : Path.GetFileName(path);
}
