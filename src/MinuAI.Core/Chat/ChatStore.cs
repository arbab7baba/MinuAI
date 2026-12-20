using Microsoft.Data.Sqlite;
using System.Text.Json.Nodes;

namespace MinuAI.Core.Chat;

public sealed record Conversation(
    string Id,
    string Title,
    string Model,
    long CreatedAt,
    long UpdatedAt);

public sealed record Message(
    string Id,
    string ConversationId,
    string Role,
    string Content,
    string Meta,
    long CreatedAt);

public sealed record MessageHit(
    string ConversationId,
    string ConversationTitle,
    string MessageId,
    string Role,
    string Snippet,
    long CreatedAt);

/// <summary>Token totals for one provider/model pair.</summary>
public sealed record UsageRow(
    string Provider, string Model, int Prompt, int Completion, int Count);

/// <summary>SQLite history for chat conversations and their messages.</summary>
public sealed class ChatStore : IDisposable
{
    private const string Schema = """
        CREATE TABLE IF NOT EXISTS conversations (
          id TEXT PRIMARY KEY,
          title TEXT NOT NULL,
          model TEXT NOT NULL DEFAULT '',
          project_id TEXT NOT NULL DEFAULT '',
          summary TEXT NOT NULL DEFAULT '',
          summary_upto INTEGER NOT NULL DEFAULT 0,
          created_at INTEGER NOT NULL,
          updated_at INTEGER NOT NULL
        );
        CREATE TABLE IF NOT EXISTS messages (
          id TEXT PRIMARY KEY,
          conversation_id TEXT NOT NULL REFERENCES conversations(id) ON DELETE CASCADE,
          role TEXT NOT NULL,
          content TEXT NOT NULL,
          meta TEXT NOT NULL DEFAULT '',
          created_at INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS idx_messages_conversation
          ON messages(conversation_id, created_at);
        """;

    private readonly object _gate = new();
    private readonly SqliteConnection _db;

    public ChatStore(string dataDir)
    {
        Directory.CreateDirectory(dataDir);
        _db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(dataDir, "chat.db"),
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
        // Older databases predate project_id; add it without losing history.
        try
        {
            using var migrate = _db.CreateCommand();
            migrate.CommandText =
                "ALTER TABLE conversations ADD COLUMN project_id TEXT NOT NULL DEFAULT ''";
            migrate.ExecuteNonQuery();
        }
        catch
        {
            // Column already exists.
        }
        // Context compaction stores a rolling summary of the older messages.
        foreach (var column in new[]
                 {
                     "ALTER TABLE conversations ADD COLUMN summary TEXT NOT NULL DEFAULT ''",
                     "ALTER TABLE conversations ADD COLUMN summary_upto INTEGER NOT NULL DEFAULT 0"
                 })
        {
            try
            {
                using var migrate = _db.CreateCommand();
                migrate.CommandText = column;
                migrate.ExecuteNonQuery();
            }
            catch
            {
                // Column already exists.
            }
        }
    }

    public string DatabasePath => _db.DataSource;

    public List<Conversation> Conversations()
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                SELECT id, title, model, created_at, updated_at
                FROM conversations ORDER BY updated_at DESC
                """;
            using var reader = cmd.ExecuteReader();
            var list = new List<Conversation>();
            while (reader.Read())
                list.Add(new Conversation(reader.GetString(0), reader.GetString(1),
                    reader.GetString(2), reader.GetInt64(3), reader.GetInt64(4)));
            return list;
        }
    }

    public Conversation? Conversation(string id)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText =
                "SELECT id, title, model, created_at, updated_at FROM conversations WHERE id=$id";
            cmd.Parameters.AddWithValue("$id", id);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;
            return new Conversation(reader.GetString(0), reader.GetString(1),
                reader.GetString(2), reader.GetInt64(3), reader.GetInt64(4));
        }
    }

    public Conversation Create(string? title, string? model)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var conversation = new Conversation(
            "cnv_" + Guid.NewGuid().ToString("n")[..12],
            string.IsNullOrWhiteSpace(title) ? "New chat" : title.Trim(),
            model ?? "",
            now, now);
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                INSERT INTO conversations (id, title, model, created_at, updated_at)
                VALUES ($id, $title, $model, $created, $updated)
                """;
            cmd.Parameters.AddWithValue("$id", conversation.Id);
            cmd.Parameters.AddWithValue("$title", conversation.Title);
            cmd.Parameters.AddWithValue("$model", conversation.Model);
            cmd.Parameters.AddWithValue("$created", now);
            cmd.Parameters.AddWithValue("$updated", now);
            cmd.ExecuteNonQuery();
        }
        return conversation;
    }

    public bool Update(string id, string? title = null, string? model = null)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                UPDATE conversations
                SET title = COALESCE($title, title),
                    model = COALESCE($model, model),
                    updated_at = $updated
                WHERE id = $id
                """;
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$title", (object?)title ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$model", (object?)model ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            return cmd.ExecuteNonQuery() > 0;
        }
    }

    public bool Delete(string id)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "DELETE FROM conversations WHERE id=$id";
            cmd.Parameters.AddWithValue("$id", id);
            return cmd.ExecuteNonQuery() > 0;
        }
    }

    public void SetProject(string conversationId, string projectId)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "UPDATE conversations SET project_id=$p WHERE id=$id";
            cmd.Parameters.AddWithValue("$p", projectId ?? "");
            cmd.Parameters.AddWithValue("$id", conversationId);
            cmd.ExecuteNonQuery();
        }
    }

    public string ProjectOf(string conversationId)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT project_id FROM conversations WHERE id=$id";
            cmd.Parameters.AddWithValue("$id", conversationId);
            var value = cmd.ExecuteScalar();
            return value as string ?? "";
        }
    }

    /// <summary>The stored rolling summary and the newest message time it covers.</summary>
    public (string Text, long Upto) SummaryOf(string conversationId)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT summary, summary_upto FROM conversations WHERE id=$id";
            cmd.Parameters.AddWithValue("$id", conversationId);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return ("", 0);
            return (reader.GetString(0), reader.GetInt64(1));
        }
    }

    public void SetSummary(string conversationId, string text, long upto)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText =
                "UPDATE conversations SET summary=$s, summary_upto=$u WHERE id=$id";
            cmd.Parameters.AddWithValue("$s", text ?? "");
            cmd.Parameters.AddWithValue("$u", upto);
            cmd.Parameters.AddWithValue("$id", conversationId);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Drops the summary after a message is edited or deleted.</summary>
    public void ClearSummary(string conversationId)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText =
                "UPDATE conversations SET summary='', summary_upto=0 WHERE id=$id";
            cmd.Parameters.AddWithValue("$id", conversationId);
            cmd.ExecuteNonQuery();
        }
    }

    public List<Message> Messages(string conversationId)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                SELECT id, conversation_id, role, content, meta, created_at
                FROM messages WHERE conversation_id=$id ORDER BY created_at, rowid
                """;
            cmd.Parameters.AddWithValue("$id", conversationId);
            using var reader = cmd.ExecuteReader();
            var list = new List<Message>();
            while (reader.Read())
                list.Add(new Message(reader.GetString(0), reader.GetString(1),
                    reader.GetString(2), reader.GetString(3), reader.GetString(4),
                    reader.GetInt64(5)));
            return list;
        }
    }

    public Message Append(string conversationId, string role, string content, string meta = "")
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var message = new Message("msg_" + Guid.NewGuid().ToString("n")[..12],
            conversationId, role, content, meta, now);
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                INSERT INTO messages (id, conversation_id, role, content, meta, created_at)
                VALUES ($id, $conversation, $role, $content, $meta, $created)
                """;
            cmd.Parameters.AddWithValue("$id", message.Id);
            cmd.Parameters.AddWithValue("$conversation", conversationId);
            cmd.Parameters.AddWithValue("$role", role);
            cmd.Parameters.AddWithValue("$content", content);
            cmd.Parameters.AddWithValue("$meta", meta);
            cmd.Parameters.AddWithValue("$created", now);
            cmd.ExecuteNonQuery();

            using var touch = _db.CreateCommand();
            touch.CommandText = "UPDATE conversations SET updated_at=$now WHERE id=$id";
            touch.Parameters.AddWithValue("$now", now);
            touch.Parameters.AddWithValue("$id", conversationId);
            touch.ExecuteNonQuery();
        }
        return message;
    }

    /// <summary>Removes a single message; returns false when it does not belong to the chat.</summary>
    public bool DeleteMessage(string conversationId, string messageId)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText =
                "DELETE FROM messages WHERE id=$id AND conversation_id=$c";
            cmd.Parameters.AddWithValue("$id", messageId);
            cmd.Parameters.AddWithValue("$c", conversationId);
            var removed = cmd.ExecuteNonQuery() > 0;
            if (removed) ClearSummary(conversationId);
            return removed;
        }
    }

    /// <summary>Rewrites the text of one message in place; false when it is not in this chat.</summary>
    public bool UpdateMessage(string conversationId, string messageId, string content)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                UPDATE messages SET content=$content
                WHERE id=$id AND conversation_id=$c
                """;
            cmd.Parameters.AddWithValue("$content", content ?? "");
            cmd.Parameters.AddWithValue("$id", messageId);
            cmd.Parameters.AddWithValue("$c", conversationId);
            if (cmd.ExecuteNonQuery() <= 0) return false;
            ClearSummary(conversationId);

            using var touch = _db.CreateCommand();
            touch.CommandText = "UPDATE conversations SET updated_at=$now WHERE id=$id";
            touch.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            touch.Parameters.AddWithValue("$id", conversationId);
            touch.ExecuteNonQuery();
            return true;
        }
    }

    /// <summary>Deletes the given message and everything after it (used before regenerating).</summary>
    public int DeleteFrom(string conversationId, string messageId)
    {
        lock (_gate)
        {
            long created;
            long rowId;
            using (var find = _db.CreateCommand())
            {
                find.CommandText =
                    "SELECT created_at, rowid FROM messages WHERE id=$id AND conversation_id=$c";
                find.Parameters.AddWithValue("$id", messageId);
                find.Parameters.AddWithValue("$c", conversationId);
                using var reader = find.ExecuteReader();
                if (!reader.Read()) return 0;
                created = reader.GetInt64(0);
                rowId = reader.GetInt64(1);
            }

            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                DELETE FROM messages
                WHERE conversation_id=$c
                  AND (created_at > $t OR (created_at = $t AND rowid >= $r))
                """;
            cmd.Parameters.AddWithValue("$c", conversationId);
            cmd.Parameters.AddWithValue("$t", created);
            cmd.Parameters.AddWithValue("$r", rowId);
            var removed = cmd.ExecuteNonQuery();
            if (removed > 0) ClearSummary(conversationId);
            return removed;
        }
    }

    /// <summary>
    /// Deletes everything that follows the given message, keeping the message
    /// itself. Used when an edited prompt continues the conversation from there.
    /// </summary>
    public int DeleteAfter(string conversationId, string messageId)
    {
        lock (_gate)
        {
            long created;
            long rowId;
            using (var find = _db.CreateCommand())
            {
                find.CommandText =
                    "SELECT created_at, rowid FROM messages WHERE id=$id AND conversation_id=$c";
                find.Parameters.AddWithValue("$id", messageId);
                find.Parameters.AddWithValue("$c", conversationId);
                using var reader = find.ExecuteReader();
                if (!reader.Read()) return 0;
                created = reader.GetInt64(0);
                rowId = reader.GetInt64(1);
            }

            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                DELETE FROM messages
                WHERE conversation_id=$c
                  AND (created_at > $t OR (created_at = $t AND rowid > $r))
                """;
            cmd.Parameters.AddWithValue("$c", conversationId);
            cmd.Parameters.AddWithValue("$t", created);
            cmd.Parameters.AddWithValue("$r", rowId);
            var removed = cmd.ExecuteNonQuery();
            if (removed > 0) ClearSummary(conversationId);
            return removed;
        }
    }

    public void Dispose()
    {
        lock (_gate) _db.Dispose();
    }

    /// <summary>
    /// Token totals per provider/model from the meta of assistant messages.
    /// Only messages where the provider actually reported usage are counted.
    /// </summary>
    public List<UsageRow> UsageSince(long sinceUnixSeconds)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText =
                "SELECT meta FROM messages WHERE role='assistant' AND created_at >= $t";
            cmd.Parameters.AddWithValue("$t", sinceUnixSeconds);
            using var reader = cmd.ExecuteReader();
            var totals = new Dictionary<string, UsageRow>(StringComparer.Ordinal);
            while (reader.Read())
            {
                var meta = reader.GetString(0);
                if (meta.Length == 0 || !meta.Contains("\"prompt\"", StringComparison.Ordinal))
                    continue;
                try
                {
                    if (JsonNode.Parse(meta) is not JsonObject node) continue;
                    var prompt = node["prompt"]?.GetValue<int>() ?? 0;
                    var completion = node["completion"]?.GetValue<int>() ?? 0;
                    if (prompt <= 0 && completion <= 0) continue;
                    var provider = node["provider"]?.ToString() ?? "";
                    var model = node["model"]?.ToString() ?? "";
                    var key = provider + "\u0001" + model;
                    totals[key] = totals.TryGetValue(key, out var existing)
                        ? existing with
                        {
                            Prompt = existing.Prompt + prompt,
                            Completion = existing.Completion + completion,
                            Count = existing.Count + 1
                        }
                        : new UsageRow(provider, model, prompt, completion, 1);
                }
                catch
                {
                    // A malformed meta row must not break the report.
                }
            }
            return totals.Values
                .OrderByDescending(row => row.Prompt + row.Completion)
                .ToList();
        }
    }

    /// <summary>Case-insensitive substring search across every stored message.</summary>
    public List<MessageHit> Search(string query, int limit = 40)
    {
        var hits = new List<MessageHit>();
        if (string.IsNullOrWhiteSpace(query)) return hits;
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                SELECT m.id, m.conversation_id, c.title, m.role, m.content, m.created_at
                FROM messages m JOIN conversations c ON c.id = m.conversation_id
                WHERE m.content LIKE $q
                ORDER BY m.created_at DESC
                LIMIT $limit
                """;
            cmd.Parameters.AddWithValue("$q", "%" + query.Trim() + "%");
            cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 200));
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var content = reader.GetString(4);
                hits.Add(new MessageHit(reader.GetString(1), reader.GetString(2),
                    reader.GetString(0), reader.GetString(3), Snippet(content, query),
                    reader.GetInt64(5)));
            }
        }
        return hits;
    }

    private static string Snippet(string content, string query)
    {
        var index = content.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (index < 0) index = 0;
        var start = Math.Max(0, index - 60);
        var length = Math.Min(content.Length - start, 200);
        var slice = content.Substring(start, length).Replace('\n', ' ').Replace('\r', ' ');
        return (start > 0 ? "…" : "") + slice + (start + length < content.Length ? "…" : "");
    }
}
