using Microsoft.Data.Sqlite;

namespace MinuAI.Agent;

public sealed record CoworkRun(
    string Id,
    string Title,
    string Goal,
    string Workspace,
    string Model,
    string Status,
    int MaxParallel,
    bool AllowShell,
    string Language,
    string Report,
    long CreatedAt,
    long UpdatedAt);

public sealed record CoworkTask(
    string Id,
    string RunId,
    int Seq,
    string Title,
    string Input,
    string Acceptance,
    string Status,
    string Output,
    string Review,
    bool ReviewPass,
    int Steps,
    string Files,
    long CreatedAt,
    long UpdatedAt);

public sealed record CoworkEvent(
    long Seq,
    string RunId,
    string Type,
    string TaskId,
    string Text,
    string Status,
    long CreatedAt);

public sealed record CoworkRequest(
    string Title,
    string Goal,
    string Workspace,
    string Model,
    int MaxParallel,
    bool AllowShell,
    string Language);

public sealed record CoworkHit(
    string RunId,
    string RunTitle,
    string Kind,
    string Snippet,
    long CreatedAt);

/// <summary>SQLite persistence for Cowork runs, tasks and their event log.</summary>
public sealed class CoworkStore : IDisposable
{
    private const string Schema = """
        CREATE TABLE IF NOT EXISTS cowork_runs (
          id TEXT PRIMARY KEY,
          title TEXT NOT NULL,
          goal TEXT NOT NULL,
          workspace TEXT NOT NULL,
          model TEXT NOT NULL,
          status TEXT NOT NULL,
          max_parallel INTEGER NOT NULL,
          allow_shell INTEGER NOT NULL,
          language TEXT NOT NULL DEFAULT 'fa',
          report TEXT NOT NULL DEFAULT '',
          created_at INTEGER NOT NULL,
          updated_at INTEGER NOT NULL
        );
        CREATE TABLE IF NOT EXISTS cowork_tasks (
          id TEXT PRIMARY KEY,
          run_id TEXT NOT NULL REFERENCES cowork_runs(id) ON DELETE CASCADE,
          seq INTEGER NOT NULL,
          title TEXT NOT NULL,
          input TEXT NOT NULL,
          acceptance TEXT NOT NULL,
          status TEXT NOT NULL,
          output TEXT NOT NULL DEFAULT '',
          review TEXT NOT NULL DEFAULT '',
          review_pass INTEGER NOT NULL DEFAULT 0,
          steps INTEGER NOT NULL DEFAULT 0,
          files TEXT NOT NULL DEFAULT '',
          created_at INTEGER NOT NULL,
          updated_at INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS idx_cowork_tasks_run ON cowork_tasks(run_id, seq);
        CREATE TABLE IF NOT EXISTS cowork_events (
          seq INTEGER PRIMARY KEY AUTOINCREMENT,
          run_id TEXT NOT NULL,
          type TEXT NOT NULL,
          task_id TEXT NOT NULL DEFAULT '',
          text TEXT NOT NULL DEFAULT '',
          status TEXT NOT NULL DEFAULT '',
          created_at INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS idx_cowork_events_run ON cowork_events(run_id, seq);
        """;

    private readonly object _gate = new();
    private readonly SqliteConnection _db;

    public CoworkStore(string dataDir)
    {
        Directory.CreateDirectory(dataDir);
        _db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(dataDir, "cowork.db"),
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString());
        _db.Open();
        using (var pragma = _db.CreateCommand())
        {
            pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON;";
            pragma.ExecuteNonQuery();
        }
        using (var schema = _db.CreateCommand())
        {
            schema.CommandText = Schema;
            schema.ExecuteNonQuery();
        }
    }

    public string DatabasePath => _db.DataSource;

    public CoworkRun Create(CoworkRequest request)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var run = new CoworkRun(
            "cwr_" + Guid.NewGuid().ToString("n")[..12],
            string.IsNullOrWhiteSpace(request.Title) ? Shorten(request.Goal, 60) : request.Title.Trim(),
            request.Goal.Trim(),
            request.Workspace,
            request.Model,
            "queued",
            Math.Clamp(request.MaxParallel, 1, 4),
            request.AllowShell,
            request.Language == "en" ? "en" : "fa",
            "",
            now, now);

        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                INSERT INTO cowork_runs
                  (id, title, goal, workspace, model, status, max_parallel, allow_shell,
                   language, report, created_at, updated_at)
                VALUES ($id, $title, $goal, $workspace, $model, $status, $parallel, $shell,
                        $language, '', $created, $updated)
                """;
            cmd.Parameters.AddWithValue("$id", run.Id);
            cmd.Parameters.AddWithValue("$title", run.Title);
            cmd.Parameters.AddWithValue("$goal", run.Goal);
            cmd.Parameters.AddWithValue("$workspace", run.Workspace);
            cmd.Parameters.AddWithValue("$model", run.Model);
            cmd.Parameters.AddWithValue("$status", run.Status);
            cmd.Parameters.AddWithValue("$parallel", run.MaxParallel);
            cmd.Parameters.AddWithValue("$shell", run.AllowShell ? 1 : 0);
            cmd.Parameters.AddWithValue("$language", run.Language);
            cmd.Parameters.AddWithValue("$created", now);
            cmd.Parameters.AddWithValue("$updated", now);
            cmd.ExecuteNonQuery();
        }
        return run;
    }

    public List<CoworkRun> Runs()
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                SELECT id, title, goal, workspace, model, status, max_parallel, allow_shell,
                       language, report, created_at, updated_at
                FROM cowork_runs ORDER BY created_at DESC
                """;
            using var reader = cmd.ExecuteReader();
            var list = new List<CoworkRun>();
            while (reader.Read()) list.Add(ReadRun(reader));
            return list;
        }
    }

    public CoworkRun? Run(string id)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                SELECT id, title, goal, workspace, model, status, max_parallel, allow_shell,
                       language, report, created_at, updated_at
                FROM cowork_runs WHERE id=$id
                """;
            cmd.Parameters.AddWithValue("$id", id);
            using var reader = cmd.ExecuteReader();
            return reader.Read() ? ReadRun(reader) : null;
        }
    }

    public void SetStatus(string id, string status)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "UPDATE cowork_runs SET status=$status, updated_at=$now WHERE id=$id";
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
                "UPDATE cowork_runs SET status=$status, report=$report, updated_at=$now WHERE id=$id";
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
            cmd.CommandText = "DELETE FROM cowork_runs WHERE id=$id";
            cmd.Parameters.AddWithValue("$id", id);
            var removed = cmd.ExecuteNonQuery() > 0;
            using var events = _db.CreateCommand();
            events.CommandText = "DELETE FROM cowork_events WHERE run_id=$id";
            events.Parameters.AddWithValue("$id", id);
            events.ExecuteNonQuery();
            return removed;
        }
    }

    public CoworkTask AddTask(string runId, int seq, string title, string input, string acceptance)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var task = new CoworkTask("cwt_" + Guid.NewGuid().ToString("n")[..12], runId, seq,
            title, input, acceptance, "queued", "", "", false, 0, "", now, now);
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                INSERT INTO cowork_tasks
                  (id, run_id, seq, title, input, acceptance, status, output, review,
                   review_pass, steps, created_at, updated_at)
                VALUES ($id, $run, $seq, $title, $input, $acceptance, 'queued', '', '', 0, 0, $now, $now)
                """;
            cmd.Parameters.AddWithValue("$id", task.Id);
            cmd.Parameters.AddWithValue("$run", runId);
            cmd.Parameters.AddWithValue("$seq", seq);
            cmd.Parameters.AddWithValue("$title", title);
            cmd.Parameters.AddWithValue("$input", input);
            cmd.Parameters.AddWithValue("$acceptance", acceptance);
            cmd.Parameters.AddWithValue("$now", now);
            cmd.ExecuteNonQuery();
        }
        return task;
    }

    public List<CoworkTask> Tasks(string runId)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                SELECT id, run_id, seq, title, input, acceptance, status, output, review,
                       review_pass, steps, files, created_at, updated_at
                FROM cowork_tasks WHERE run_id=$run ORDER BY seq
                """;
            cmd.Parameters.AddWithValue("$run", runId);
            using var reader = cmd.ExecuteReader();
            var list = new List<CoworkTask>();
            while (reader.Read())
                list.Add(new CoworkTask(
                    reader.GetString(0), reader.GetString(1), reader.GetInt32(2),
                    reader.GetString(3), reader.GetString(4), reader.GetString(5),
                    reader.GetString(6), reader.GetString(7), reader.GetString(8),
                    reader.GetInt64(9) != 0, reader.GetInt32(10), reader.GetString(11),
                    reader.GetInt64(12), reader.GetInt64(13)));
            return list;
        }
    }

    public void UpdateTask(string id, string? status = null, string? output = null,
        string? review = null, bool? reviewPass = null, int? steps = null, string? files = null)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                UPDATE cowork_tasks
                SET status = COALESCE($status, status),
                    output = COALESCE($output, output),
                    review = COALESCE($review, review),
                    review_pass = COALESCE($pass, review_pass),
                    steps = COALESCE($steps, steps),
                    files = COALESCE($files, files),
                    updated_at = $now
                WHERE id = $id
                """;
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$status", (object?)status ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$output", (object?)output ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$review", (object?)review ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$pass", reviewPass is null ? DBNull.Value : (reviewPass.Value ? 1 : 0));
            cmd.Parameters.AddWithValue("$steps", steps is null ? DBNull.Value : steps.Value);
            cmd.Parameters.AddWithValue("$files", (object?)files ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            cmd.ExecuteNonQuery();
        }
    }

    public void AddEvent(string runId, string type, string taskId, string text, string status)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                INSERT INTO cowork_events (run_id, type, task_id, text, status, created_at)
                VALUES ($run, $type, $task, $text, $status, $now)
                """;
            cmd.Parameters.AddWithValue("$run", runId);
            cmd.Parameters.AddWithValue("$type", type);
            cmd.Parameters.AddWithValue("$task", taskId);
            cmd.Parameters.AddWithValue("$text", text);
            cmd.Parameters.AddWithValue("$status", status);
            cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            cmd.ExecuteNonQuery();
        }
    }

    public List<CoworkEvent> Events(string runId, long afterSeq)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                SELECT seq, run_id, type, task_id, text, status, created_at
                FROM cowork_events WHERE run_id=$run AND seq > $after ORDER BY seq
                """;
            cmd.Parameters.AddWithValue("$run", runId);
            cmd.Parameters.AddWithValue("$after", afterSeq);
            using var reader = cmd.ExecuteReader();
            var list = new List<CoworkEvent>();
            while (reader.Read())
                list.Add(new CoworkEvent(reader.GetInt64(0), reader.GetString(1),
                    reader.GetString(2), reader.GetString(3), reader.GetString(4),
                    reader.GetString(5), reader.GetInt64(6)));
            return list;
        }
    }

    public void Dispose()
    {
        lock (_gate) _db.Dispose();
    }

    /// <summary>Searches run titles/goals/reports and task titles/outputs.</summary>
    public List<CoworkHit> Search(string query, int limit = 30)
    {
        var hits = new List<CoworkHit>();
        if (string.IsNullOrWhiteSpace(query)) return hits;
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                SELECT r.id, r.title, 'run', r.goal || ' ' || r.report, r.created_at
                FROM cowork_runs r
                WHERE r.title LIKE $q OR r.goal LIKE $q OR r.report LIKE $q
                UNION ALL
                SELECT r.id, r.title, 'task', t.title || ' ' || t.output, t.created_at
                FROM cowork_tasks t JOIN cowork_runs r ON r.id = t.run_id
                WHERE t.title LIKE $q OR t.output LIKE $q
                LIMIT $limit
                """;
            cmd.Parameters.AddWithValue("$q", "%" + query.Trim() + "%");
            cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 200));
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                hits.Add(new CoworkHit(reader.GetString(0), reader.GetString(1),
                    reader.GetString(2), Shorten(reader.GetString(3), 200), reader.GetInt64(4)));
        }
        return hits;
    }

    private static CoworkRun ReadRun(SqliteDataReader reader) => new(
        reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
        reader.GetString(4), reader.GetString(5), reader.GetInt32(6), reader.GetInt64(7) != 0,
        reader.GetString(8), reader.GetString(9), reader.GetInt64(10), reader.GetInt64(11));

    private static string Shorten(string text, int length)
    {
        var compact = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return compact.Length <= length ? compact : compact[..(length - 1)] + "…";
    }
}
