using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GddStudio.Models;
using GddStudio.Services;
using Microsoft.Data.Sqlite;
using static GddStudio.Tests.CoreTests;

namespace GddStudio.Tests;

/// <summary>Pictures, videos and other files: kept as they are in the library folder, documents hold their paths.</summary>
public class MediaTests
{
    [Fact]
    public void Library_files_are_kept_as_they_are_in_sorted_folders() => InLibrary(lib =>
    {
        var photo = Jpeg(1200, 800);
        var path = lib.SaveMedia(MediaFiles.PathFor("Moon Garden", "birch-hollow.jpg"), new MemoryStream(photo));
        Assert.Equal("Pictures/Moon Garden/birch-hollow.jpg", path);
        Assert.Equal(photo, File.ReadAllBytes(Path.Combine(lib.Folder, "Pictures", "Moon Garden", "birch-hollow.jpg"))); // untouched
        Assert.Equal(path, lib.SaveMedia(path, new MemoryStream(photo))); // the same file twice is kept once
        Assert.Equal("Pictures/Moon Garden/birch-hollow (2).jpg", lib.SaveMedia(path, new MemoryStream(Jpeg(600, 400)))); // another one beside it
        using (var read = lib.OpenMedia(path))
        {
            var copy = new MemoryStream();
            read.CopyTo(copy);
            Assert.Equal(photo, copy.ToArray());
        }

        Assert.Equal("Videos/Moon Garden/Trailer v2.mp4", MediaFiles.PathFor("Moon Garden", "Trailer v2.mp4"));
        Assert.Equal("Audio/Sun Forge/theme.ogg", MediaFiles.PathFor("Sun Forge", "theme.ogg"));
        Assert.Equal("Models/A B/lantern.fbx", MediaFiles.PathFor("A/B", "lantern.fbx"));
        Assert.Equal("Files/Moon Garden/budget.xlsx", MediaFiles.PathFor("Moon Garden", "budget.xlsx"));

        // Nothing leads out of the media folders: not the library file, not the rest of the disk.
        foreach (var bad in new[] { "library.db", "../secret.txt", "Pictures/../library.db", @"Pictures\x.png", "C:/Windows/win.ini", "Pictures/", "Other/x.png" })
        {
            Assert.False(MediaFiles.IsMediaPath(bad), bad);
            Assert.Throws<ArgumentException>(() => lib.MediaFile(bad));
        }
        Assert.Throws<FileNotFoundException>(() => lib.OpenMedia("Pictures/Moon Garden/gone.png"));
        Assert.Null(lib.MediaFile("Pictures/Moon Garden/gone.png"));
    });

    [Fact]
    public void Documents_hold_paths_and_show_pictures_from_their_files() => InLibrary(lib => Sta(() =>
    {
        var big = Media.AddBytes(lib, "Moon Garden", "night forest.jpg", Jpeg(3000, 2000));
        var small = Media.AddBytes(lib, "Moon Garden", "lantern.png", Png(300, 200));
        var trailer = Media.AddBytes(lib, "Moon Garden", "trailer.mp4", [0, 0, 0, 24, 102, 116, 121, 112]);
        Assert.Equal(Media.DisplayWidth, big.Display.PixelWidth); // the page shows a lighter copy…
        Assert.Equal(3000, Media.FullQuality(lib, big.Path).PixelWidth); // …the file keeps every pixel
        Assert.False(trailer.IsPicture);

        var doc = DocFormat.Create();
        doc.Blocks.Add(DocFormat.MediaParagraph(big));
        doc.Blocks.Add(DocFormat.Moodboard([big, small]));
        doc.Blocks.Add(DocFormat.MediaParagraph(trailer));
        var content = DocFormat.Save(doc);
        Assert.True(content.Length < 20_000, $"{content.Length} bytes: pictures must not be stored in the document");
        Assert.Equal(big.Display, DocFormat.Images(doc).First().Source); // the page is left as it was

        var loaded = DocFormat.Load(content);
        Assert.Equal([big.Path, big.Path, small.Path, trailer.Path], DocFormat.Images(loaded).Select(DocFormat.MediaPath));
        Media.Show(loaded, lib);
        Assert.Equal(Media.DisplayWidth, ((BitmapSource)DocFormat.Images(loaded).First().Source).PixelWidth);

        var html = DocFormat.ToHtml(loaded);
        Assert.Contains("<a href=\"/media/Pictures/Moon%20Garden/night%20forest.jpg\" target=\"_blank\"><img src=\"/media/Pictures/Moon%20Garden/night%20forest.jpg\"", html);
        Assert.Contains("<table class=\"pictures\">", html);
        Assert.Contains("<video controls preload=\"metadata\" src=\"/media/Videos/Moon%20Garden/trailer.mp4\"", html);
        Assert.DoesNotContain("data:image", html);
        Assert.Equal([big.Path, small.Path, trailer.Path], MediaFiles.PathsIn(html));
        Assert.Contains("src=\"night forest files/a%20b.jpg\"",
            MediaFiles.ReplaceUrls(html, p => p == big.Path ? "night forest files/a%20b.jpg" : p)); // as an exported page

        // A file removed from the folder shows as missing, and keeps its place in the document.
        File.Delete(lib.MediaFile(small.Path)!);
        var again = DocFormat.Load(content);
        Media.Show(again, lib);
        Assert.Equal(small.Path, DocFormat.MediaPath(DocFormat.Images(again).ElementAt(2)));
    }));

    [Fact]
    public void Phone_photos_show_upright() => InLibrary(lib => Sta(() =>
    {
        var sideways = Media.AddBytes(lib, "Moon Garden", "sketch.jpg", Jpeg(400, 300, orientation: 6));
        Assert.Equal((300, 400), (sideways.Display.PixelWidth, sideways.Display.PixelHeight));
    }));

    [Fact]
    public void Pictures_held_inside_older_documents_move_to_the_library_folder_as_stored() => InLibrary(lib => Sta(() =>
    {
        // Documents of 1.1 held their pictures inside: a JPEG as JPEG, a pasted screenshot as BMP.
        var jpeg = Path.Combine(lib.Folder, "photo.jpg");
        File.WriteAllBytes(jpeg, Jpeg(800, 600));
        var bmp = Path.Combine(lib.Folder, "screenshot.bmp");
        var encoder = new BmpBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(Photo(2560, 1440)));
        using (var file = File.Create(bmp)) encoder.Save(file);
        var old = DocFormat.Create();
        old.Blocks.Add(new Paragraph(new InlineUIContainer(new Image { Source = FromFile(jpeg), Width = 640 })));
        old.Blocks.Add(new Paragraph(new InlineUIContainer(new Image { Source = FromFile(bmp), Width = 2560, Height = 1440 })));
        var content = DocFormat.Save(old);
        var storedJpeg = Part(content, ".jpeg");

        var doc = DocFormat.Load(content);
        Assert.True(Media.Adopt(doc, lib, "Moon Garden", "Art bible / style", content));
        var (photo, screenshot) = (DocFormat.Images(doc).First(), DocFormat.Images(doc).Last());
        Assert.Equal("Pictures/Moon Garden/Art bible style 1.jpg", DocFormat.MediaPath(photo));
        Assert.Equal(storedJpeg, File.ReadAllBytes(lib.MediaFile(DocFormat.MediaPath(photo)!)!)); // the bytes as stored, no new loss
        Assert.Equal("Pictures/Moon Garden/Art bible style 2.png", DocFormat.MediaPath(screenshot)); // BMP → PNG, lossless
        Assert.Equal(DocFormat.ContentWidth, screenshot.Width); // pasted at full size: fits the page now
        Assert.True(double.IsNaN(screenshot.Height));
        Assert.False(Media.Adopt(doc, lib, "Moon Garden", "Art bible / style", content));
        Assert.True(DocFormat.Save(doc).Length < 20_000);
    }));

    [Fact]
    public void Copying_projects_copies_their_files_and_renames_clashing_ones() => InLibrary(from => InLibrary(to => Sta(() =>
    {
        var project = from.AddProject("Moon Garden", new Dictionary<string, string>());
        var picture = Media.AddBytes(from, "Moon Garden", "map & notes.png", Png(300, 200));
        var doc = DocFormat.Create();
        doc.Blocks.Add(DocFormat.MediaParagraph(picture));
        var record = new GddDocument { ProjectId = project.Id, Title = "Level", TemplateKey = "level" };
        DocFormat.Fill(record, doc);
        from.Save(record, "");
        to.SaveMedia(picture.Path, new MemoryStream(Png(100, 100))); // another picture already has that name there

        Libraries.CopyProjects(from, to, "");

        var copy = to.GetDocument(to.GetDocuments(null, null).Single().Id)!;
        var renamed = "Pictures/Moon Garden/map & notes (2).png";
        Assert.Equal(File.ReadAllBytes(from.MediaFile(picture.Path)!), File.ReadAllBytes(to.MediaFile(renamed)!));
        Assert.Equal(renamed, DocFormat.MediaPath(DocFormat.Images(DocFormat.Load(copy.Content)).Single()));
        Assert.Equal([renamed], MediaFiles.PathsIn(copy.Html));
    })));

    [Fact]
    public void Moving_the_library_takes_its_files() => InLibrary(lib =>
    {
        var path = lib.SaveMedia("Videos/Moon Garden/trailer.mp4", new MemoryStream([1, 2, 3]));
        var project = lib.AddProject("Moon Garden", new Dictionary<string, string>());
        var old = new GddDocument { ProjectId = project.Id, Title = "With pictures inside", TemplateKey = "art", Content = new byte[5_000_000] };
        lib.Save(old, "");
        lib.DeleteDocument(old.Id, ""); // as when earlier versions' pictures leave their documents
        var target = Path.Combine(Path.GetTempPath(), $"gdd-test-{Guid.NewGuid():N}");
        try
        {
            lib.CopyTo(Path.Combine(target, "library.db"));
            Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(target, "Videos", "Moon Garden", "trailer.mp4")));
            Assert.True(new FileInfo(Path.Combine(target, "library.db")).Length < 1_000_000); // the freed space is not copied
            Assert.Equal("Moon Garden", Assert.Single(new Library(Path.Combine(target, "library.db")).GetProjects()).Name);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(target, recursive: true);
        }
    });

    [Fact]
    public async Task Teammates_and_browsers_reach_the_files_of_the_host_library()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"gdd-test-{Guid.NewGuid():N}");
        var host = new Library(Path.Combine(folder, "library.db"));
        var code = "ABCD-EFGH-JKMN";
        var server = new ShareServer(() => host, () => code);
        var port = FreePort();
        using var certificate = TeamCertificate.LoadOrCreate(Path.Combine(folder, "team.pfx"));
        await server.StartAsync(port, certificate, loopbackOnly: true);
        try
        {
            var team = await RemoteLibrary.ConnectAsync(new Invitation(["localhost"], port, code, TeamCertificate.Pin(certificate)));
            var video = Enumerable.Range(0, 300_000).Select(i => (byte)i).ToArray();
            var path = team.SaveMedia("Videos/Moon Garden/trailer.mp4", new MemoryStream(video)); // uploaded by a teammate
            Assert.Equal(video, File.ReadAllBytes(host.MediaFile(path)!));
            using (var read = team.OpenMedia(path))
            {
                var copy = new MemoryStream();
                read.CopyTo(copy);
                Assert.Equal(video, copy.ToArray());
            }
            Assert.Null(team.MediaFile(path));
            Assert.Throws<FileNotFoundException>(() => team.OpenMedia("Videos/Moon Garden/gone.mp4"));
            Assert.Throws<InvalidOperationException>(() => team.SaveMedia("../library.db", new MemoryStream([1])));

            using var browser = new HttpClient(new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, _, _, _) => true })
                { BaseAddress = new Uri($"https://localhost:{port}/") };
            using (var response = await browser.GetAsync("media/Videos/Moon%20Garden/trailer.mp4"))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal("video/mp4", response.Content.Headers.ContentType?.MediaType);
                Assert.Equal(video, await response.Content.ReadAsByteArrayAsync());
            }
            using (var range = new HttpRequestMessage(HttpMethod.Get, "media/Videos/Moon%20Garden/trailer.mp4") { Headers = { Range = new(100, 199) } })
            using (var response = await browser.SendAsync(range)) // videos can be sought through
                Assert.Equal(HttpStatusCode.PartialContent, response.StatusCode);
            foreach (var bad in new[] { "media/..%2Flibrary.db", "media/Videos/..%2F..%2Flibrary.db", "media/library.db" })
                using (var response = await browser.GetAsync(bad))
                    Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
            using (var anonymous = await browser.PostAsync("api/media?path=Videos/x.mp4", new ByteArrayContent([1])))
                Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode); // only teammates write
        }
        finally
        {
            await server.StopAsync();
            SqliteConnection.ClearAllPools();
            Directory.Delete(folder, recursive: true);
        }
    }

    // ---------- Helpers ----------

    /// <summary>A library in its own folder, removed with its files afterwards.</summary>
    private static void InLibrary(Action<Library> test)
    {
        var folder = Path.Combine(Path.GetTempPath(), $"gdd-test-{Guid.NewGuid():N}");
        try { test(new Library(Path.Combine(folder, "library.db"))); }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(folder, recursive: true);
        }
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static byte[] Part(byte[] content, string extension)
    {
        using var zip = new ZipArchive(new MemoryStream(content));
        var entry = zip.Entries.Single(e => e.Name.EndsWith(extension, StringComparison.OrdinalIgnoreCase));
        using var ms = new MemoryStream();
        using (var s = entry.Open()) s.CopyTo(ms);
        return ms.ToArray();
    }

    private static BitmapImage FromFile(string path)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = new Uri(path);
        image.EndInit();
        return image;
    }

    private static byte[] Jpeg(int width, int height, ushort orientation = 1)
    {
        var metadata = new BitmapMetadata("jpg");
        metadata.SetQuery("/app1/ifd/{ushort=274}", orientation);
        var encoder = new JpegBitmapEncoder { QualityLevel = 92 };
        encoder.Frames.Add(BitmapFrame.Create(Photo(width, height), null, metadata, null));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    private static byte[] Png(int width, int height)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(Photo(width, height)));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    /// <summary>Smooth shapes and light grain, like a photo or a painting.</summary>
    private static BitmapSource Photo(int width, int height)
    {
        var random = new Random(7);
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var i = (y * width + x) * 4;
            pixels[i] = (byte)Math.Clamp(128 + 90 * Math.Sin(x / 41.0) * Math.Cos(y / 29.0) + random.Next(-6, 7), 0, 255);
            pixels[i + 1] = (byte)Math.Clamp(110 + 80 * Math.Sin((x + y) / 57.0) + random.Next(-6, 7), 0, 255);
            pixels[i + 2] = (byte)Math.Clamp(90 + 70 * Math.Cos(y / 33.0) + random.Next(-6, 7), 0, 255);
            pixels[i + 3] = 255;
        }
        return BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
    }
}
