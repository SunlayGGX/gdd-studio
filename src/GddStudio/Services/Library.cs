using System.Globalization;
using System.IO;
using System.Text.Json;
using GddStudio.Models;
using Microsoft.Data.Sqlite;

namespace GddStudio.Services;

/// <summary>
/// The central document database (one SQLite file). Thread-safe: every call opens its own
/// pooled connection, so the network viewer can read while the editor writes (WAL mode).
/// </summary>
public sealed class Library
{
    private readonly string _connectionString;

    public string FilePath { get; }

    public Library(string filePath)
    {
        FilePath = filePath;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(filePath))!);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = filePath, ForeignKeys = true }.ToString();
        using var c = Open();
        Exec(c, """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS projects(
                id INTEGER PRIMARY KEY,
                name TEXT NOT NULL,
                genre TEXT NOT NULL DEFAULT '',
                platforms TEXT NOT NULL DEFAULT '',
                description TEXT NOT NULL DEFAULT '',
                created_utc TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS documents(
                id INTEGER PRIMARY KEY,
                project_id INTEGER NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
                title TEXT NOT NULL,
                template_key TEXT NOT NULL,
                stage TEXT NOT NULL,
                status TEXT NOT NULL,
                author TEXT NOT NULL DEFAULT '',
                content BLOB,
                html TEXT NOT NULL DEFAULT '',
                plain TEXT NOT NULL DEFAULT '',
                created_utc TEXT NOT NULL,
                updated_utc TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS ix_documents_project ON documents(project_id);
            CREATE TABLE IF NOT EXISTS settings(key TEXT PRIMARY KEY, value TEXT NOT NULL);
            """);

        // 1.1: the fact sheet replaces the genre/platforms/description columns, which stay for older versions.
        if (!HasColumn(c, "projects", "facts"))
            Exec(c, """
                ALTER TABLE projects ADD COLUMN facts TEXT NOT NULL DEFAULT '{}';
                UPDATE projects SET facts = json_object('genre', genre, 'platforms', platforms, 'summary', description);
                """);
        if (!HasColumn(c, "documents", "todo")) Exec(c, "ALTER TABLE documents ADD COLUMN todo INTEGER");
    }

    // ---------- Projects ----------

    public List<Project> GetProjects() => Query(
        "SELECT id, name, facts FROM projects ORDER BY name COLLATE NOCASE",
        r => new Project(r.GetInt64(0), r.GetString(1), ParseFacts(r.GetString(2))));

    public Project AddProject(string name, IReadOnlyDictionary<string, string> facts)
    {
        using var c = Open();
        var id = (long)Scalar(c, "INSERT INTO projects(name, facts, created_utc) VALUES($n, $f, $t) RETURNING id",
            ("$n", name), ("$f", JsonSerializer.Serialize(facts)), ("$t", Now()))!;
        return new Project(id, name, facts);
    }

    public void UpdateProject(Project p)
    {
        using var c = Open();
        Exec(c, "UPDATE projects SET name=$n, facts=$f WHERE id=$id",
            ("$id", p.Id), ("$n", p.Name), ("$f", JsonSerializer.Serialize(p.Facts)));
    }

    /// <summary>Deletes the project and all its documents.</summary>
    public void DeleteProject(long id)
    {
        using var c = Open();
        Exec(c, "DELETE FROM projects WHERE id=$id", ("$id", id));
    }

    // ---------- Documents ----------

    /// <summary>Documents without their content, newest first. Null project = all projects.</summary>
    public List<GddDocument> GetDocuments(long? projectId, string? search) => Query("""
        SELECT d.id, d.project_id, p.name, d.title, d.template_key, d.stage, d.status, d.author, d.updated_utc, d.todo
        FROM documents d JOIN projects p ON p.id = d.project_id
        WHERE ($project IS NULL OR d.project_id = $project)
          AND ($q IS NULL OR d.title LIKE $q OR d.plain LIKE $q)
        ORDER BY d.updated_utc DESC
        """,
        r => new GddDocument
        {
            Id = r.GetInt64(0), ProjectId = r.GetInt64(1), ProjectName = r.GetString(2), Title = r.GetString(3),
            TemplateKey = r.GetString(4), StageKey = r.GetString(5), Status = ParseStatus(r.GetString(6)),
            Author = r.GetString(7), UpdatedUtc = ParseTime(r.GetString(8)), Todo = r.IsDBNull(9) ? null : r.GetInt32(9),
        },
        ("$project", projectId), ("$q", string.IsNullOrWhiteSpace(search) ? null : $"%{search.Trim()}%"));

    public GddDocument? GetDocument(long id) => Query("""
        SELECT d.id, d.project_id, p.name, d.title, d.template_key, d.stage, d.status, d.author, d.updated_utc,
               d.content, d.html, d.plain, d.todo
        FROM documents d JOIN projects p ON p.id = d.project_id WHERE d.id = $id
        """,
        r => new GddDocument
        {
            Id = r.GetInt64(0), ProjectId = r.GetInt64(1), ProjectName = r.GetString(2), Title = r.GetString(3),
            TemplateKey = r.GetString(4), StageKey = r.GetString(5), Status = ParseStatus(r.GetString(6)),
            Author = r.GetString(7), UpdatedUtc = ParseTime(r.GetString(8)),
            Content = r.IsDBNull(9) ? null : (byte[])r[9], Html = r.GetString(10), Plain = r.GetString(11),
            Todo = r.IsDBNull(12) ? null : r.GetInt32(12),
        },
        ("$id", id)).FirstOrDefault();

    /// <summary>Inserts (Id == 0) or updates the document, and stamps its update time.</summary>
    public void Save(GddDocument d)
    {
        d.UpdatedUtc = DateTime.UtcNow;
        var now = d.UpdatedUtc.ToString("o", CultureInfo.InvariantCulture);
        (string, object?)[] args =
        [
            ("$id", d.Id), ("$project", d.ProjectId), ("$title", d.Title), ("$tpl", d.TemplateKey), ("$stage", d.StageKey),
            ("$status", d.Status.ToString()), ("$author", d.Author), ("$content", d.Content), ("$html", d.Html),
            ("$plain", d.Plain), ("$todo", d.Todo), ("$now", now),
        ];
        using var c = Open();
        if (d.Id == 0)
            d.Id = (long)Scalar(c, """
                INSERT INTO documents(project_id, title, template_key, stage, status, author, content, html, plain, todo, created_utc, updated_utc)
                VALUES($project, $title, $tpl, $stage, $status, $author, $content, $html, $plain, $todo, $now, $now) RETURNING id
                """, args)!;
        else
            Exec(c, """
                UPDATE documents SET project_id=$project, title=$title, template_key=$tpl, stage=$stage, status=$status,
                    author=$author, content=$content, html=$html, plain=$plain, todo=$todo, updated_utc=$now
                WHERE id=$id
                """, args);
    }

    /// <summary>Counts the sections still to write of documents saved before 1.1, which have no count yet.</summary>
    public void FillMissingTodo(Func<byte[]?, int> count)
    {
        using var c = Open();
        var missing = new List<(long Id, byte[]? Content)>();
        using (var cmd = Command(c, "SELECT id, content FROM documents WHERE todo IS NULL", []))
        using (var r = cmd.ExecuteReader())
            while (r.Read()) missing.Add((r.GetInt64(0), r.IsDBNull(1) ? null : (byte[])r[1]));
        foreach (var (id, content) in missing)
        {
            int todo;
            try { todo = count(content); }
            catch (Exception) { continue; } // a damaged document must not stop the app from starting
            Exec(c, "UPDATE documents SET todo=$todo WHERE id=$id", ("$id", id), ("$todo", todo));
        }
    }

    public void DeleteDocument(long id)
    {
        using var c = Open();
        Exec(c, "DELETE FROM documents WHERE id=$id", ("$id", id));
    }

    // ---------- Settings ----------

    public string? GetSetting(string key) =>
        Query("SELECT value FROM settings WHERE key=$k", r => r.GetString(0), ("$k", key)).FirstOrDefault();

    public void SetSetting(string key, string value)
    {
        using var c = Open();
        Exec(c, "INSERT INTO settings(key, value) VALUES($k, $v) ON CONFLICT(key) DO UPDATE SET value=excluded.value",
            ("$k", key), ("$v", value));
    }

    // ---------- Plumbing ----------

    private SqliteConnection Open()
    {
        var c = new SqliteConnection(_connectionString);
        c.Open();
        return c;
    }

    private static SqliteCommand Command(SqliteConnection c, string sql, (string Name, object? Value)[] args)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args)
            if (sql.Contains(name)) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return cmd;
    }

    private static void Exec(SqliteConnection c, string sql, params (string, object?)[] args)
    {
        using var cmd = Command(c, sql, args);
        cmd.ExecuteNonQuery();
    }

    private static object? Scalar(SqliteConnection c, string sql, params (string, object?)[] args)
    {
        using var cmd = Command(c, sql, args);
        return cmd.ExecuteScalar();
    }

    private List<T> Query<T>(string sql, Func<SqliteDataReader, T> map, params (string, object?)[] args)
    {
        using var c = Open();
        using var cmd = Command(c, sql, args);
        using var r = cmd.ExecuteReader();
        var list = new List<T>();
        while (r.Read()) list.Add(map(r));
        return list;
    }

    private static bool HasColumn(SqliteConnection c, string table, string column) =>
        (long)Scalar(c, "SELECT COUNT(*) FROM pragma_table_info($t) WHERE name = $c", ("$t", table), ("$c", column))! > 0;

    private static Dictionary<string, string> ParseFacts(string json)
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? []; }
        catch (JsonException) { return []; } // a damaged fact sheet must not hide the project
    }

    private static string Now() => DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);

    private static DateTime ParseTime(string s) =>
        DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static DocStatus ParseStatus(string s) => Enum.TryParse<DocStatus>(s, out var v) ? v : DocStatus.Draft;
}
