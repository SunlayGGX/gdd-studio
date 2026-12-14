using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GddStudio.Services;

/// <summary>A file a document shows: its path in the library, and what the page shows for it.</summary>
public sealed record MediaItem(string Path, BitmapSource Display)
{
    public bool IsPicture => Media.IsPicture(Path);
}

/// <summary>
/// Pictures, videos and other files in documents. The files stay in the library folder as they are, at full quality
/// (<see cref="MediaFiles"/>); a document holds their paths. The page shows pictures from a lighter copy decoded on
/// the fly, and other files as a card that opens them. UI thread only.
/// </summary>
public static class Media
{
    /// <summary>Pictures are shown on the page at most this wide: twice the text column, sharp on high-DPI screens.</summary>
    public const int DisplayWidth = 1600;

    private static readonly string[] Decodable = [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".tif", ".tiff", ".ico", ".webp", ".heic", ".avif"];

    public const string PictureFilter = "Pictures|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.tif;*.tiff;*.webp;*.heic;*.avif|All files|*.*";

    /// <summary>A picture the page can show (the others, such as .psd, show as a card).</summary>
    public static bool IsPicture(string path) =>
        MediaFiles.FolderFor(path) == "Pictures" && Decodable.Contains(System.IO.Path.GetExtension(path).ToLowerInvariant());

    /// <summary>“birch-hollow_02.jpg” becomes “Birch hollow 02”, for a moodboard caption.</summary>
    public static string Caption(string path)
    {
        var name = string.Join(' ', System.IO.Path.GetFileNameWithoutExtension(path).Split(['-', '_', '.', ' '], StringSplitOptions.RemoveEmptyEntries));
        return name.Length == 0 ? "" : char.ToUpperInvariant(name[0]) + name[1..];
    }

    // ---------- Adding files ----------

    /// <summary>Stores a file in the library, in its project's folder, and gets what the page shows for it.</summary>
    public static MediaItem AddFile(ILibrary library, string project, string file)
    {
        string path;
        using (var data = File.OpenRead(file)) path = library.SaveMedia(MediaFiles.PathFor(project, System.IO.Path.GetFileName(file)), data);
        return new MediaItem(path, Display(library, path, () => File.OpenRead(file)));
    }

    public static MediaItem AddBytes(ILibrary library, string project, string fileName, byte[] data)
    {
        var path = library.SaveMedia(MediaFiles.PathFor(project, fileName), new MemoryStream(data));
        return new MediaItem(path, Display(library, path, () => new MemoryStream(data)));
    }

    /// <summary>A picture that has no file (a screenshot on the clipboard), stored as PNG: lossless.</summary>
    public static MediaItem AddBitmap(ILibrary library, string project, BitmapSource bitmap, string fileName) =>
        AddBytes(library, project, fileName, Png(bitmap));

    /// <summary>
    /// Stores the files of a clipboard or drag-and-drop payload: files, or one picture (a screenshot, a picture copied
    /// from a browser). Empty when the payload is rich text: the editor pastes it itself, pictures included.
    /// </summary>
    public static List<MediaItem> FromData(IDataObject? data, ILibrary library, string project)
    {
        if (data is null || data.GetDataPresent(DataFormats.XamlPackage) || data.GetDataPresent(DataFormats.Rtf)) return [];
        if (data.GetData(DataFormats.FileDrop) is string[] files)
            return files.Where(File.Exists).Select(f => AddFile(library, project, f)).ToList();
        var name = $"Pasted {DateTime.Now:yyyy-MM-dd HHmmss}.png";
        if (data.GetData("PNG") is MemoryStream png) // as the other app made it, with its transparency
            return [AddBytes(library, project, name, png.ToArray())];
        return data.GetData(DataFormats.Bitmap) is BitmapSource bitmap ? [AddBitmap(library, project, bitmap, name)] : [];
    }

    public static bool HasFiles(IDataObject data) => data.GetData(DataFormats.FileDrop) is string[] files && files.Any(File.Exists);

    // ---------- Showing ----------

    private static readonly Dictionary<(string Library, string Path, DateTime Written), BitmapSource> Shown = [];

    /// <summary>What the page shows for a file: the picture (lighter), or a card. Pictures already shown are not read again.</summary>
    public static BitmapSource Display(ILibrary library, string path, Func<Stream>? source = null)
    {
        var file = library.MediaFile(path);
        var key = (library.Location, path, file is null ? default : File.GetLastWriteTimeUtc(file)); // a file changed outside shows anew
        if (Shown.TryGetValue(key, out var shown)) return shown;
        BitmapSource display;
        try
        {
            if (!IsPicture(path))
                display = Card(path, $"{MediaFiles.KindOf(path)}{Size(file)} · double-click to open");
            else
            {
                using var data = source?.Invoke() ?? library.OpenMedia(path);
                display = Decode(data, DisplayWidth);
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return Card(path, $"Not found in the library folder: {path}", missing: true); // not kept: it may come back
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException
                                       or System.Runtime.InteropServices.COMException)
        {
            display = Card(path, $"{MediaFiles.KindOf(path)}{Size(file)} · Windows can't show this format · double-click to open");
        }
        if (Shown.Count > 96) Shown.Clear(); // shortcut: crude cache bound, enough for the documents of one session
        return Shown[key] = display;
    }

    /// <summary>The picture at its full size, for the full-size view.</summary>
    public static BitmapSource FullQuality(ILibrary library, string path)
    {
        if (!IsPicture(path)) return Display(library, path);
        using var data = library.OpenMedia(path);
        return Decode(data, 0);
    }

    /// <summary>Gives the document's pictures and cards their look from the library's files.</summary>
    public static void Show(FlowDocument doc, ILibrary library)
    {
        foreach (var image in DocFormat.Images(doc).ToList())
            if (DocFormat.MediaPath(image) is { } path) image.Source = Display(library, path);
    }

    /// <summary>Opens the file in the app Windows uses for it; a teammate's file is opened from a copy.</summary>
    public static void Open(ILibrary library, string path)
    {
        var file = library.MediaFile(path);
        if (file is null)
        {
            var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "GDD Studio files");
            Directory.CreateDirectory(folder);
            file = System.IO.Path.Combine(folder, System.IO.Path.GetFileName(path));
            using var data = library.OpenMedia(path);
            using var copy = File.Create(file);
            data.CopyTo(copy);
        }
        Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
    }

    private static BitmapSource Decode(Stream data, int maxWidth)
    {
        var ms = new MemoryStream();
        data.CopyTo(ms);
        ms.Position = 0;
        var header = BitmapFrame.Create(ms, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
        var (width, angle) = (header.PixelWidth, Angle(header));
        ms.Position = 0;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = ms;
        if (maxWidth > 0 && width > maxWidth) image.DecodePixelWidth = maxWidth;
        image.EndInit();
        image.Freeze();
        if (angle == 0) return image;
        var upright = new TransformedBitmap(image, new RotateTransform(angle));
        upright.Freeze();
        return upright;
    }

    /// <summary>Phone photos are stored sideways with an orientation tag: the page shows them the way they were taken.</summary>
    private static int Angle(BitmapFrame frame)
    {
        try { return (frame.Metadata as BitmapMetadata)?.GetQuery("System.Photo.Orientation") switch { (ushort)3 => 180, (ushort)6 => 90, (ushort)8 => 270, _ => 0 }; }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException or ArgumentException) { return 0; } // formats without metadata
    }

    private static string Size(string? file) =>
        file is null ? "" : new FileInfo(file).Length switch
        {
            1 => " · 1 byte",
            < 1024 and var n => $" · {n} bytes",
            < 1024 * 1024 and var n => $" · {n / 1024.0:0} KB",
            var n => $" · {n / 1024.0 / 1024:0.#} MB",
        };

    // ---------- Earlier documents and pasted rich text ----------

    /// <summary>
    /// Moves into the library folder the pictures a document holds inside itself (documents of earlier versions, rich
    /// text pasted from other apps), losslessly: the stored bytes as they are, or PNG. Pictures pasted at their full
    /// size get a page width. True when something changed.
    /// </summary>
    public static bool Adopt(FlowDocument doc, ILibrary library, string project, string title, byte[]? content)
    {
        var changed = false;
        var n = 0;
        foreach (var image in DocFormat.Images(doc).ToList())
        {
            if (DocFormat.MediaPath(image) is not null || image.Source is not BitmapSource bitmap) continue;
            var (data, extension) = StoredPicture(content, bitmap) ?? (Png(bitmap), ".png");
            var item = AddBytes(library, project, $"{MediaFiles.Safe(title, "Picture")} {++n}{extension}", data);
            image.Source = item.Display;
            image.ToolTip = item.Path;
            if (double.IsNaN(image.Width) || image.Width > DocFormat.ContentWidth)
            {
                image.Width = DocFormat.FitWidth(item.Display);
                image.ClearValue(FrameworkElement.HeightProperty); // its own proportions give its height
            }
            changed = true;
        }
        return changed;
    }

    /// <summary>The picture's bytes as the document stored them (pictures load from parts of its package), BMP and TIFF as PNG.</summary>
    private static (byte[], string)? StoredPicture(byte[]? content, BitmapSource bitmap)
    {
        var source = bitmap.ToString();
        var at = source.LastIndexOf(",/", StringComparison.Ordinal);
        if (content is null || at < 0) return null;
        try
        {
            using var zip = new ZipArchive(new MemoryStream(content), ZipArchiveMode.Read);
            if (zip.GetEntry(source[(at + 2)..]) is not { } entry) return null;
            using var ms = new MemoryStream();
            using (var part = entry.Open()) part.CopyTo(ms);
            var extension = System.IO.Path.GetExtension(entry.Name).ToLowerInvariant();
            return extension is ".bmp" or ".tif" or ".tiff" ? (Png(bitmap), ".png") : (ms.ToArray(), extension == ".jpeg" ? ".jpg" : extension);
        }
        catch (InvalidDataException) { return null; }
    }

    private static byte[] Png(BitmapSource bitmap)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    // ---------- Cards ----------

    /// <summary>A card for a file the page can't show: its kind, name and size, or that it is missing.</summary>
    private static BitmapSource Card(string path, string detail, bool missing = false)
    {
        const int width = 560, height = 76;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRoundedRectangle(Brush(missing ? 0xFFF3F3u : 0xF1F2F7u), new Pen(Brush(missing ? 0xE0A0A0u : 0xCFD1DCu), 1),
                new Rect(0.5, 0.5, width - 1, height - 1), 10, 10);
            var glyph = missing ? "" : MediaFiles.FolderFor(path) switch
            {
                "Pictures" => "", "Videos" => "", "Audio" => "", _ => "",
            };
            var icon = Text(glyph, "Segoe Fluent Icons, Segoe MDL2 Assets", 26, missing ? 0xC62828u : 0x5B5FEFu, FontWeights.Normal, 40);
            dc.DrawText(icon, new Point(22, (height - icon.Height) / 2));
            dc.DrawText(Text(System.IO.Path.GetFileName(path), "Segoe UI", 15, 0x1F1F24, FontWeights.SemiBold, width - 90), new Point(70, 14));
            dc.DrawText(Text(detail, "Segoe UI", 12.5, 0x6B6B78, FontWeights.Normal, width - 90), new Point(70, 41));
        }
        var card = new RenderTargetBitmap(width * 2, height * 2, 192, 192, PixelFormats.Pbgra32); // sharp on high-DPI screens
        card.Render(visual);
        card.Freeze();
        return card;
    }

    private static FormattedText Text(string text, string font, double size, uint color, FontWeight weight, double maxWidth) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(new FontFamily(font), FontStyles.Normal, weight, FontStretches.Normal),
            size, Brush(color), 1.0) { MaxTextWidth = maxWidth, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };

    private static SolidColorBrush Brush(uint rgb)
    {
        var brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        return brush;
    }
}
