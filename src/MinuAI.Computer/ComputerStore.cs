using Microsoft.Data.Sqlite;

namespace MinuAI.Computer;

public sealed record ComputerRun(
    string Id,
    string Goal,
    string Model,
    string Mode,
    string Status,
    string Report,
    string Language,
    bool Vision,
    long CreatedAt,
    long UpdatedAt);

public sealed record ComputerEvent(
    long Seq,
    string RunId,
    string Type,
    string Text,
    string Status,
    long CreatedAt);

public sealed record ComputerRequest(
    string Goal,
    string Model,
    string Mode,
    string Language,
    bool Vision);

public sealed record ComputerHit(
    string RunId,
    string Kind,
    string Snippet,
    long CreatedAt);

/// <summary>SQLite history for Computer Use runs and their event log.</summary>
public sealed class ComputerStore : IDisposable
{
    private const string Schema = """
        CREATE TABLE IF NOT EXISTS computer_runs (
          id TEXT PRIMARY KEY,
          goal TEXT NOT NULL,
          model TEXT NOT NULL,
          mode TEXT NOT NULL,
          status TEXT NOT NULL,
          report TEXT NOT NULL DEFAULT '',
          language TEXT NOT NULL DEFAULT 'fa',
          vision INTEGER NOT NULL DEFAULT 0,
          created_at INTEGER NOT NULL,
          updated_at INTEGER NOT NULL
        );
        CREATE TABLE IF NOT EXISTS computer_events (
          seq INTEGER PRIMARY KEY AUTOINCREMENT,
          run_id TEXT NOT NULL,
          type TEXT NOT NULL,
          text TEXT NOT NULL DEFAULT '',
          status TEXT NOT NULL DEFAULT '',
          created_at INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS idx_computer_events_run ON computer_events(run_id, seq);
        """;

    private readonly object _gate = new();
    private readonly SqliteConnection _db;

    public ComputerStore(string dataDir)
    {
        Directory.CreateDirectory(dataDir);
        _db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(dataDir, "computer.db"),
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString());
        _db.Open();
        using (var pragma = _db.CreateCommand())
        {
            pragma.CommandText = "PRAGMA journal_mode=WAL;";
            pragma.ExecuteNonQuery();
        }
        using (var schema = _db.CreateCommand())
        {
            schema.CommandText = Schema;
            schema.ExecuteNonQuery();
        }
    }

    public ComputerRun Create(ComputerRequest request)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var run = new ComputerRun("cur_" + Guid.NewGuid().ToString("n")[..12],
            request.Goal.Trim(), request.Model, request.Mode == "auto" ? "auto" : "manual",
            "queued", "", request.Language == "en" ? "en" : "fa", request.Vision, now, now);

        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                INSERT INTO computer_runs
                  (id, goal, model, mode, status, report, language, vision, created_at, updated_at)
                VALUES ($id, $goal, $model, $mode, 'queued', '', $language, $vision, $now, $now)
                """;
            cmd.Parameters.AddWithValue("$id", run.Id);
            cmd.Parameters.AddWithValue("$goal", run.Goal);
            cmd.Parameters.AddWithValue("$model", run.Model);
            cmd.Parameters.AddWithValue("$mode", run.Mode);
            cmd.Parameters.AddWithValue("$language", run.Language);
            cmd.Parameters.AddWithValue("$vision", run.Vision ? 1 : 0);
            cmd.Parameters.AddWithValue("$now", now);
            cmd.ExecuteNonQuery();
        }
        return run;
    }

    public List<ComputerRun> Runs()
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                SELECT id, goal, model, mode, status, report, language, vision, created_at, updated_at
                FROM computer_runs ORDER BY created_at DESC
                """;
            using var reader = cmd.ExecuteReader();
            var list = new List<ComputerRun>();
            while (reader.Read()) list.Add(Read(reader));
            return list;
        }
    }

    public ComputerRun? Run(string id)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                SELECT id, goal, model, mode, status, report, language, vision, created_at, updated_at
                FROM computer_runs WHERE id=$id
                """;
            cmd.Parameters.AddWithValue("$id", id);
            using var reader = cmd.ExecuteReader();
            return reader.Read() ? Read(reader) : null;
        }
    }

    public void SetStatus(string id, string status)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "UPDATE computer_runs SET status=$status, updated_at=$now WHERE id=$id";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$status", status);
            cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            cmd.ExecuteNonQuery();
        }
    }

    public void Finish(string id, string status, string report)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText =
                "UPDATE computer_runs SET status=$status, report=$report, updated_at=$now WHERE id=$id";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$status", status);
            cmd.Parameters.AddWithValue("$report", report);
            cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            cmd.ExecuteNonQuery();
        }
    }

    public bool Delete(string id)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "DELETE FROM computer_runs WHERE id=$id";
            cmd.Parameters.AddWithValue("$id", id);
            var removed = cmd.ExecuteNonQuery() > 0;
            using var events = _db.CreateCommand();
            events.CommandText = "DELETE FROM computer_events WHERE run_id=$id";
            events.Parameters.AddWithValue("$id", id);
            events.ExecuteNonQuery();
            return removed;
        }
    }

    public void AddEvent(string runId, string type, string text, string status)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                INSERT INTO computer_events (run_id, type, text, status, created_at)
                VALUES ($run, $type, $text, $status, $now)
                """;
            cmd.Parameters.AddWithValue("$run", runId);
            cmd.Parameters.AddWithValue("$type", type);
            cmd.Parameters.AddWithValue("$text", text);
            cmd.Parameters.AddWithValue("$status", status);
            cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            cmd.ExecuteNonQuery();
        }
    }

    public List<ComputerEvent> Events(string runId, long afterSeq)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                SELECT seq, run_id, type, text, status, created_at
                FROM computer_events WHERE run_id=$run AND seq > $after ORDER BY seq
                """;
            cmd.Parameters.AddWithValue("$run", runId);
            cmd.Parameters.AddWithValue("$after", afterSeq);
            using var reader = cmd.ExecuteReader();
            var list = new List<ComputerEvent>();
            while (reader.Read())
                list.Add(new ComputerEvent(reader.GetInt64(0), reader.GetString(1),
                    reader.GetString(2), reader.GetString(3), reader.GetString(4),
                    reader.GetInt64(5)));
            return list;
        }
    }

    public void Dispose()
    {
        lock (_gate) _db.Dispose();
    }

    /// <summary>Searches run goals/reports and the action log.</summary>
    public List<ComputerHit> Search(string query, int limit = 30)
    {
        var hits = new List<ComputerHit>();
        if (string.IsNullOrWhiteSpace(query)) return hits;
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                SELECT id, 'run', goal || ' ' || report, created_at
                FROM computer_runs WHERE goal LIKE $q OR report LIKE $q
                UNION ALL
                SELECT run_id, 'event', text, created_at
                FROM computer_events WHERE text LIKE $q
                LIMIT $limit
                """;
            cmd.Parameters.AddWithValue("$q", "%" + query.Trim() + "%");
            cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 200));
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var text = reader.GetString(2);
                var compact = text.Replace('\n', ' ').Replace('\r', ' ');
                hits.Add(new ComputerHit(reader.GetString(0), reader.GetString(1),
                    compact.Length <= 200 ? compact : compact[..200] + "…", reader.GetInt64(3)));
            }
        }
        return hits;
    }

    private static ComputerRun Read(SqliteDataReader reader) => new(
        reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
        reader.GetString(4), reader.GetString(5), reader.GetString(6), reader.GetInt64(7) != 0,
        reader.GetInt64(8), reader.GetInt64(9));
}
