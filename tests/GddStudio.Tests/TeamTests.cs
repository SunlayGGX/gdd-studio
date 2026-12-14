using System.Buffers.Text;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using GddStudio.Models;
using GddStudio.Services;
using Microsoft.Data.Sqlite;

namespace GddStudio.Tests;

/// <summary>Working together: document locks, the team API, merging libraries, per-computer settings.</summary>
public class TeamTests
{
    private static string TempDb() => Path.Combine(Path.GetTempPath(), $"gdd-test-{Guid.NewGuid():N}.db");

    [Fact]
    public void Locks_let_one_session_write_and_the_others_read()
    {
        var path = TempDb();
        try
        {
            var lib = new Library(path);
            var project = lib.AddProject("Moon Garden", new Dictionary<string, string>());
            var doc = new GddDocument { ProjectId = project.Id, Title = "Pitch", TemplateKey = "pitch" };
            lib.Save(doc, "ann");

            Assert.Null(lib.TryLock(doc.Id, "Ann", "ann"));
            Assert.Equal("Ann", lib.TryLock(doc.Id, "Bob", "bob"));
            Assert.Throws<DocumentLockedException>(() => lib.Save(doc, "bob"));
            Assert.Throws<DocumentLockedException>(() => lib.DeleteDocument(doc.Id, "bob"));
            Assert.Throws<DocumentLockedException>(() => lib.DeleteProject(project.Id, "bob"));
            lib.Save(doc, "ann");
            Assert.Equal("Ann", lib.GetDocuments(project.Id, null, "bob")[0].EditingBy); // others see who edits
            Assert.Equal("", lib.GetDocuments(project.Id, null, "ann")[0].EditingBy);

            var revision = lib.Revision;
            Assert.Null(lib.TryLock(doc.Id, "Ann", "ann")); // renewing tells nobody anything new
            Assert.Equal(revision, lib.Revision);
            lib.Unlock(doc.Id, "bob");                     // not Bob's lock: nothing happens
            Assert.Equal("Ann", lib.TryLock(doc.Id, "Bob", "bob"));
            lib.Unlock(doc.Id, "ann");
            Assert.True(lib.Revision > revision);           // the others' lists update
            Assert.Null(lib.TryLock(doc.Id, "Bob", "bob"));

            // A lock nobody renews (crash, lost network) lapses.
            using (var c = new SqliteConnection($"Data Source={path}"))
            {
                c.Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "UPDATE locks SET expires = 0";
                cmd.ExecuteNonQuery();
            }
            Assert.Equal("", lib.GetDocuments(project.Id, null, "ann")[0].EditingBy);
            Assert.Null(lib.TryLock(doc.Id, "Ann", "ann"));
            Assert.Throws<InvalidOperationException>(() => lib.Save(new GddDocument { Id = 9999, ProjectId = project.Id, Title = "Gone" }, "ann"));
            lib.DeleteProject(project.Id, "ann");
            Assert.Empty(lib.GetProjects());
        }
        finally
        {
            CoreTests.DeleteDb(path);
        }
    }

    [Fact]
    public async Task Team_api_reads_and_writes_in_the_host_library()
    {
        var path = TempDb();
        var certificatePath = Path.ChangeExtension(path, ".pfx");
        var host = new Library(path);
        var code = "ABCD-EFGH-JKMN";
        var server = new ShareServer(() => host, () => code);
        var port = FreePort();
        using var certificate = TeamCertificate.LoadOrCreate(certificatePath);
        var pin = TeamCertificate.Pin(certificate);
        await server.StartAsync(port, certificate, loopbackOnly: true);
        try
        {
            // Pasted with the chat message around it; one address does not answer.
            var invitation = Invitation.Parse($"Join us: gdd://nobody.invalid,localhost:{port}/abcd-efgh-jkmn/{pin} see you")!;
            Assert.Equal(["nobody.invalid", "localhost"], invitation.Hosts);
            var team = await RemoteLibrary.ConnectAsync(invitation);
            Assert.Equal(Dns.GetHostName(), team.HostName);

            var project = team.AddProject("Moon Garden", new Dictionary<string, string> { ["genre"] = "Cozy" });
            Assert.Equal("Cozy", Assert.Single(host.GetProjects()).Fact("genre"));
            team.UpdateProject(project with { Facts = new Dictionary<string, string> { ["genre"] = "Cozy, Farming sim" } });
            Assert.Equal("Cozy, Farming sim", host.GetProjects()[0].Fact("genre"));

            var doc = new GddDocument { ProjectId = project.Id, Title = "Pitch", TemplateKey = "pitch", Content = [1, 2, 3], Plain = "lunar" };
            team.Save(doc, "art");
            Assert.True(doc.Id > 0);
            Assert.Equal([1, 2, 3], host.GetDocument(doc.Id)!.Content);
            Assert.Equal("Pitch", Assert.Single(team.GetDocuments(project.Id, "lunar")).Title);
            Assert.Null(team.GetDocument(9999));
            Assert.Equal(host.Revision, team.Revision);

            Assert.Null(team.TryLock(doc.Id, "Art director", "art"));
            Assert.Equal("Art director", host.TryLock(doc.Id, "Designer", "design"));
            Assert.Equal("Art director", team.GetDocuments(project.Id, null, "design")[0].EditingBy);
            var copy = team.GetDocument(doc.Id)!;
            Assert.Throws<DocumentLockedException>(() => team.Save(copy, "design")); // refused by the host, not lost
            team.Unlock(doc.Id, "art");
            Assert.Null(host.TryLock(doc.Id, "Designer", "design"));

            var wrong = await Assert.ThrowsAsync<LibraryUnavailableException>(() =>
                RemoteLibrary.ConnectAsync(new Invitation(["localhost"], port, "WRONG-CODE", pin)));
            Assert.Contains("refused", wrong.Message);
            // Another computer answering at that address (or someone in between): its certificate does not match the pin.
            var impostor = await Assert.ThrowsAsync<LibraryUnavailableException>(() =>
                RemoteLibrary.ConnectAsync(new Invitation(["localhost"], port, code, OtherPin)));
            Assert.Contains("not the computer that made this invitation", impostor.Message);
            using (var plain = new HttpClient()) // the connection is encrypted: plain HTTP gets nothing
                await Assert.ThrowsAnyAsync<HttpRequestException>(() => plain.GetAsync($"http://localhost:{port}/"));
            code = "NEW1-CODE-HERE"; // the host made a new invitation: the old one stops working
            Assert.Throws<LibraryUnavailableException>(() => team.GetProjects());
        }
        finally
        {
            await server.StopAsync();
            CoreTests.DeleteDb(path);
            File.Delete(certificatePath);
        }
    }

    private static readonly string OtherPin = Base64Url.EncodeToString(SHA256.HashData("another computer"u8));

    [Fact]
    public void Certificate_is_kept_so_invitations_stay_valid()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gdd-test-{Guid.NewGuid():N}.pfx");
        try
        {
            string pin;
            using (var first = TeamCertificate.LoadOrCreate(path)) pin = TeamCertificate.Pin(first);
            Assert.Equal(43, pin.Length);
            using (var again = TeamCertificate.LoadOrCreate(path)) Assert.Equal(pin, TeamCertificate.Pin(again));
            File.WriteAllBytes(path, [1, 2, 3]); // damaged: a new certificate
            using (var replaced = TeamCertificate.LoadOrCreate(path)) Assert.NotEqual(pin, TeamCertificate.Pin(replaced));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Team_library_reports_an_unreachable_host()
    {
        var invitation = new Invitation(["localhost"], FreePort(), "ABCD-EFGH-JKMN", OtherPin);
        var error = await Assert.ThrowsAsync<LibraryUnavailableException>(() => RemoteLibrary.ConnectAsync(invitation));
        Assert.Contains("Could not reach", error.Message);
    }

    [Fact]
    public void Invitations_round_trip()
    {
        var code = Invitation.NewCode();
        Assert.Matches("^[A-Z2-9]{4}-[A-Z2-9]{4}-[A-Z2-9]{4}$", code);
        var invitation = new Invitation(["ALEX-PC", "192.168.1.20"], 8470, code, OtherPin);
        var parsed = Invitation.Parse(invitation.ToString())!;
        Assert.Equal(invitation.Hosts, parsed.Hosts);
        Assert.Equal((8470, code, OtherPin), (parsed.Port, parsed.Code, parsed.Pin)); // the pin keeps its case
        Assert.Equal(OtherPin, Invitation.Parse("Gdd" + invitation.ToString()[3..])!.Pin); // a chat app capitalised it
        Assert.Null(Invitation.Parse($"gdd://ALEX-PC:8470/{code}"));             // no pin
        Assert.Null(Invitation.Parse($"gdd://ALEX-PC:8470/{code}/{OtherPin}x")); // not a pin
        Assert.Null(Invitation.Parse("http://ALEX-PC:8470/"));
        Assert.Null(Invitation.Parse(null));
        Assert.Equal(Invitation.Normalize("abcd-efgh-jkmn"), Invitation.Normalize("ABCDEFGHJKMN"));
    }

    [Fact]
    public void Copying_projects_merges_those_with_the_same_name()
    {
        var (fromPath, toPath) = (TempDb(), TempDb());
        try
        {
            var from = new Library(fromPath);
            var moon = from.AddProject("Moon Garden", new Dictionary<string, string> { ["genre"] = "Cozy", ["platforms"] = "Switch" });
            from.Save(new GddDocument { ProjectId = moon.Id, Title = "Art bible", TemplateKey = "art", Content = [7] }, "");
            var sun = from.AddProject("Sun Forge", new Dictionary<string, string>());
            from.Save(new GddDocument { ProjectId = sun.Id, Title = "GDD", TemplateKey = "gdd" }, "");

            var to = new Library(toPath);
            var teamMoon = to.AddProject("moon garden ", new Dictionary<string, string> { ["genre"] = "", ["platforms"] = "PC" });
            to.Save(new GddDocument { ProjectId = teamMoon.Id, Title = "Pitch", TemplateKey = "pitch" }, "");

            Libraries.CopyProjects(from, to, "");

            var projects = to.GetProjects();
            Assert.Equal(2, projects.Count);
            var merged = Assert.Single(projects, p => p.Id == teamMoon.Id);
            Assert.Equal(("Cozy", "PC"), (merged.Fact("genre"), merged.Fact("platforms"))); // empty facts filled, others kept
            var docs = to.GetDocuments(teamMoon.Id, null);
            Assert.Equal(["Art bible", "Pitch"], docs.Select(d => d.Title).Order());
            Assert.Equal([7], to.GetDocument(docs.Single(d => d.Title == "Art bible").Id)!.Content);
            Assert.Single(to.GetDocuments(projects.Single(p => p.Name == "Sun Forge").Id, null));
        }
        finally
        {
            CoreTests.DeleteDb(fromPath);
            CoreTests.DeleteDb(toPath);
        }
    }

    [Fact]
    public void Library_moves_to_another_file()
    {
        var (path, target) = (TempDb(), TempDb());
        try
        {
            var lib = new Library(path);
            lib.AddProject("Moon Garden", new Dictionary<string, string>());
            lib.CopyTo(target);
            Assert.True(Library.IsLibraryFile(target));
            Assert.Equal("Moon Garden", Assert.Single(new Library(target).GetProjects()).Name);
            Assert.False(Library.IsLibraryFile(Path.Combine(AppContext.BaseDirectory, "GddStudio.dll")));

            var backup = lib.RetireAsBackup();
            Assert.NotNull(backup);
            Assert.False(File.Exists(path));
            Assert.True(Library.IsLibraryFile(backup));
            File.Delete(backup);
        }
        finally
        {
            CoreTests.DeleteDb(path);
            CoreTests.DeleteDb(target);
        }
    }

    [Fact]
    public void Settings_are_taken_once_from_the_old_library()
    {
        var (dbPath, settingsPath) = (TempDb(), Path.Combine(Path.GetTempPath(), $"gdd-test-{Guid.NewGuid():N}.json"));
        try
        {
            var old = new Library(dbPath);
            old.SetSetting("author", "Ann");
            old.SetSetting("theme", "Dark");

            var settings = new Settings(settingsPath, () => old);
            Assert.Equal(("Ann", "Dark"), (settings.Get("author"), settings.Get("theme")));
            settings.Set("author", "Bob");
            Assert.Equal("Bob", new Settings(settingsPath, () => throw new InvalidOperationException("read again")).Get("author"));
            Assert.Null(settings.Get("team"));
        }
        finally
        {
            CoreTests.DeleteDb(dbPath);
            File.Delete(settingsPath);
        }
    }

    [Fact]
    public void Shared_folders_are_told_from_cloud_folders()
    {
        Assert.Null(NetworkShare.SyncedBy(@"\\NAS\GDD\library.db"));
        Assert.Null(NetworkShare.SyncedBy(@"Z:\GDD\library.db"));
        Assert.Equal("Dropbox", NetworkShare.SyncedBy(@"C:\Users\Ann\Dropbox\GDD\library.db"));
        Assert.Null(NetworkShare.SyncedBy(@"C:\Users\Ann\Dropboxes\library.db"));
        Assert.Equal("Google Drive", NetworkShare.SyncedBy(@"G:\My Drive\GDD\library.db"));
        Assert.Equal("Google Drive", NetworkShare.SyncedBy(@"G:\Shared drives\Studio\library.db"));
        var oneDrive = Environment.GetEnvironmentVariable("OneDriveCommercial");
        try
        {
            Environment.SetEnvironmentVariable("OneDriveCommercial", @"C:\Users\Ann\OneDrive - Studio");
            Assert.Equal("OneDrive", NetworkShare.SyncedBy(@"C:\Users\Ann\OneDrive - Studio\GDD\library.db"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("OneDriveCommercial", oneDrive);
        }

        // Paths that are not \\server\share are used as they are; no network call is made for them.
        Assert.Equal(@"C:\GDD\library.db", NetworkShare.ToUnc(@"C:\GDD\library.db"));
        Assert.Equal(@"\\NAS\GDD\library.db", NetworkShare.ToUnc(@"\\NAS\GDD\library.db"));
        Assert.Null(NetworkShare.Connect(@"C:\GDD\library.db", IntPtr.Zero));
        Assert.Contains("shared folder too", NetworkShare.Connect(@"\\NAS", IntPtr.Zero));
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
