using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace GddStudio.Services;

/// <param name="Url">The installer, or null when the feed gives none this app may download (then send the user to the website).</param>
public sealed record UpdateInfo(Version Version, string? Url, string? Sha256, string Notes);

/// <summary>
/// Update check against docs/latest.json on the project's GitHub Pages site, and in-place upgrade with the new MSI.
/// </summary>
public static class Updater
{
    public const string Website = "https://sunlayggx.github.io/gdd-studio/";
    public const string Feed = Website + "latest.json";
    /// <summary>Only installers from the project's own GitHub releases are downloaded.</summary>
    private const string DownloadPrefix = "https://github.com/SunlayGGX/gdd-studio/releases/download/";

    public static Version Current { get; } = typeof(Updater).Assembly.GetName().Version is { } v
        ? new Version(v.Major, v.Minor, Math.Max(v.Build, 0))
        : new Version(0, 0, 0);

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"GDDStudio/{Current}");
        return http;
    }

    /// <summary>The newer version the feed announces, or null when this one is current.</summary>
    public static async Task<UpdateInfo?> CheckAsync(CancellationToken ct = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var json = await Http.GetStringAsync($"{Feed}?t={DateTime.UtcNow.Ticks}", timeout.Token); // bypass caches
        return Parse(json, Current);
    }

    public static UpdateInfo? Parse(string json, Version current)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var version = Version.Parse(root.GetProperty("version").GetString() ?? "");
        if (version <= current) return null;
        var url = Text(root, "url");
        var sha = Text(root, "sha256");
        var safe = url is not null && url.StartsWith(DownloadPrefix, StringComparison.Ordinal)
                   && url.EndsWith(".msi", StringComparison.OrdinalIgnoreCase) && sha is { Length: 64 };
        return new UpdateInfo(version, safe ? url : null, safe ? sha!.ToLowerInvariant() : null, Text(root, "notes") ?? "");
    }

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;

    /// <summary>Downloads the installer to the temp folder and checks its SHA-256 against the feed.</summary>
    public static async Task<string> DownloadAsync(UpdateInfo update, IProgress<int> percent, CancellationToken ct = default)
    {
        if (update.Url is null || update.Sha256 is null) throw new InvalidOperationException("This update can only be downloaded from the website.");
        var path = Path.Combine(Path.GetTempPath(), $"GDDStudio-Setup-{update.Version}.msi");
        using (var response = await Http.GetAsync(update.Url, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? 0;
            await using var source = await response.Content.ReadAsStreamAsync(ct);
            await using var file = File.Create(path);
            var buffer = new byte[81920];
            long done = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, ct)) > 0)
            {
                await file.WriteAsync(buffer.AsMemory(0, read), ct);
                done += read;
                if (total > 0) percent.Report((int)(done * 100 / total));
            }
        }
        string hash;
        await using (var check = File.OpenRead(path))
            hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(check, ct));
        if (hash != update.Sha256)
        {
            File.Delete(path);
            throw new InvalidDataException("The downloaded installer is damaged (its checksum does not match). Try again later.");
        }
        return path;
    }

    /// <summary>Removes installers and scripts left in the temp folder by an earlier update.</summary>
    public static void DeleteDownloads()
    {
        var temp = Path.GetTempPath();
        foreach (var file in Directory.EnumerateFiles(temp, "GDDStudio-Setup-*.msi").Append(Path.Combine(temp, "GDDStudio-update.cmd")))
            try { File.Delete(file); }
            catch (IOException) { } // in use: next time
            catch (UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Runs the installer once this app has exited: same install folder, previous feature choices kept (MSI major upgrade),
    /// progress bar only, then starts GDD Studio again. Windows asks for administrator approval.
    /// </summary>
    public static void InstallAfterExit(string msiPath)
    {
        var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "GddStudio.exe");
        var folder = AppContext.BaseDirectory.TrimEnd('\\');
        // shortcut: a build run from source (bin\) upgrades the default install folder, never its own; fine for development.
        var target = folder.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase) ? "" : $" INSTALLFOLDER=\"{folder}\"";
        var script = Path.Combine(Path.GetTempPath(), "GDDStudio-update.cmd");
        var pid = Environment.ProcessId;
        File.WriteAllText(script, $"""
            @echo off
            rem Waits for GDD Studio to close, so none of its files is in use.
            :wait
            tasklist /fi "PID eq {pid}" /nh | find "{pid}" >nul && (timeout /t 1 /nobreak >nul & goto wait)
            start "" /wait msiexec.exe /i "{msiPath}"{target} /passive /norestart
            start "" "{exe}"
            """);
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{script}\"") { CreateNoWindow = true, UseShellExecute = false });
    }
}
