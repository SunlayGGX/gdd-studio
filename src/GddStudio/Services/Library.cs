using System.Globalization;
using System.IO;
using System.Text.Json;
using GddStudio.Models;
using Microsoft.Data.Sqlite;

namespace GddStudio.Services;

/// <summary>
/// The document database (one SQLite file). Thread-safe: every call opens its own pooled connection, so the
/// network server can read and write while the editor does. Several apps may open the same file in a shared
/// folder: locks and the revision counter live in the file too.
/// </summary>
public sealed class Library : ILibrary
{
    /// <summary>A document lock lapses this long after its last renewal (an app that crashed or lost the network).</summary>
    public const int LockSeconds = 90;

    private readonly string _connectionString;

    public string FilePath { get; }
    public string Location => FilePath;
    /// <summary>The library folder: the file, and the folders of its pictures, videos and other files (<see cref="MediaFiles"/>).</summary>
    public string Folder => Path.GetDirectoryName(FilePath)!;
    /// <summary>In a network folder (NAS, file server, network drive), where teammates can open it too.</summary>
    public bool IsShared => IsOnNetwork(FilePath);

    public Library(string filePath)
    {
        FilePath = Path.GetFullPath(filePath);
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = FilePath, ForeignKeys = true }.ToString();
        using var c = Open();
        // WAL needs memory shared between the apps, which a network folder cannot give: there, the classic journal.
        Exec(c, IsOnNetwork(FilePath) ? "PRAGMA journal_mode=DELETE" : "PRAGMA journal_mode=WAL");
        Exec(c, """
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
            CREATE TABLE IF NOT EXISTS meta(key TEXT PRIMARY KEY, value INTEGER NOT NULL);
            INSERT OR IGNORE INTO meta(key, value) VALUES('revision', 0);
            CREATE TABLE IF NOT EXISTS locks(
                document_id INTEGER PRIMARY KEY,
                holder TEXT NOT NULL,
                session TEXT NOT NULL,
                expires INTEGER NOT NULL);
            """);

        // 1.1: the fact sheet replaces the genre/platforms/description columns, which stay for older versions.
        if (!HasColumn(c, "projects", "facts"))
            Exec(c, """
                ALTER TABLE projects ADD COLUMN facts TEXT NOT NULL DEFAULT '{}';
                UPDATE projects SET facts = json_object('genre', genre, 'platforms', platforms, 'summary', description);
                """);
        if (!HasColumn(c, "documents", "todo")) Exec(c, "ALTER TABLE documents ADD COLUMN todo INTEGER");
    }

    /// <summary>True when the file is a GDD Studio library (it has projects and documents).</summary>
    public static bool IsLibraryFile(string path)
    {
        try
        {
            using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            c.Open();
            return (long)Scalar(c, "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name IN ('projects', 'documents')")! == 2;
        }
        catch (SqliteException) { return false; }
    }

    /// <summary>
    /// Writes a consistent, compacted copy of the whole library to a new file (space left by deleted data, such as the
    /// pictures earlier versions kept inside documents, is not copied), with its pictures, videos and other files beside it.
    /// </summary>
    public void CopyTo(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using (var source = Open()) Exec(source, "VACUUM INTO $path", ("$path", Path.GetFullPath(path)));
        MediaFiles.CopyFolders(Folder, Path.GetDirectoryName(Path.GetFullPath(path))!);
    }

    public string SaveMedia(string path, Stream data) => MediaFiles.Save(Folder, path, data);

    public Stream OpenMedia(string path) =>
        MediaFile(path) is { } file ? File.OpenRead(file) : throw new FileNotFoundException($"{path} is not in the library folder.", path);

    public string? MediaFile(string path) => MediaFiles.Resolve(Folder, path) is var file && File.Exists(file) ? file : null;

    /// <summary>
    /// After a move: renames the file so it is not taken for the live library. Null when it stays as it is: in a
    /// shared folder (teammates may have it open) or in use.
    /// </summary>
    public string? RetireAsBackup()
    {
        if (IsOnNetwork(FilePath)) return null;
        SqliteConnection.ClearAllPools(); // closes this app's connections, which also folds the WAL into the file
        var backup = Path.Combine(Path.GetDirectoryName(FilePath)!,
            $"{Path.GetFileNameWithoutExtension(FilePath)} (moved {DateTime.Now:yyyy-MM-dd HHmm}).db");
        try
        {
            File.Move(FilePath, backup);
            return backup;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private static bool IsOnNetwork(string path) =>
        path.StartsWith(@"\\", StringComparison.Ordinal) || new DriveInfo(Path.GetPathRoot(path)!).DriveType == DriveType.Network;

    public long Revision
    {
        get
        {
            using var c = Open();
            return (long)Scalar(c, "SELECT value FROM meta WHERE key='revision'")!;
        }
    }

    private static void Bump(SqliteConnection c) => Exec(c, "UPDATE meta SET value = value + 1 WHERE key='revision'");

    // ---------- Projects ----------

    public List<Project> GetProjects() => Query(
        "SELECT id, name, facts FROM projects ORDER BY name COLLATE NOCASE",
        r => new Project(r.GetInt64(0), r.GetString(1), ParseFacts(r.GetString(2))));

    public Project AddProject(string name, IReadOnlyDictionary<string, string> facts)
    {
        using var c = Open();
        var id = (long)Scalar(c, "INSERT INTO projects(name, facts, created_utc) VALUES($n, $f, $t) RETURNING id",
            ("$n", name), ("$f", JsonSerializer.Serialize(facts)), ("$t", Now()))!;
        Bump(c);
        return new Project(id, name, facts);
    }

    public void UpdateProject(Project p)
    {
        using var c = Open();
        Exec(c, "UPDATE projects SET name=$n, facts=$f WHERE id=$id",
            ("$id", p.Id), ("$n", p.Name), ("$f", JsonSerializer.Serialize(p.Facts)));
        Bump(c);
    }

    public void DeleteProject(long id, string session)
    {
        using var c = Open();
        if (OtherEditor(c, "SELECT id FROM documents WHERE project_id=$id", id, session) is { } holder)
            throw new DocumentLockedException($"{holder} is editing a document of this project. Try again when they close it.");
        Exec(c, "DELETE FROM projects WHERE id=$id", ("$id", id));
        Bump(c);
    }

    // ---------- Documents ----------

    public List<GddDocument> GetDocuments(long? projectId, string? search, string session = "") => Query("""
        SELECT d.id, d.project_id, p.name, d.title, d.template_key, d.stage, d.status, d.author, d.updated_utc, d.todo,
               CASE WHEN l.session IS NULL OR l.session = $session THEN '' ELSE l.holder END
        FROM documents d JOIN projects p ON p.id = d.project_id
        LEFT JOIN locks l ON l.document_id = d.id AND l.expires >= $now
        WHERE ($project IS NULL OR d.project_id = $project)
          AND ($q IS NULL OR d.title LIKE $q OR d.plain LIKE $q)
        ORDER BY d.updated_utc DESC
        """,
        r => new GddDocument
        {
            Id = r.GetInt64(0), ProjectId = r.GetInt64(1), ProjectName = r.GetString(2), Title = r.GetString(3),
            TemplateKey = r.GetString(4), StageKey = r.GetString(5), Status = ParseStatus(r.GetString(6)),
            Author = r.GetString(7), UpdatedUtc = ParseTime(r.GetString(8)), Todo = r.IsDBNull(9) ? null : r.GetInt32(9),
            EditingBy = r.GetString(10),
        },
        ("$project", projectId), ("$q", string.IsNullOrWhiteSpace(search) ? null : $"%{search.Trim()}%"),
        ("$session", session), ("$now", UnixNow()));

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
    public void Save(GddDocument d, string session)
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
        if (d.Id != 0 && OtherEditor(c, "SELECT $id", d.Id, session) is { } holder)
            throw new DocumentLockedException($"{holder} is editing this document.");
        if (d.Id == 0)
            d.Id = (long)Scalar(c, """
                INSERT INTO documents(project_id, title, template_key, stage, status, author, content, html, plain, todo, created_utc, updated_utc)
                VALUES($project, $title, $tpl, $stage, $status, $author, $content, $html, $plain, $todo, $now, $now) RETURNING id
                """, args)!;
        else if (Exec(c, """
                UPDATE documents SET project_id=$project, title=$title, template_key=$tpl, stage=$stage, status=$status,
                    author=$author, content=$content, html=$html, plain=$plain, todo=$todo, updated_utc=$now
                WHERE id=$id
                """, args) == 0)
            throw new InvalidOperationException($"“{d.Title}” is no longer in the library: it was deleted, or the library was changed.");
        Bump(c);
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

    public void DeleteDocument(long id, string session)
    {
        using var c = Open();
        if (OtherEditor(c, "SELECT $id", id, session) is { } holder)
            throw new DocumentLockedException($"{holder} is editing this document. Try again when they close it.");
        Exec(c, "DELETE FROM documents WHERE id=$id", ("$id", id));
        Exec(c, "DELETE FROM locks WHERE document_id=$id", ("$id", id));
        Bump(c);
    }

    // ---------- Locks: one writer per document, the others read ----------

    public string? TryLock(long documentId, string holder, string session)
    {
        using var c = Open();
        var now = UnixNow();
        Exec(c, "DELETE FROM locks WHERE expires < $now", ("$now", now));
        var before = Scalar(c, "SELECT session FROM locks WHERE document_id=$id", ("$id", documentId)) as string;
        // Takes a free lock or renews this session's; another session's lock stays as it is.
        Exec(c, """
            INSERT INTO locks(document_id, holder, session, expires) VALUES($id, $holder, $session, $expires)
            ON CONFLICT(document_id) DO UPDATE SET holder=excluded.holder, expires=excluded.expires WHERE session=excluded.session
            """, ("$id", documentId), ("$holder", holder), ("$session", session), ("$expires", now + LockSeconds));
        var owner = Query(c, "SELECT holder, session FROM locks WHERE document_id=$id",
            r => (Holder: r.GetString(0), Session: r.GetString(1)), ("$id", documentId)).Single();
        if (owner.Session != session) return owner.Holder.Length > 0 ? owner.Holder : "Someone";
        if (before != session) Bump(c); // the others' lists now show who is editing it
        return null;
    }

    public void Unlock(long documentId, string session)
    {
        using var c = Open();
        Exec(c, "DELETE FROM locks WHERE document_id=$id AND session=$session", ("$id", documentId), ("$session", session));
        if ((long)Scalar(c, "SELECT changes()")! > 0) Bump(c);
    }

    /// <summary>Who else holds a live lock on one of the documents the query selects (it gets $id), if anyone.</summary>
    private static string? OtherEditor(SqliteConnection c, string documentsQuery, long id, string session) =>
        Scalar(c, $"SELECT holder FROM locks WHERE document_id IN ({documentsQuery}) AND session <> $session AND expires >= $now LIMIT 1",
            ("$id", id), ("$session", session), ("$now", UnixNow())) as string;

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

    /// <returns>The number of rows changed.</returns>
    private static int Exec(SqliteConnection c, string sql, params (string, object?)[] args)
    {
        using var cmd = Command(c, sql, args);
        return cmd.ExecuteNonQuery();
    }

    private static object? Scalar(SqliteConnection c, string sql, params (string, object?)[] args)
    {
        using var cmd = Command(c, sql, args);
        return cmd.ExecuteScalar();
    }

    private List<T> Query<T>(string sql, Func<SqliteDataReader, T> map, params (string, object?)[] args)
    {
        using var c = Open();
        return Query(c, sql, map, args);
    }

    private static List<T> Query<T>(SqliteConnection c, string sql, Func<SqliteDataReader, T> map, params (string, object?)[] args)
    {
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

    private static long UnixNow() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    private static string Now() => DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);

    private static DateTime ParseTime(string s) =>
        DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static DocStatus ParseStatus(string s) => Enum.TryParse<DocStatus>(s, out var v) ? v : DocStatus.Draft;
}
