using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using GddStudio.Models;

namespace GddStudio.Services;

/// <summary>
/// What a teammate pastes to join a library: the host's names and addresses, its port, the team code (proves the
/// teammate to the host) and the pin of the host's certificate (proves the host to the teammate, see TeamCertificate),
/// e.g. gdd://ALEX-PC,192.168.1.20:8470/K7QM-9X2P-HC4T/3q2-7w… Not a web link, so chat apps leave it alone.
/// </summary>
public sealed partial record Invitation(IReadOnlyList<string> Hosts, int Port, string Code, string Pin)
{
    public override string ToString() => $"gdd://{string.Join(',', Hosts)}:{Port}/{Code}/{Pin}";

    /// <summary>The invitation found in the text (it may sit in a longer message), or null.</summary>
    public static Invitation? Parse(string? text)
    {
        var m = Pattern().Match(text ?? "");
        if (!m.Success || !int.TryParse(m.Groups["port"].Value, out var port) || port is < 1 or > 65535) return null;
        return new Invitation(m.Groups["hosts"].Value.Split(',', StringSplitOptions.RemoveEmptyEntries), port,
            m.Groups["code"].Value.ToUpperInvariant(), m.Groups["pin"].Value);
    }

    /// <summary>A new team code: 12 letters and digits that cannot be mistaken for one another, in groups of four.</summary>
    public static string NewCode()
    {
        var raw = RandomNumberGenerator.GetString("ABCDEFGHJKMNPQRSTUVWXYZ23456789", 12);
        return $"{raw[..4]}-{raw[4..8]}-{raw[8..]}";
    }

    /// <summary>Codes compare without their dashes and case.</summary>
    public static string Normalize(string code) => code.Replace("-", "").Trim().ToUpperInvariant();

    [GeneratedRegex(@"gdd://(?<hosts>[A-Za-z0-9_.\-,]+):(?<port>\d+)/(?<code>[A-Za-z0-9\-]+)/(?<pin>[A-Za-z0-9_\-]{43})(?![A-Za-z0-9_\-])", RegexOptions.IgnoreCase)]
    private static partial Regex Pattern();
}

// The wire format of the team API (see ShareServer).
public sealed record NewProject(string Name, Dictionary<string, string> Facts);
public sealed record SavedDocument(long Id, DateTime UpdatedUtc);
public sealed record LockRequest(string Holder, string Session);
public sealed record LockAnswer(string? Holder);
public sealed record HostInfo(string Name);
public sealed record SavedMedia(string Path);

/// <summary>The host or its library cannot be reached right now.</summary>
public sealed class LibraryUnavailableException(string message) : IOException(message);

/// <summary>
/// A teammate's library, reached through the GDD Studio running on their computer (see ShareServer).
/// Calls are synchronous like the file library's; after a failed call the others fail at once until
/// <see cref="Revision"/>, which the app polls, gets an answer again.
/// </summary>
public sealed class RemoteLibrary : ILibrary
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http;
    /// <summary>For files: no time limit, a video takes as long as it takes.</summary>
    private readonly HttpClient _files;
    private volatile bool _offline;

    private RemoteLibrary(HttpClient http, HttpMessageHandler handler, string hostName)
    {
        _http = http;
        _files = new HttpClient(handler, disposeHandler: false) { BaseAddress = http.BaseAddress, Timeout = Timeout.InfiniteTimeSpan };
        _files.DefaultRequestHeaders.Authorization = http.DefaultRequestHeaders.Authorization;
        HostName = hostName;
    }

    public string HostName { get; }
    public string Location => $"Team library on {HostName}";

    /// <summary>Reaches the library the invitation names, trying all its addresses at once.</summary>
    /// <exception cref="LibraryUnavailableException">No address answers, or the team code is not (or no longer) valid.</exception>
    public static async Task<RemoteLibrary> ConnectAsync(Invitation invitation)
    {
        var tries = invitation.Hosts.Select(host => ProbeAsync(host, invitation)).ToList();
        string? refusal = null;
        while (tries.Count > 0)
        {
            var done = await Task.WhenAny(tries);
            tries.Remove(done);
            if (done.IsCompletedSuccessfully) return done.Result;
            if (done.Exception?.GetBaseException() is RefusedException refused) refusal ??= refused.Message;
        }
        throw new LibraryUnavailableException(refusal ??
            $"Could not reach the team library on {string.Join(" or ", invitation.Hosts)}. Check that GDD Studio is open there with sharing on, and that both computers are on the same network.");
    }

    /// <summary>The host answered, but the invitation does not match it any more.</summary>
    private sealed class RefusedException(string message) : Exception(message);

    private static async Task<RemoteLibrary> ProbeAsync(string host, Invitation invitation)
    {
        var wrongCertificate = false;
        var handler = new SocketsHttpHandler
        {
            // Self-made certificate: neither its name nor its issuer can be checked, its pin can.
            SslOptions = { RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                !(wrongCertificate = certificate is null || TeamCertificate.Pin(certificate) != invitation.Pin) },
        };
        var http = new HttpClient(handler) { BaseAddress = new Uri($"https://{host}:{invitation.Port}/"), Timeout = TimeSpan.FromSeconds(8) };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", invitation.Code);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        try
        {
            using var response = await http.GetAsync("api/info", cts.Token);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                throw new RefusedException($"{host} refused the invitation: its team code was changed. Ask your teammate to copy the invitation again.");
            response.EnsureSuccessStatusCode();
            var info = await response.Content.ReadFromJsonAsync<HostInfo>(Json, cts.Token);
            return new RemoteLibrary(http, handler, info?.Name ?? host);
        }
        catch (HttpRequestException) when (wrongCertificate)
        {
            http.Dispose();
            throw new RefusedException($"{host} answered, but it is not the computer that made this invitation (its certificate differs). " +
                "Ask your teammate to copy the invitation again; if they did not change anything, someone may be intercepting the network.");
        }
        catch
        {
            http.Dispose();
            throw;
        }
    }

    public long Revision => Call<long>(HttpMethod.Get, "api/revision", probe: true);

    public List<Project> GetProjects() => Call<List<Project>>(HttpMethod.Get, "api/projects");

    public Project AddProject(string name, IReadOnlyDictionary<string, string> facts) =>
        Call<Project>(HttpMethod.Post, "api/projects", new NewProject(name, new Dictionary<string, string>(facts)));

    public void UpdateProject(Project p) => Call<object>(HttpMethod.Put, "api/projects", p);

    public void DeleteProject(long id, string session) => Call<object>(HttpMethod.Delete, $"api/projects/{id}?session={Esc(session)}");

    public List<GddDocument> GetDocuments(long? projectId, string? search, string session = "") =>
        Call<List<GddDocument>>(HttpMethod.Get, $"api/documents?project={projectId}&q={Esc(search ?? "")}&session={Esc(session)}");

    public GddDocument? GetDocument(long id) => Call<GddDocument?>(HttpMethod.Get, $"api/documents/{id}");

    public void Save(GddDocument d, string session)
    {
        var saved = Call<SavedDocument>(HttpMethod.Post, $"api/documents?session={Esc(session)}", d);
        d.Id = saved.Id;
        d.UpdatedUtc = saved.UpdatedUtc;
    }

    public void DeleteDocument(long id, string session) => Call<object>(HttpMethod.Delete, $"api/documents/{id}?session={Esc(session)}");

    public string? TryLock(long documentId, string holder, string session) =>
        Call<LockAnswer>(HttpMethod.Post, $"api/locks/{documentId}", new LockRequest(holder, session)).Holder;

    public void Unlock(long documentId, string session) => Call<object>(HttpMethod.Delete, $"api/locks/{documentId}?session={Esc(session)}");

    public string SaveMedia(string path, Stream data)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"api/media?path={Esc(path)}") { Content = new StreamContent(data) };
        using var response = SendFile(request);
        return JsonSerializer.Deserialize<SavedMedia>(response.Content.ReadAsStream(), Json)!.Path;
    }

    /// <summary>Downloads the whole file: pictures are shown at once, other files are opened from a copy.</summary>
    public Stream OpenMedia(string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/media?path={Esc(path)}");
        using var response = SendFile(request);
        var copy = new MemoryStream();
        response.Content.ReadAsStream().CopyTo(copy);
        copy.Position = 0;
        return copy;
    }

    public string? MediaFile(string path) => null;

    private HttpResponseMessage SendFile(HttpRequestMessage request)
    {
        HttpResponseMessage response;
        try { response = _files.Send(request, HttpCompletionOption.ResponseHeadersRead); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException) { throw Unavailable(); }
        if (response.IsSuccessStatusCode) return response;
        using (response)
            throw response.StatusCode switch
            {
                HttpStatusCode.NotFound => new FileNotFoundException($"{request.RequestUri} is not in the team library.", request.RequestUri?.ToString()),
                HttpStatusCode.Unauthorized => new LibraryUnavailableException($"{HostName} changed its team code. Ask your teammate to copy the invitation again, then join with it."),
                _ => new InvalidOperationException($"{HostName} could not do it: {Text(response)}"),
            };
    }

    private static string Esc(string s) => Uri.EscapeDataString(s);

    private T Call<T>(HttpMethod method, string path, object? body = null, bool probe = false)
    {
        if (_offline && !probe) throw Unavailable();
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(body, Json));
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }
        HttpResponseMessage response;
        try { response = _http.Send(request); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _offline = true;
            throw Unavailable();
        }
        using (response)
        {
            _offline = false;
            switch (response.StatusCode)
            {
                case HttpStatusCode.NotFound when method == HttpMethod.Get:
                    return default!;
                case HttpStatusCode.Conflict:
                    throw new DocumentLockedException(Text(response));
                case HttpStatusCode.Unauthorized:
                    throw new LibraryUnavailableException($"{HostName} changed its team code. Ask your teammate to copy the invitation again, then join with it.");
                case >= HttpStatusCode.BadRequest:
                    throw new InvalidOperationException($"{HostName} could not do it: {Text(response)}");
            }
            if (typeof(T) == typeof(object)) return default!;
            using var stream = response.Content.ReadAsStream();
            return JsonSerializer.Deserialize<T>(stream, Json)!;
        }
    }

    private LibraryUnavailableException Unavailable() =>
        new($"Can't reach the team library on {HostName} right now. GDD Studio keeps trying; check that it is open there.");

    private static string Text(HttpResponseMessage response)
    {
        using var reader = new StreamReader(response.Content.ReadAsStream());
        var text = reader.ReadToEnd().Trim();
        return text.Length > 0 ? text : response.ReasonPhrase ?? response.StatusCode.ToString();
    }
}
