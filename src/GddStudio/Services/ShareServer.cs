using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace GddStudio.Services;

/// <summary>
/// Read-only web viewer of the library for collaborators on the local network.
/// Serves pre-rendered HTML from the database; there is no write endpoint.
/// </summary>
public sealed class ShareServer(Library library)
{
    private WebApplication? _app;

    public async Task StartAsync(int port)
    {
        await StopAsync();
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(o => o.ListenAnyIP(port));
        var app = builder.Build();
        app.Use((context, next) =>
        {
            // Pages carry no script: forbid any, so document content can never run code in a viewer's browser.
            var h = context.Response.Headers;
            h.ContentSecurityPolicy = "default-src 'none'; img-src data:; style-src 'unsafe-inline'; form-action 'self'";
            h.XContentTypeOptions = "nosniff";
            h.CacheControl = "no-store";
            return next(context);
        });
        app.MapGet("/", (string? q) => Html(WebPages.Index(library.GetDocuments(null, q), q)));
        app.MapGet("/doc/{id:long}", (long id) =>
            library.GetDocument(id) is { } doc ? Html(WebPages.Document(doc, standalone: false)) : Results.NotFound());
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
    public static IEnumerable<string> LocalUrls(int port)
    {
        yield return $"http://{Dns.GetHostName()}:{port}/";
        var addresses = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address)
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
            .Distinct();
        foreach (var a in addresses) yield return $"http://{a}:{port}/";
    }

    private static IResult Html(string html) => Results.Content(html, "text/html; charset=utf-8");
}
