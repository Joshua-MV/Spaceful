using System.Collections.ObjectModel;
using Spaceful.App.Infrastructure;
using Spaceful.Core.Data;
using Spaceful.Core.Diagnostics;
using Spaceful.Core.FileSystem;

namespace Spaceful.App.ViewModels;

public sealed record RecentAnalysisRow(AnalysisSummary Summary)
{
    public string Name => AnalyzerViewModel.DisplayName(Summary.Path);

    public string Path => Summary.Path;

    public string Detail => $"{Fmt.Bytes(Summary.TotalBytes)} · {Fmt.Files(Summary.FileCount)}";

    public string When => Fmt.Relative(Summary.AnalysedUtc);

    public override string ToString() => Name;
}

public sealed record RecentLocationRow(RecentLocation Location)
{
    public string Name => AnalyzerViewModel.DisplayName(Location.Path) is { Length: > 0 } n ? n : Location.Path;

    public string Path => Location.Path;

    public string When => Fmt.Relative(Location.OpenedUtc);

    public override string ToString() => Name;
}

/// <summary>
/// Everything on the dashboard comes from the live drive state or from analyses the user ran.
/// Nothing is scanned automatically when Spaceful starts.
/// </summary>
public sealed class DashboardViewModel(AppServices services) : ObservableObject
{
    public ObservableCollection<DriveOption> Drives { get; } = [];

    public ObservableCollection<CategoryRow> Breakdown { get; } = [];

    public ObservableCollection<RecentAnalysisRow> RecentAnalyses { get; } = [];

    public ObservableCollection<RecentLocationRow> RecentLocations { get; } = [];

    public string Greeting => DateTime.Now.Hour switch
    {
        < 5 => "Working late",
        < 12 => "Good morning",
        < 18 => "Good afternoon",
        _ => "Good evening",
    };

    public string SystemDriveRoot { get; private set; } = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";

    public string FreeText { get; private set => SetProperty(ref field, value); } = string.Empty;

    public string CapacityText { get; private set => SetProperty(ref field, value); } = string.Empty;

    public double UsedFraction { get; private set => SetProperty(ref field, value); }

    public string BreakdownCaption { get; private set => SetProperty(ref field, value); } = string.Empty;

    public bool HasBreakdown => Breakdown.Count > 0;

    public bool HasRecentAnalyses => RecentAnalyses.Count > 0;

    public bool HasRecentLocations => RecentLocations.Count > 0;

    public long BreakdownTotal { get; private set; }

    public void Refresh()
    {
        LoadDrives();
        LoadHistory();
        OnPropertyChanged(nameof(Greeting));
    }

    private void LoadDrives()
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
                var option = new DriveOption(drive.RootDirectory.FullName, $"{label} ({drive.Name.TrimEnd('\\')})", drive.TotalSize - drive.TotalFreeSpace, drive.TotalSize);
                Drives.Add(option);

                if (string.Equals(option.Root, SystemDriveRoot, StringComparison.OrdinalIgnoreCase))
                {
                    FreeText = Fmt.Bytes(drive.AvailableFreeSpace);
                    CapacityText = $"free of {Fmt.Bytes(drive.TotalSize)} on {option.Label}";
                    UsedFraction = option.UsedFraction;
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        if (FreeText.Length == 0 && Drives.FirstOrDefault() is { } first)
        {
            SystemDriveRoot = first.Root;
            FreeText = Fmt.Bytes(first.Total - first.Used);
            CapacityText = $"free of {Fmt.Bytes(first.Total)} on {first.Label}";
            UsedFraction = first.UsedFraction;
        }
    }

    private void LoadHistory()
    {
        RecentAnalyses.Clear();
        RecentLocations.Clear();
        Breakdown.Clear();
        BreakdownTotal = 0;
        try
        {
            // Show only the latest analysis of each location.
            var analyses = services.History.GetRecentAnalyses(20)
                .DistinctBy(a => a.Path, StringComparer.OrdinalIgnoreCase)
                .Take(6)
                .ToList();
            foreach (var a in analyses)
            {
                RecentAnalyses.Add(new RecentAnalysisRow(a));
            }

            foreach (var location in services.History.GetRecentLocations(6))
            {
                RecentLocations.Add(new RecentLocationRow(location));
            }

            // Breakdown: the latest whole-drive analysis, preferring the system drive.
            var source = services.History.GetLatestForPath(SystemDriveRoot)
                         ?? analyses.FirstOrDefault(a => PathSafety.IsDriveRoot(a.Path))
                         ?? analyses.FirstOrDefault();
            if (source is not null)
            {
                BreakdownTotal = Math.Max(1, source.TotalBytes);
                foreach (var (category, bytes) in source.Categories.Where(c => c.Value > 0).OrderByDescending(c => c.Value))
                {
                    Breakdown.Add(new CategoryRow(category, bytes, 0, (double)bytes / BreakdownTotal, Swatches.For(category)));
                }

                BreakdownCaption = $"From your analysis of {AnalyzerViewModel.DisplayName(source.Path)}, {Fmt.RelativeLower(source.AnalysedUtc)}";
            }
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
        {
            Log.Error("dashboard-history", ex);
        }

        OnPropertiesChanged(nameof(HasBreakdown), nameof(HasRecentAnalyses), nameof(HasRecentLocations));
    }
}
