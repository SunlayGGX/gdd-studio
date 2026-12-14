using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GddStudio.Helpers;
using GddStudio.Knowledge;
using GddStudio.Models;
using GddStudio.Services;

namespace GddStudio.Tests;

public class CoreTests
{
    [Fact]
    public void Catalog_is_consistent()
    {
        Assert.Equal(Catalog.Templates.Length, Catalog.Templates.Select(t => t.Key).Distinct().Count());
        Assert.All(Catalog.Templates.Where(t => t.StageKey.Length > 0),
            t => Assert.Contains(Catalog.Stages, s => s.Key == t.StageKey));
        Assert.All(Catalog.Stages, s => Assert.NotEmpty(Catalog.TemplatesFor(s.Key)));
        Assert.Equal(Catalog.Facts.Length, Catalog.Facts.Select(f => f.Key).Distinct().Count());
        // Every fact a section names exists, and every fact pre-fills at least one section.
        var named = Catalog.Templates.SelectMany(t => t.Sections).SelectMany(s => s.Facts).ToHashSet();
        Assert.All(named, k => Assert.True(k == "title" || Catalog.Facts.Any(f => f.Key == k), k));
        Assert.All(Catalog.Facts, f => Assert.Contains(f.Key, named));
        Assert.All(Catalog.Facts.Where(f => f.Kind is FactKind.Tags or FactKind.Choice),
            f => Assert.All(f.Suggestions, s => Assert.DoesNotContain(",", s))); // commas separate stored tags
    }

    [Fact]
    public void Tags_split_join_and_suggest()
    {
        Assert.Equal(["Roguelite", "Action RPG"], Tags.Split(" Roguelite, ,Action RPG, roguelite "));
        Assert.Equal("Roguelite, Action RPG", Tags.Join(["Roguelite", "Action RPG"]));
        Assert.Empty(Tags.Split(null));

        var hits = Tags.Suggest(Catalog.Genres, "rog", ["Roguelike"]);
        Assert.Equal("Roguelite", hits[0]);                    // starts-with first, chosen ones excluded
        Assert.DoesNotContain("Roguelike", hits);
        Assert.Contains("First-person shooter (FPS)", Tags.Suggest(Catalog.Genres, "fps", []));
        Assert.Equal(Catalog.Genres.Length, Tags.Suggest(Catalog.Genres, "", []).Count);

        Assert.Equal("Metroidvania", Tags.Normalize(Catalog.Genres, " metroidVANIA "));
        Assert.Equal("Cozy farming", Tags.Normalize(Catalog.Genres, "Cozy, farming").Replace("  ", " "));
    }

    [Fact]
    public void Fact_sheet_prefills_sections_and_learns_from_answers()
    {
        var project = new Project(1, "Moon Garden", new Dictionary<string, string>
        {
            ["genre"] = "Cozy, Farming sim", ["platforms"] = "PC (Windows), Nintendo Switch", ["coreloop"] = "Plant\nHarvest",
        });
        var onepager = Catalog.Template("onepager");
        Assert.Equal("Title: Moon Garden", Catalog.Prefill(onepager.Sections[0], project));            // tagline unknown
        Assert.Equal("Genre: Cozy, Farming sim\nPlatforms: PC (Windows), Nintendo Switch", Catalog.Prefill(onepager.Sections[2], project));
        Assert.Equal("Plant\nHarvest", Catalog.Prefill(onepager.Sections[5], project));               // one fact: the value itself
        Assert.Equal("", Catalog.Prefill(onepager.Sections[8], project));                               // no fact for this section

        var gdd = Catalog.Template("gdd");
        Assert.Contains("Genre: Cozy, Farming sim", Catalog.Prefill(gdd.Sections[0], project));
        Assert.Contains("Core loop:\nPlant\nHarvest", Catalog.Prefill(gdd.Sections[1], project));

        var answers = onepager.Sections.Select(s => "").ToArray();
        answers[1] = "Stardew on the Moon";  // summary: empty in the project, learned
        answers[5] = "Something else";       // core loop: already known, kept
        answers[2] = "Genre: Cozy";          // several facts: never learned
        var learned = Catalog.NewFacts(onepager, answers, project);
        Assert.Equal(new Dictionary<string, string> { ["summary"] = "Stardew on the Moon" }, learned);

        var loc = Catalog.Template("loc");
        Assert.Empty(Catalog.NewFacts(loc, ["English\nFrench"], project));                           // multi-line is not a tag list
        Assert.Equal("English, French", Catalog.NewFacts(loc, ["English, French"], project)["languages"]);
    }

    [Fact]
    public void Template_document_survives_storage_and_renders_html() => Sta(() =>
    {
        var gdd = Catalog.Template("gdd");
        var answers = new[] { "A <b>bold</b> idea", "- jump\n- dash" };

        // Two save/load round trips: structure and heading detection must not drift.
        var doc = DocFormat.Load(DocFormat.Save(DocFormat.Load(DocFormat.Save(DocFormat.FromTemplate(gdd, answers)))));
        var html = DocFormat.ToHtml(doc);

        Assert.Contains("<h2>1. Overview</h2>", html);
        Assert.Contains("A &lt;b&gt;bold&lt;/b&gt; idea", html);   // answers are text, never markup
        Assert.Contains("<ul><li><p>jump</p></li><li><p>dash</p></li></ul>", html);
        Assert.Contains("color:#8A8A96", html);                     // unanswered section keeps grey guidance
        Assert.Contains(gdd.Sections[2].Prompt, html);
        Assert.Equal(gdd.Sections.Length, DocFormat.Paragraphs(doc.Blocks).Count(p => DocFormat.HeadingLevel(p) == 2));

        // Unanswered sections are counted as still to write.
        var record = new GddDocument();
        DocFormat.Fill(record, doc);
        Assert.Equal(gdd.Sections.Length - 2, record.Todo);
    });

    [Fact]
    public void Dark_page_colours_go_back_to_paper_colours_when_saved() => Sta(() =>
    {
        var doc = DocFormat.Load(DocFormat.Save(DocFormat.FromTemplate(Catalog.Template("pitch"), ["Big idea"])));
        var red = Color.FromRgb(0xC6, 0x28, 0x28);
        var marked = new Run(" marked") { Foreground = new SolidColorBrush(red), Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xF1, 0x76)) };
        DocFormat.Paragraphs(doc.Blocks).First(p => DocFormat.HeadingLevel(p) == 0).Inlines.Add(marked);
        var paperHtml = DocFormat.ToHtml(doc);
        var todo = DocFormat.GuidanceRuns(doc).Count();

        DocFormat.ShowDark(doc);
        Assert.Equal(DocFormat.OnScreen(red), ((SolidColorBrush)marked.Foreground).Color);
        Assert.NotEqual(red, DocFormat.OnScreen(red));
        Assert.Equal(todo, DocFormat.GuidanceRuns(doc).Count()); // guidance grey reads on both pages

        // What the editor saves in the dark theme: a stored copy given back its paper colours.
        var saved = DocFormat.Load(DocFormat.Save(doc));
        DocFormat.ShowLight(saved);
        Assert.Equal(paperHtml, DocFormat.ToHtml(saved));
    });

    [Fact]
    public void Images_survive_storage_and_render_inline() => Sta(() =>
    {
        var pixels = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null, new byte[16], 8);
        var doc = DocFormat.Create();
        doc.Blocks.Add(new Paragraph(new InlineUIContainer(new Image { Source = pixels, Width = 2 })));

        var html = DocFormat.ToHtml(DocFormat.Load(DocFormat.Save(doc)));

        Assert.Contains("<img src=\"data:image/png;base64,", html);
    });

    [Fact]
    public void Library_round_trip_search_and_delete()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gdd-test-{Guid.NewGuid():N}.db");
        try
        {
            var lib = new Library(path);
            var project = lib.AddProject("Moon Garden", new Dictionary<string, string> { ["genre"] = "Cozy" });
            var doc = new GddDocument
            {
                ProjectId = project.Id, Title = "Pitch", TemplateKey = "pitch", StageKey = "concept",
                Content = [1, 2, 3], Html = "<p>x</p>", Plain = "grow lunar flowers",
            };
            lib.Save(doc, "");
            doc.Status = DocStatus.Approved;
            lib.Save(doc, "");

            var found = Assert.Single(lib.GetDocuments(project.Id, "lunar"));
            Assert.Equal(DocStatus.Approved, found.Status);
            Assert.Equal("Moon Garden", found.ProjectName);
            Assert.Empty(lib.GetDocuments(null, "nothing like this"));
            Assert.Equal([1, 2, 3], lib.GetDocument(doc.Id)!.Content);

            Assert.Equal("Cozy", Assert.Single(lib.GetProjects()).Fact("genre"));
            lib.UpdateProject(project with { Name = "Moon Garden 2", Facts = new Dictionary<string, string> { ["genre"] = "Cozy, Farming sim" } });
            Assert.Equal("Cozy, Farming sim", Assert.Single(lib.GetProjects(), p => p.Name == "Moon Garden 2").Fact("genre"));

            lib.SetSetting("port", "9000");
            lib.SetSetting("port", "9001");
            Assert.Equal("9001", lib.GetSetting("port"));

            lib.DeleteDocument(doc.Id, "");
            Assert.Null(lib.GetDocument(doc.Id));

            lib.Save(new GddDocument { ProjectId = project.Id, Title = "GDD", TemplateKey = "gdd", Todo = 3 }, "");
            Assert.Equal(3, Assert.Single(lib.GetDocuments(project.Id, null)).Todo);
            lib.DeleteProject(project.Id, "");
            Assert.Empty(lib.GetProjects());
            Assert.Empty(lib.GetDocuments(null, null)); // documents go with their project
        }
        finally
        {
            DeleteDb(path);
        }
    }

    [Fact]
    public void Library_from_1_0_moves_project_fields_into_the_fact_sheet()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gdd-test-{Guid.NewGuid():N}.db");
        try
        {
            using (var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path}"))
            {
                c.Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE projects(id INTEGER PRIMARY KEY, name TEXT NOT NULL, genre TEXT NOT NULL DEFAULT '',
                        platforms TEXT NOT NULL DEFAULT '', description TEXT NOT NULL DEFAULT '', created_utc TEXT NOT NULL);
                    CREATE TABLE documents(id INTEGER PRIMARY KEY, project_id INTEGER NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
                        title TEXT NOT NULL, template_key TEXT NOT NULL, stage TEXT NOT NULL, status TEXT NOT NULL,
                        author TEXT NOT NULL DEFAULT '', content BLOB, html TEXT NOT NULL DEFAULT '', plain TEXT NOT NULL DEFAULT '',
                        created_utc TEXT NOT NULL, updated_utc TEXT NOT NULL);
                    INSERT INTO projects VALUES(1, 'Old game', 'Platformer', 'PC', 'Jump around', '2026-01-01T00:00:00Z');
                    INSERT INTO documents(project_id, title, template_key, stage, status, created_utc, updated_utc)
                        VALUES(1, 'Pitch', 'pitch', 'concept', 'Draft', '2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z');
                    """;
                cmd.ExecuteNonQuery();
            }

            var lib = new Library(path);
            var project = Assert.Single(lib.GetProjects());
            Assert.Equal(("Platformer", "PC", "Jump around"), (project.Fact("genre"), project.Fact("platforms"), project.Fact("summary")));
            Assert.Null(Assert.Single(lib.GetDocuments(1, null)).Todo); // unknown until counted
            lib.FillMissingTodo(_ => 4);
            Assert.Equal(4, lib.GetDocuments(1, null)[0].Todo);
            lib.FillMissingTodo(_ => throw new InvalidOperationException()); // counted ones are not read again

            lib.UpdateProject(project with { Facts = new Dictionary<string, string> { ["genre"] = "Metroidvania" } });
            Assert.Equal("Metroidvania", new Library(path).GetProjects()[0].Fact("genre")); // migration runs once
        }
        finally
        {
            DeleteDb(path);
        }
    }

    [Fact]
    public void Update_feed_is_read_and_checked()
    {
        const string sha = "ef4a02a8a59c3a8f19bcfc7a069f6b41c69fcdc11cd780133e096973011ccb80";
        var current = new Version(1, 1, 0);
        var feed = $$"""{"version":"1.2.0","url":"https://github.com/SunlayGGX/gdd-studio/releases/download/v1.2.0/GDDStudio-Setup-x64.msi","sha256":"{{sha}}","notes":"New"}""";

        var update = Updater.Parse(feed, current)!;
        Assert.Equal(new Version(1, 2, 0), update.Version);
        Assert.NotNull(update.Url);
        Assert.Equal("New", update.Notes);

        Assert.Null(Updater.Parse("""{"version":"1.1.0"}""", current));   // same version: up to date
        Assert.Null(Updater.Parse("""{"version":"1.0.9"}""", current));
        // An installer from anywhere else, or without its checksum, is never downloaded: the user goes to the website.
        Assert.Null(Updater.Parse(feed.Replace("github.com/SunlayGGX/gdd-studio", "evil.example"), current)!.Url);
        Assert.Null(Updater.Parse("""{"version":"2.0.0","url":"https://github.com/SunlayGGX/gdd-studio/releases/download/v2/x.msi"}""", current)!.Url);
        Assert.ThrowsAny<Exception>(() => Updater.Parse("""{"version":"latest"}""", current)); // the caller reports it
    }

    internal static void DeleteDb(string path)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var f in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(path) + "*")) File.Delete(f);
    }

    [Fact]
    public void Web_pages_escape_metadata()
    {
        var doc = new GddDocument { Id = 7, Title = "<script>x</script>", ProjectName = "P", TemplateKey = "gdd", StageKey = "production" };
        var index = WebPages.Index([doc], "\"><script>");
        Assert.DoesNotContain("<script>", index);
        Assert.Contains("href=\"/doc/7\"", index);
        Assert.DoesNotContain("<script>", WebPages.Document(doc, standalone: false));
    }

    /// <summary>WPF documents need an STA thread; xunit runs tests on MTA.</summary>
    internal static void Sta(Action test)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try { test(); }
            catch (Exception ex) { failure = ExceptionDispatchInfo.Capture(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }
}
