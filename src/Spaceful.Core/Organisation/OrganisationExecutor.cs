using Spaceful.Core.Data;
using Spaceful.Core.Diagnostics;
using Spaceful.Core.FileSystem;
using Spaceful.Core.Operations;

namespace Spaceful.Core.Organisation;

public sealed record OrganiseBatch(long Id, string RuleId, string Root, DateTime CreatedUtc, string State, int MoveCount);

public sealed class ApplyResult
{
    public long BatchId { get; init; }

    public int Moved { get; set; }

    public List<OperationFailure> Failed { get; } = [];
}

public sealed class UndoResult
{
    public int Restored { get; set; }

    public List<OperationFailure> Failed { get; } = [];
}

/// <summary>
/// Applies reviewed organisation plans and undoes them. Before any file moves, the full list of
/// intended moves is written to the journal in one transaction; each move is then marked done.
/// If Spaceful closes mid-way, the journal still knows exactly what moved, so undo remains possible.
/// Moves never overwrite: if a destination appears after planning, that file is left in place.
/// </summary>
public sealed class OrganisationExecutor
{
    private const string Pending = "pending";
    private const string Done = "done";
    private const string Failed = "failed";
    private const string Undone = "undone";

    private readonly SpacefulDatabase _db;
    private readonly ProtectedLocations _protected;

    public OrganisationExecutor(SpacefulDatabase db, ProtectedLocations protectedLocations)
    {
        _db = db;
        _protected = protectedLocations;
    }

    public Task<ApplyResult> ApplyAsync(OrganisationPlan plan, IReadOnlyList<PlannedMove> selected) => Task.Run(() => Apply(plan, selected));

    internal ApplyResult Apply(OrganisationPlan plan, IReadOnlyList<PlannedMove> selected)
    {
        string root = PathSafety.Normalize(plan.Root);
        if (_protected.GetModificationBlockReason(root) is { } reason)
        {
            throw new InvalidOperationException(reason);
        }

        // Validate every move before touching anything.
        var moves = selected.Where(m =>
            PathSafety.IsStrictlyWithin(m.Source, root) &&
            PathSafety.IsStrictlyWithin(m.Destination, root) &&
            string.Equals(Path.GetDirectoryName(PathSafety.Normalize(m.Source)), root, StringComparison.OrdinalIgnoreCase)).ToList();

        long batchId = 0;
        var moveIds = new List<long>();
        _db.Use(c =>
        {
            using var tx = c.BeginTransaction();
            using (var insert = c.Command(
                "INSERT INTO organise_batch(rule_id, root, created_utc, state) VALUES($r, $root, $t, 'applying'); SELECT last_insert_rowid();",
                tx, ("$r", plan.RuleId), ("$root", root), ("$t", DateTime.UtcNow.ToDbTime())))
            {
                batchId = (long)insert.ExecuteScalar()!;
            }

            foreach (var move in moves)
            {
                using var op = c.Command(
                    "INSERT INTO organise_move(batch_id, source, destination, state) VALUES($b, $s, $d, $st); SELECT last_insert_rowid();",
                    tx, ("$b", batchId), ("$s", move.Source), ("$d", move.Destination), ("$st", Pending));
                moveIds.Add((long)op.ExecuteScalar()!);
            }

            tx.Commit();
        });

        var result = new ApplyResult { BatchId = batchId };
        var createdDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < moves.Count; i++)
        {
            var move = moves[i];
            string state;
            try
            {
                if (!File.Exists(move.Source))
                {
                    throw new FileNotFoundException();
                }

                string dir = Path.GetDirectoryName(move.Destination)!;
                if (!Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                    createdDirs.Add(dir);
                    RecordCreatedDir(batchId, dir);
                }

                File.Move(move.Source, move.Destination, overwrite: false);
                state = Done;
                result.Moved++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                state = Failed;
                result.Failed.Add(new OperationFailure(move.Source, Describe(ex)));
            }

            SetMoveState(moveIds[i], state);
        }

        SetBatchState(batchId, result.Moved > 0 ? "applied" : "empty");
        return result;
    }

    public Task<UndoResult> UndoAsync(long batchId) => Task.Run(() => Undo(batchId));

    internal UndoResult Undo(long batchId)
    {
        var result = new UndoResult();
        var ops = _db.Use(c =>
        {
            using var cmd = c.Command("SELECT id, source, destination FROM organise_move WHERE batch_id = $b AND state = $s ORDER BY id DESC;", null, ("$b", batchId), ("$s", Done));
            using var reader = cmd.ExecuteReader();
            var list = new List<(long Id, string Source, string Destination)>();
            while (reader.Read())
            {
                list.Add((reader.GetInt64(0), reader.GetString(1), reader.GetString(2)));
            }

            return list;
        });

        foreach (var (id, source, destination) in ops)
        {
            try
            {
                if (!File.Exists(destination))
                {
                    result.Failed.Add(new OperationFailure(destination, "The file is no longer where Spaceful put it."));
                    continue;
                }

                if (File.Exists(source) || Directory.Exists(source))
                {
                    result.Failed.Add(new OperationFailure(source, "Another item now uses the original name, so this file was left where it is."));
                    continue;
                }

                File.Move(destination, source, overwrite: false);
                SetMoveState(id, Undone);
                result.Restored++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                result.Failed.Add(new OperationFailure(destination, Describe(ex)));
            }
        }

        // Remove folders Spaceful created, but only if they are now empty.
        var dirs = _db.Use(c =>
        {
            using var cmd = c.Command("SELECT path FROM organise_created_dir WHERE batch_id = $b;", null, ("$b", batchId));
            using var reader = cmd.ExecuteReader();
            var list = new List<string>();
            while (reader.Read())
            {
                list.Add(reader.GetString(0));
            }

            return list;
        });

        foreach (var dir in dirs)
        {
            try
            {
                if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                {
                    Directory.Delete(dir, recursive: false);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Error("organise-undo-dir", ex);
            }
        }

        SetBatchState(batchId, result.Failed.Count == 0 ? "undone" : "partially-undone");
        return result;
    }

    public IReadOnlyList<OrganiseBatch> GetHistory(int count = 20) => _db.Use(c =>
    {
        using var cmd = c.Command("""
            SELECT b.id, b.rule_id, b.root, b.created_utc, b.state,
                   (SELECT COUNT(*) FROM organise_move m WHERE m.batch_id = b.id AND m.state = 'done')
            FROM organise_batch b
            WHERE b.state IN ('applied', 'partially-undone', 'applying')
            ORDER BY b.created_utc DESC LIMIT $n;
            """, null, ("$n", Math.Clamp(count, 1, 100)));
        using var reader = cmd.ExecuteReader();
        var list = new List<OrganiseBatch>();
        while (reader.Read())
        {
            list.Add(new OrganiseBatch(reader.GetInt64(0), reader.GetString(1), reader.GetString(2), SqliteExtensions.FromDbTime(reader.GetString(3)), reader.GetString(4), reader.GetInt32(5)));
        }

        return (IReadOnlyList<OrganiseBatch>)list.Where(b => b.MoveCount > 0).ToList();
    });

    private void RecordCreatedDir(long batchId, string dir) => _db.Use(c =>
    {
        using var cmd = c.Command("INSERT INTO organise_created_dir(batch_id, path) VALUES($b, $p);", null, ("$b", batchId), ("$p", dir));
        cmd.ExecuteNonQuery();
    });

    private void SetMoveState(long id, string state) => _db.Use(c =>
    {
        using var cmd = c.Command("UPDATE organise_move SET state = $s WHERE id = $id;", null, ("$s", state), ("$id", id));
        cmd.ExecuteNonQuery();
    });

    private void SetBatchState(long id, string state) => _db.Use(c =>
    {
        using var cmd = c.Command("UPDATE organise_batch SET state = $s WHERE id = $id;", null, ("$s", state), ("$id", id));
        cmd.ExecuteNonQuery();
    });

    private static string Describe(Exception ex) => ex switch
    {
        FileNotFoundException => "The file no longer exists.",
        UnauthorizedAccessException => "You don't have permission to move this file.",
        IOException io when io.HResult is unchecked((int)0x80070020) or unchecked((int)0x80070021) => "The file is open in another app.",
        IOException io when io.HResult == unchecked((int)0x800700B7) || io.HResult == unchecked((int)0x80070050) => "A file with that name already exists, so it was left in place.",
        _ => "The file couldn't be moved.",
    };
}
