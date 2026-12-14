using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using GddStudio.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Logging;

namespace GddStudio.Services;

/// <summary>
/// Shares the library on the local network: a read-only web viewer for browsers (pre-rendered HTML, no script),
/// and under /api the team API that teammates' GDD Studio (<see cref="RemoteLibrary"/>) reads and writes through.
/// The API answers only requests that carry the team code of the invitation.
/// </summary>
public sealed class ShareServer(Func<ILibrary> library, Func<string> teamCode)
{
    private WebApplication? _app;

    /// <param name="certificate">Encrypts every connection (HTTPS), see <see cref="TeamCertificate"/>.</param>
    /// <param name="loopbackOnly">Tests: listen on this computer only (no firewall prompt).</param>
    public async Task StartAsync(int port, X509Certificate2 certificate, bool loopbackOnly = false)
    {
        await StopAsync();
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(o =>
        {
            if (loopbackOnly) o.ListenLocalhost(port, l => l.UseHttps(certificate));
            else o.ListenAnyIP(port, l => l.UseHttps(certificate));
            o.Limits.MaxRequestBodySize = null; // teammates upload videos; only the team API reads request bodies
        });
        var app = builder.Build();
        app.Use((context, next) =>
        {
            // Pages carry no script: forbid any, so document content can never run code in a viewer's browser.
            var h = context.Response.Headers;
            h.ContentSecurityPolicy = "default-src 'none'; img-src 'self' data:; media-src 'self'; style-src 'unsafe-inline'; form-action 'self'";
            h.XContentTypeOptions = "nosniff";
            h.CacheControl = "no-store";
            return next(context);
        });
        app.MapGet("/", (string? q) => Html(WebPages.Index(library().GetDocuments(null, q), q)));
        app.MapGet("/doc/{id:long}", (long id) =>
            library().GetDocument(id) is { } doc ? Html(WebPages.Document(doc, standalone: false)) : Results.NotFound());
        app.MapGet("/media/{**path}", (string path) => MediaResult(path)); // the pictures, videos and files documents show
        MapTeamApi(app);
        await app.StartAsync();
        _app = app;
    }

    public async Task StopAsync()
    {
        if (_app is null) return;
        var app = _app;
        _app = null;
        await app.StopAsync();
        await app.DisposeAsync();
    }

    /// <summary>Addresses collaborators can type in a browser: the computer name, then each LAN IPv4 address.</summary>
    public static IEnumerable<string> LocalUrls(int port) => LocalHosts().Select(host => $"https://{host}:{port}/");

    /// <summary>The computer name, then each LAN IPv4 address.</summary>
    public static IEnumerable<string> LocalHosts()
    {
        yield return Dns.GetHostName();
        var addresses = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address)
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
            .Distinct();
        foreach (var a in addresses) yield return a.ToString();
    }

    private void MapTeamApi(WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            if (!context.Request.Path.StartsWithSegments("/api")) { await next(context); return; }
            if (!HasTeamCode(context.Request.Headers.Authorization.ToString()))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }
            try { await next(context); }
            catch (Exception ex) when (!context.Response.HasStarted)
            {
                context.Response.StatusCode = ex is DocumentLockedException ? StatusCodes.Status409Conflict : StatusCodes.Status500InternalServerError;
                await context.Response.WriteAsync(ex.Message);
            }
        });
        var api = app.MapGroup("/api");
        api.MapGet("/info", () => new HostInfo(Dns.GetHostName()));
        api.MapGet("/revision", () => library().Revision);
        api.MapGet("/projects", () => library().GetProjects());
        api.MapPost("/projects", (NewProject p) => library().AddProject(p.Name, p.Facts));
        api.MapPut("/projects", (Project p) => library().UpdateProject(p));
        api.MapDelete("/projects/{id:long}", (long id, string session) => library().DeleteProject(id, session));
        api.MapGet("/documents", (long? project, string? q, string session) => library().GetDocuments(project, q, session));
        api.MapGet("/documents/{id:long}", (long id) => library().GetDocument(id) is { } d ? Results.Json(d) : Results.NotFound());
        api.MapPost("/documents", (GddDocument d, string session) =>
        {
            library().Save(d, session);
            return new SavedDocument(d.Id, d.UpdatedUtc);
        });
        api.MapDelete("/documents/{id:long}", (long id, string session) => library().DeleteDocument(id, session));
        api.MapPost("/locks/{id:long}", (long id, LockRequest r) => new LockAnswer(library().TryLock(id, r.Holder, r.Session)));
        api.MapDelete("/locks/{id:long}", (long id, string session) => library().Unlock(id, session));
        api.MapGet("/media", (string path) => MediaResult(path));
        api.MapPost("/media", async (string path, HttpRequest request) =>
        {
            if (!MediaFiles.IsMediaPath(path)) return Results.BadRequest("Not a file of the library.");
            var temp = Path.GetTempFileName(); // the whole file first: a dropped connection leaves nothing half-written in the library
            try
            {
                await using (var file = File.Create(temp)) await request.Body.CopyToAsync(file);
                await using var data = File.OpenRead(temp);
                return Results.Json(new SavedMedia(library().SaveMedia(path, data)));
            }
            finally { File.Delete(temp); }
        });
    }

    private static readonly FileExtensionContentTypeProvider ContentTypes = new();

    /// <summary>A file of the library, as it is; videos can be sought through (range requests).</summary>
    private IResult MediaResult(string path)
    {
        if (!MediaFiles.IsMediaPath(path)) return Results.BadRequest();
        return library().MediaFile(path) is { } file
            ? Results.File(file, ContentTypes.TryGetContentType(file, out var type) ? type : "application/octet-stream", enableRangeProcessing: true)
            : Results.NotFound();
    }

    private bool HasTeamCode(string authorization)
    {
        const string scheme = "Bearer ";
        if (!authorization.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)) return false;
        var given = Encoding.UTF8.GetBytes(Invitation.Normalize(authorization[scheme.Length..]));
        var expected = Encoding.UTF8.GetBytes(Invitation.Normalize(teamCode()));
        return expected.Length > 0 && CryptographicOperations.FixedTimeEquals(given, expected);
    }

    private static IResult Html(string html) => Results.Content(html, "text/html; charset=utf-8");
}
