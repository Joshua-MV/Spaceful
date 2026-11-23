namespace Spaceful.Core.Licensing;

public enum LicenseTier
{
    Free,
    Premium,
}

/// <summary>Every capability that the free/premium split can affect.</summary>
public enum Feature
{
    BasicBrowsing,
    StorageOverview,
    StorageAnalysis,
    LargeFileDiscovery,
    FileDetails,
    SingleFileRecycle,

    UnlimitedAnalysisResults,
    TreemapDrillDown,
    DuplicateFinder,
    AdvancedLargeFileFilters,
    SmartOrganisation,
    AdvancedFilteringAndSorting,
    BatchOperations,
    ExportReports,
    AdvancedScanOptions,
}

/// <summary>
/// The single place where the free/premium split is defined. Change the table to move a feature
/// between tiers; no other code needs to change.
/// </summary>
public static class EntitlementPolicy
{
    private static readonly Dictionary<Feature, LicenseTier> RequiredTier = new()
    {
        [Feature.BasicBrowsing] = LicenseTier.Free,
        [Feature.StorageOverview] = LicenseTier.Free,
        [Feature.StorageAnalysis] = LicenseTier.Free,
        [Feature.LargeFileDiscovery] = LicenseTier.Free,
        [Feature.FileDetails] = LicenseTier.Free,
        [Feature.SingleFileRecycle] = LicenseTier.Free,

        [Feature.UnlimitedAnalysisResults] = LicenseTier.Premium,
        [Feature.TreemapDrillDown] = LicenseTier.Premium,
        [Feature.DuplicateFinder] = LicenseTier.Premium,
        [Feature.AdvancedLargeFileFilters] = LicenseTier.Premium,
        [Feature.SmartOrganisation] = LicenseTier.Premium,
        [Feature.AdvancedFilteringAndSorting] = LicenseTier.Premium,
        [Feature.BatchOperations] = LicenseTier.Premium,
        [Feature.ExportReports] = LicenseTier.Premium,
        [Feature.AdvancedScanOptions] = LicenseTier.Premium,
    };

    public static LicenseTier RequiredTierFor(Feature feature) =>
        RequiredTier.TryGetValue(feature, out var tier) ? tier : LicenseTier.Premium; // unknown features fail closed

    public static bool IsAvailable(Feature feature, LicenseTier tier) => tier >= RequiredTierFor(feature);

    public static IReadOnlyCollection<Feature> Configured => RequiredTier.Keys;
}

/// <summary>Limits applied in the free tier. Generous enough to be genuinely useful.</summary>
public static class FreeTierLimits
{
    /// <summary>Items shown in each analysis list (largest folders, files, types).</summary>
    public const int AnalysisListItems = 10;

    /// <summary>Large-file results shown.</summary>
    public const int LargeFileResults = 25;

    /// <summary>Duplicate groups shown as a preview.</summary>
    public const int DuplicateGroupsPreview = 3;

    /// <summary>Thresholds (MB) offered in the free large-file finder.</summary>
    public static IReadOnlyList<int> LargeFileThresholdsMb { get; } = [100, 500, 1024];
}
