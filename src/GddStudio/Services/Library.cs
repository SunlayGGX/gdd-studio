using System.Globalization;
using System.IO;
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
    }

    // ---------- Projects ----------

    public List<Project> GetProjects() => Query(
        "SELECT id, name, genre, platforms, description FROM projects ORDER BY name COLLATE NOCASE",
        r => new Project(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4)));

    public Project AddProject(string name, string genre, string platforms, string description)
    {
        using var c = Open();
        var id = (long)Scalar(c,
            "INSERT INTO projects(name, genre, platforms, description, created_utc) VALUES($n, $g, $p, $d, $t) RETURNING id",
            ("$n", name), ("$g", genre), ("$p", platforms), ("$d", description), ("$t", Now()))!;
        return new Project(id, name, genre, platforms, description);
    }

    // ---------- Documents ----------

    /// <summary>Documents without their content, newest first. Null project = all projects.</summary>
    public List<GddDocument> GetDocuments(long? projectId, string? search) => Query("""
        SELECT d.id, d.project_id, p.name, d.title, d.template_key, d.stage, d.status, d.author, d.updated_utc
        FROM documents d JOIN projects p ON p.id = d.project_id
        WHERE ($project IS NULL OR d.project_id = $project)
          AND ($q IS NULL OR d.title LIKE $q OR d.plain LIKE $q)
        ORDER BY d.updated_utc DESC
        """,
        r => new GddDocument
        {
            Id = r.GetInt64(0), ProjectId = r.GetInt64(1), ProjectName = r.GetString(2), Title = r.GetString(3),
            TemplateKey = r.GetString(4), StageKey = r.GetString(5), Status = ParseStatus(r.GetString(6)),
            Author = r.GetString(7), UpdatedUtc = ParseTime(r.GetString(8)),
        },
        ("$project", projectId), ("$q", string.IsNullOrWhiteSpace(search) ? null : $"%{search.Trim()}%"));

    public GddDocument? GetDocument(long id) => Query("""
        SELECT d.id, d.project_id, p.name, d.title, d.template_key, d.stage, d.status, d.author, d.updated_utc,
               d.content, d.html, d.plain
        FROM documents d JOIN projects p ON p.id = d.project_id WHERE d.id = $id
        """,
        r => new GddDocument
        {
            Id = r.GetInt64(0), ProjectId = r.GetInt64(1), ProjectName = r.GetString(2), Title = r.GetString(3),
            TemplateKey = r.GetString(4), StageKey = r.GetString(5), Status = ParseStatus(r.GetString(6)),
            Author = r.GetString(7), UpdatedUtc = ParseTime(r.GetString(8)),
            Content = r.IsDBNull(9) ? null : (byte[])r[9], Html = r.GetString(10), Plain = r.GetString(11),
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
            ("$plain", d.Plain), ("$now", now),
        ];
        using var c = Open();
        if (d.Id == 0)
            d.Id = (long)Scalar(c, """
                INSERT INTO documents(project_id, title, template_key, stage, status, author, content, html, plain, created_utc, updated_utc)
                VALUES($project, $title, $tpl, $stage, $status, $author, $content, $html, $plain, $now, $now) RETURNING id
                """, args)!;
        else
            Exec(c, """
                UPDATE documents SET project_id=$project, title=$title, template_key=$tpl, stage=$stage, status=$status,
                    author=$author, content=$content, html=$html, plain=$plain, updated_utc=$now
                WHERE id=$id
                """, args);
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

    private static string Now() => DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);

    private static DateTime ParseTime(string s) =>
        DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static DocStatus ParseStatus(string s) => Enum.TryParse<DocStatus>(s, out var v) ? v : DocStatus.Draft;
}
