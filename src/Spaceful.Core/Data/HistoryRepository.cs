using System.Globalization;
using Spaceful.Core.FileSystem;

namespace Spaceful.Core.Data;

public sealed record AnalysisSummary(
    long Id, string Path, DateTime AnalysedUtc, long TotalBytes, long FileCount, long FolderCount,
    IReadOnlyDictionary<FileCategory, long> Categories);

public sealed record RecentLocation(string Path, DateTime OpenedUtc);

/// <summary>Recently analysed folders and recently browsed locations. Bounded and clearable by the user.</summary>
public sealed class HistoryRepository
{
    private const int MaxAnalyses = 50;
    private const int MaxRecents = 30;
    private readonly SpacefulDatabase _db;

    public HistoryRepository(SpacefulDatabase db) => _db = db;

    /// <summary>When false (user setting), nothing new is recorded.</summary>
    public bool Enabled { get; set; } = true;

    public void AddAnalysis(string path, long totalBytes, long files, long folders, IReadOnlyDictionary<FileCategory, long> categories)
    {
        if (!Enabled || !PathSafety.TryNormalize(path, out var normalized))
        {
            return;
        }

        string encoded = string.Join(',', FileCategories.All.Select(c => categories.TryGetValue(c, out var v) ? v.ToString(CultureInfo.InvariantCulture) : "0"));
        _db.Use(c =>
        {
            using var tx = c.BeginTransaction();
            using (var insert = c.Command(
                "INSERT INTO analysis_history(path, analysed_utc, total_bytes, file_count, folder_count, categories) VALUES($p, $t, $b, $f, $d, $c);",
                tx, ("$p", normalized), ("$t", DateTime.UtcNow.ToDbTime()), ("$b", totalBytes), ("$f", files), ("$d", folders), ("$c", encoded)))
            {
                insert.ExecuteNonQuery();
            }

            using (var prune = c.Command(
                "DELETE FROM analysis_history WHERE id NOT IN (SELECT id FROM analysis_history ORDER BY analysed_utc DESC LIMIT $n);",
                tx, ("$n", MaxAnalyses)))
            {
                prune.ExecuteNonQuery();
            }

            tx.Commit();
        });
    }

    public IReadOnlyList<AnalysisSummary> GetRecentAnalyses(int count = 10) => _db.Use(c =>
    {
        using var cmd = c.Command(
            "SELECT id, path, analysed_utc, total_bytes, file_count, folder_count, categories FROM analysis_history ORDER BY analysed_utc DESC LIMIT $n;",
            null, ("$n", Math.Clamp(count, 1, MaxAnalyses)));
        using var reader = cmd.ExecuteReader();
        var list = new List<AnalysisSummary>();
        while (reader.Read())
        {
            list.Add(new AnalysisSummary(
                reader.GetInt64(0),
                reader.GetString(1),
                SqliteExtensions.FromDbTime(reader.GetString(2)),
                Math.Max(0, reader.GetInt64(3)),
                Math.Max(0, reader.GetInt64(4)),
                Math.Max(0, reader.GetInt64(5)),
                DecodeCategories(reader.GetString(6))));
        }

        return (IReadOnlyList<AnalysisSummary>)list;
    });

    /// <summary>The most recent analysis whose path is the given drive root, if any.</summary>
    public AnalysisSummary? GetLatestForPath(string path)
    {
        if (!PathSafety.TryNormalize(path, out var normalized))
        {
            return null;
        }

        return GetRecentAnalyses(MaxAnalyses).FirstOrDefault(a => string.Equals(a.Path, normalized, StringComparison.OrdinalIgnoreCase));
    }

    public void AddRecentLocation(string path)
    {
        if (!Enabled || !PathSafety.TryNormalize(path, out var normalized))
        {
            return;
        }

        _db.Use(c =>
        {
            using var tx = c.BeginTransaction();
            using (var upsert = c.Command(
                "INSERT INTO recent_location(path, opened_utc) VALUES($p, $t) ON CONFLICT(path) DO UPDATE SET opened_utc = excluded.opened_utc;",
                tx, ("$p", normalized), ("$t", DateTime.UtcNow.ToDbTime())))
            {
                upsert.ExecuteNonQuery();
            }

            using (var prune = c.Command(
                "DELETE FROM recent_location WHERE path NOT IN (SELECT path FROM recent_location ORDER BY opened_utc DESC LIMIT $n);",
                tx, ("$n", MaxRecents)))
            {
                prune.ExecuteNonQuery();
            }

            tx.Commit();
        });
    }

    public IReadOnlyList<RecentLocation> GetRecentLocations(int count = 8) => _db.Use(c =>
    {
        using var cmd = c.Command("SELECT path, opened_utc FROM recent_location ORDER BY opened_utc DESC LIMIT $n;", null, ("$n", Math.Clamp(count, 1, MaxRecents)));
        using var reader = cmd.ExecuteReader();
        var list = new List<RecentLocation>();
        while (reader.Read())
        {
            list.Add(new RecentLocation(reader.GetString(0), SqliteExtensions.FromDbTime(reader.GetString(1))));
        }

        return (IReadOnlyList<RecentLocation>)list;
    });

    /// <summary>Removes all analysis history and recent locations.</summary>
    public void Clear() => _db.Use(c =>
    {
        using var tx = c.BeginTransaction();
        using (var a = c.Command("DELETE FROM analysis_history;", tx))
        {
            a.ExecuteNonQuery();
        }

        using (var b = c.Command("DELETE FROM recent_location;", tx))
        {
            b.ExecuteNonQuery();
        }

        tx.Commit();
    });

    internal static IReadOnlyDictionary<FileCategory, long> DecodeCategories(string encoded)
    {
        var result = new Dictionary<FileCategory, long>();
        var parts = encoded.Split(',');
        for (int i = 0; i < FileCategories.All.Count; i++)
        {
            long value = i < parts.Length && long.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : 0;
            result[FileCategories.All[i]] = value;
        }

        return result;
    }
}
