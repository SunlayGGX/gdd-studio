using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
            var project = lib.AddProject("Moon Garden", "Cozy sim", "PC", "");
            var doc = new GddDocument
            {
                ProjectId = project.Id, Title = "Pitch", TemplateKey = "pitch", StageKey = "concept",
                Content = [1, 2, 3], Html = "<p>x</p>", Plain = "grow lunar flowers",
            };
            lib.Save(doc);
            doc.Status = DocStatus.Approved;
            lib.Save(doc);

            var found = Assert.Single(lib.GetDocuments(project.Id, "lunar"));
            Assert.Equal(DocStatus.Approved, found.Status);
            Assert.Equal("Moon Garden", found.ProjectName);
            Assert.Empty(lib.GetDocuments(null, "nothing like this"));
            Assert.Equal([1, 2, 3], lib.GetDocument(doc.Id)!.Content);

            lib.SetSetting("port", "9000");
            lib.SetSetting("port", "9001");
            Assert.Equal("9001", lib.GetSetting("port"));

            lib.DeleteDocument(doc.Id);
            Assert.Null(lib.GetDocument(doc.Id));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            foreach (var f in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(path) + "*")) File.Delete(f);
        }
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
    private static void Sta(Action test)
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
