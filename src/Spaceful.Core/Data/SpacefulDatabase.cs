using System.Globalization;
using Microsoft.Data.Sqlite;
using Spaceful.Core.Diagnostics;

namespace Spaceful.Core.Data;

/// <summary>
/// Local SQLite store for history and the organisation undo journal. Holds paths and sizes only,
/// never file contents. Every statement is parameterised. A corrupt database is quarantined and
/// recreated rather than crashing the app.
/// </summary>
public sealed class SpacefulDatabase : IDisposable
{
    private const int SchemaVersion = 1;
    private readonly SqliteConnection _connection;
    private readonly Lock _gate = new();

    private SpacefulDatabase(SqliteConnection connection, bool recovered)
    {
        _connection = connection;
        WasRecovered = recovered;
    }

    /// <summary>True when an unreadable database was found, set aside and replaced on open.</summary>
    public bool WasRecovered { get; }

    public static SpacefulDatabase Open(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            return new SpacefulDatabase(OpenAndMigrate(path), recovered: false);
        }
        catch (SqliteException ex)
        {
            Log.Error("database-open", ex);
            Quarantine(path);
            return new SpacefulDatabase(OpenAndMigrate(path), recovered: true);
        }
    }

    /// <summary>In-memory database for tests.</summary>
    internal static SpacefulDatabase OpenInMemory()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        Migrate(connection);
        return new SpacefulDatabase(connection, false);
    }

    private static SqliteConnection OpenAndMigrate(string path)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        };

        var connection = new SqliteConnection(builder.ToString());
        try
        {
            connection.Open();
            using (var check = connection.CreateCommand())
            {
                check.CommandText = "PRAGMA quick_check;";
                string? status = check.ExecuteScalar() as string;
                if (!string.Equals(status, "ok", StringComparison.OrdinalIgnoreCase))
                {
                    throw new SqliteException("Database integrity check failed.", 11);
                }
            }

            Execute(connection, "PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON; PRAGMA secure_delete=ON;");
            Migrate(connection);
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static void Migrate(SqliteConnection connection)
    {
        using var versionCommand = connection.CreateCommand();
        versionCommand.CommandText = "PRAGMA user_version;";
        long version = (long)(versionCommand.ExecuteScalar() ?? 0L);
        if (version >= SchemaVersion)
        {
            return;
        }

        using var tx = connection.BeginTransaction();
        Execute(connection, """
            CREATE TABLE IF NOT EXISTS analysis_history (
                id            INTEGER PRIMARY KEY,
                path          TEXT    NOT NULL,
                analysed_utc  TEXT    NOT NULL,
                total_bytes   INTEGER NOT NULL,
                file_count    INTEGER NOT NULL,
                folder_count  INTEGER NOT NULL,
                categories    TEXT    NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_analysis_time ON analysis_history(analysed_utc DESC);
            CREATE TABLE IF NOT EXISTS recent_location (
                path        TEXT PRIMARY KEY COLLATE NOCASE,
                opened_utc  TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS organise_batch (
                id           INTEGER PRIMARY KEY,
                rule_id      TEXT NOT NULL,
                root         TEXT NOT NULL,
                created_utc  TEXT NOT NULL,
                state        TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS organise_move (
                id           INTEGER PRIMARY KEY,
                batch_id     INTEGER NOT NULL REFERENCES organise_batch(id) ON DELETE CASCADE,
                source       TEXT NOT NULL,
                destination  TEXT NOT NULL,
                state        TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS organise_created_dir (
                batch_id  INTEGER NOT NULL REFERENCES organise_batch(id) ON DELETE CASCADE,
                path      TEXT NOT NULL
            );
            """, tx);
        Execute(connection, $"PRAGMA user_version = {SchemaVersion.ToString(CultureInfo.InvariantCulture)};", tx);
        tx.Commit();
    }

    private static void Execute(SqliteConnection connection, string sql, SqliteTransaction? tx = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void Quarantine(string path)
    {
        SqliteConnection.ClearAllPools();
        string stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            string file = path + suffix;
            if (!File.Exists(file))
            {
                continue;
            }

            try
            {
                File.Move(file, $"{path}.corrupt-{stamp}{suffix}", overwrite: true);
            }
            catch (IOException)
            {
                File.Delete(file);
            }
        }
    }

    /// <summary>Runs work against the connection under a lock (the connection is not thread-safe).</summary>
    internal T Use<T>(Func<SqliteConnection, T> work)
    {
        lock (_gate)
        {
            return work(_connection);
        }
    }

    internal void Use(Action<SqliteConnection> work)
    {
        lock (_gate)
        {
            work(_connection);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _connection.Dispose();
        }
    }
}

internal static class SqliteExtensions
{
    public static SqliteCommand Command(this SqliteConnection connection, string sql, SqliteTransaction? tx = null, params (string Name, object? Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = tx;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return command;
    }

    public static string ToDbTime(this DateTime utc) => utc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    public static DateTime FromDbTime(string value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt) ? dt : DateTime.MinValue;
}
