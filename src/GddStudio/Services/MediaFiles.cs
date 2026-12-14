using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace GddStudio.Services;

/// <summary>
/// Pictures, videos and every other file of a library live as they are, untouched, in folders beside the library file:
/// Pictures, Videos, Audio, Models and Files, each with a folder per project. Documents refer to them by their path
/// relative to the library folder, such as "Pictures/Lanternwood/birch-hollow.jpg". No UI here: the team server uses it.
/// </summary>
public static partial class MediaFiles
{
    public static readonly (string Folder, string Kind, string[] Extensions)[] Kinds =
    [
        ("Pictures", "Picture", [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".tif", ".tiff", ".webp", ".heic", ".avif", ".ico",
            ".svg", ".psd", ".kra", ".xcf", ".tga", ".exr", ".dds"]),
        ("Videos", "Video", [".mp4", ".mov", ".m4v", ".webm", ".mkv", ".avi", ".wmv"]),
        ("Audio", "Sound", [".mp3", ".wav", ".ogg", ".flac", ".m4a", ".aac", ".wma", ".opus"]),
        ("Models", "3D model", [".fbx", ".obj", ".blend", ".gltf", ".glb", ".stl", ".dae", ".3ds", ".max", ".ma", ".mb", ".usd", ".usdz"]),
    ];

    /// <summary>Where files of no other kind go: PDFs, spreadsheets, archives…</summary>
    public const string OtherFolder = "Files";

    public static IEnumerable<string> Folders => Kinds.Select(k => k.Folder).Append(OtherFolder);

    public static string FolderFor(string fileName) =>
        Kinds.FirstOrDefault(k => k.Extensions.Contains(Path.GetExtension(fileName).ToLowerInvariant())).Folder ?? OtherFolder;

    /// <summary>"Picture", "Video"… for people.</summary>
    public static string KindOf(string path) =>
        Kinds.FirstOrDefault(k => k.Extensions.Contains(Path.GetExtension(path).ToLowerInvariant())).Kind ?? "File";

    /// <summary>Where a new file of a project goes: its kind's folder, then the project's folder.</summary>
    public static string PathFor(string project, string fileName) =>
        $"{FolderFor(fileName)}/{Safe(project, "Project")}/{Safe(fileName, "File")}";

    /// <summary>A name every file system accepts, keeping it readable.</summary>
    public static string Safe(string name, string fallback)
    {
        var cleaned = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c is '/' or '\\' ? ' ' : c));
        cleaned = Regex.Replace(cleaned, @"\s+", " ").Trim().Trim('.').Trim();
        if (cleaned.Length > 100) cleaned = cleaned[..(100 - Path.GetExtension(cleaned).Length)].TrimEnd() + Path.GetExtension(cleaned);
        return cleaned.Length == 0 ? fallback : cleaned;
    }

    /// <summary>A path of the form "Folder/…/name": one of the media folders, no way out of it.</summary>
    public static bool IsMediaPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\\') || path.Contains(':')) return false;
        var parts = path.Split('/');
        return parts.Length >= 2 && Folders.Contains(parts[0]) && parts.All(p => p.Trim().Length > 0 && p is not ("." or ".."));
    }

    /// <summary>The file a media path names in the library folder. Refuses anything that would lead out of the media folders.</summary>
    public static string Resolve(string root, string path)
    {
        if (!IsMediaPath(path)) throw new ArgumentException($"“{path}” is not a file of the library.");
        var rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(rootFull, path.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException($"“{path}” is not a file of the library.");
        return full;
    }

    /// <summary>
    /// Stores a file at a path of the library, as it is. When another file already has that name, it goes beside it as
    /// “name (2).ext”; the same file stored twice is kept once. Returns the path used.
    /// </summary>
    public static string Save(string root, string path, Stream data)
    {
        var target = Resolve(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var temp = Path.Combine(Path.GetDirectoryName(target)!, $".{Guid.NewGuid():N}.part");
        try
        {
            using (var file = File.Create(temp)) data.CopyTo(file);
            var folder = path[..path.LastIndexOf('/')];
            var (name, extension) = (Path.GetFileNameWithoutExtension(path), Path.GetExtension(path));
            for (var n = 1; ; n++)
            {
                var candidate = n == 1 ? path : $"{folder}/{name} ({n}){extension}";
                var file = Resolve(root, candidate);
                if (File.Exists(file))
                {
                    if (SameContent(file, temp)) return candidate;
                    continue;
                }
                try
                {
                    File.Move(temp, file);
                    return candidate;
                }
                catch (IOException) when (File.Exists(file)) { n--; } // someone else wrote that name just now: look again
            }
        }
        finally { File.Delete(temp); }
    }

    private static bool SameContent(string a, string b)
    {
        if (new FileInfo(a).Length != new FileInfo(b).Length) return false;
        using var x = File.OpenRead(a);
        using var y = File.OpenRead(b);
        return SHA256.HashData(x).AsSpan().SequenceEqual(SHA256.HashData(y));
    }

    /// <summary>Copies the media folders of a library folder to another; files already there are kept.</summary>
    public static void CopyFolders(string fromRoot, string toRoot)
    {
        foreach (var folder in Folders)
        {
            var from = Path.Combine(fromRoot, folder);
            if (!Directory.Exists(from)) continue;
            foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(toRoot, Path.GetRelativePath(fromRoot, file));
                if (File.Exists(target) || Path.GetFileName(file).EndsWith(".part", StringComparison.Ordinal)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }
        }
    }

    // ---------- In documents ----------

    /// <summary>The address of a library file in a document's HTML, served by the team viewer.</summary>
    public static string Url(string path) => "/media/" + string.Join('/', path.Split('/').Select(Uri.EscapeDataString));

    [GeneratedRegex("""(?<attr>(?:src|href))="/media/(?<path>[^"]+)""")]
    private static partial Regex UrlPattern();

    /// <summary>The library files a document's HTML shows or links to.</summary>
    public static IEnumerable<string> PathsIn(string html) =>
        UrlPattern().Matches(html).Select(m => Unescape(m.Groups["path"].Value)).Where(IsMediaPath).Distinct();

    /// <summary>The HTML with each library address replaced (by a file beside an exported page, for example).</summary>
    public static string ReplaceUrls(string html, Func<string, string> url) =>
        UrlPattern().Replace(html, m => $"{m.Groups["attr"].Value}=\"{WebUtility.HtmlEncode(url(Unescape(m.Groups["path"].Value)))}\"");

    private static string Unescape(string url) => string.Join('/', WebUtility.HtmlDecode(url).Split('/').Select(Uri.UnescapeDataString));

    /// <summary>
    /// Points a stored document at other paths for some of its files (copied to another library under other names):
    /// in its content, where each picture carries its path, and in its HTML.
    /// </summary>
    public static (byte[] Content, string Html) Rename(byte[] content, string html, IReadOnlyDictionary<string, string> renames)
    {
        using var ms = new MemoryStream();
        ms.Write(content);
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Update, leaveOpen: true))
            foreach (var entry in zip.Entries.Where(e => e.FullName.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)).ToList())
            {
                string xaml;
                using (var reader = new StreamReader(entry.Open())) xaml = reader.ReadToEnd();
                var renamed = renames.Aggregate(xaml, (x, r) => x.Replace($"ToolTip=\"{Attribute(r.Key)}\"", $"ToolTip=\"{Attribute(r.Value)}\""));
                if (renamed == xaml) continue;
                var name = entry.FullName;
                entry.Delete();
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(renamed);
            }
        return (ms.ToArray(), ReplaceUrls(html, p => Url(renames.GetValueOrDefault(p, p))));
    }

    /// <summary>As the XAML writer escapes an attribute value.</summary>
    private static string Attribute(string value) =>
        value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
}
