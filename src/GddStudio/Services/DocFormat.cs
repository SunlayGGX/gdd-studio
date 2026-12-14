using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GddStudio.Knowledge;
using GddStudio.Models;
using Section = System.Windows.Documents.Section;

namespace GddStudio.Services;

/// <summary>
/// Document format helpers: FlowDocument storage (XamlPackage), generation from templates,
/// heading styles, and HTML rendering for the web viewer and exports. UI thread only.
/// </summary>
public static class DocFormat
{
    public const double BodySize = 96.0 / 72 * 11; // 11 pt
    /// <summary>Width of the editor's text column: a Letter page (816) less its margins (2 × 88).</summary>
    public const double ContentWidth = 640;
    private const double CaptionSize = 96.0 / 72 * 9;
    private static readonly double[] HeadingSizes = [96.0 / 72 * 22, 96.0 / 72 * 16, 96.0 / 72 * 13];

    public static readonly Brush TextBrush = Frozen(Color.FromRgb(0x1F, 0x1F, 0x24));
    public static readonly Brush GuidanceBrush = Frozen(Color.FromRgb(0x8A, 0x8A, 0x96));

    public static FlowDocument Create() => new()
    {
        FontFamily = new FontFamily("Segoe UI"),
        FontSize = BodySize,
        Foreground = TextBrush,
        Background = Brushes.Transparent,
        PagePadding = new Thickness(0),
        TextAlignment = TextAlignment.Left,
    };

    public static FlowDocument Load(byte[]? data)
    {
        var doc = Create();
        if (data is { Length: > 0 })
            new TextRange(doc.ContentStart, doc.ContentEnd).Load(new MemoryStream(data), DataFormats.XamlPackage);
        return doc;
    }

    /// <summary>
    /// The document as stored. Pictures and other files of the library are stored as their path only (see
    /// <see cref="MediaPath"/>): their own files keep them at full quality, so the package gets a 1-pixel stand-in.
    /// </summary>
    public static byte[] Save(FlowDocument doc)
    {
        var shown = Images(doc).Where(i => MediaPath(i) is not null).Select(i => (Image: i, i.Source)).ToList();
        foreach (var (image, _) in shown) image.Source = StandIn;
        try
        {
            using var ms = new MemoryStream();
            new TextRange(doc.ContentStart, doc.ContentEnd).Save(ms, DataFormats.XamlPackage);
            return ms.ToArray();
        }
        finally
        {
            foreach (var (image, source) in shown) image.Source = source; // same dispatcher frame: never drawn in between
        }
    }

    private static readonly BitmapSource StandIn = FrozenPixel();

    private static BitmapSource FrozenPixel()
    {
        var pixel = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4], 4);
        pixel.Freeze();
        return pixel;
    }

    /// <summary>Stores the flow document into the record's content, HTML and search text.</summary>
    public static void Fill(GddDocument target, FlowDocument doc)
    {
        target.Content = Save(doc);
        target.Html = ToHtml(doc);
        target.Plain = new TextRange(doc.ContentStart, doc.ContentEnd).Text;
        target.Todo = GuidanceRuns(doc).Count();
    }

    // ---------- Guidance (template placeholders) ----------

    /// <summary>A template prompt still waiting for its answer: grey italic text, as written by <see cref="FromTemplate"/>.</summary>
    public static bool IsGuidance(Inline? inline) =>
        inline is Run { Foreground: SolidColorBrush brush } run && run.FontStyle == FontStyles.Italic
        && brush.Color == ((SolidColorBrush)GuidanceBrush).Color;

    /// <summary>The guidance runs of the document, in reading order.</summary>
    public static IEnumerable<Run> GuidanceRuns(FlowDocument doc) =>
        Paragraphs(doc.Blocks).SelectMany(p => p.Inlines).Where(IsGuidance).Cast<Run>();

    // ---------- Headings ----------

    public static Paragraph Heading(string text, int level)
    {
        var p = new Paragraph(new Run(text));
        ApplyHeading(p, level);
        return p;
    }

    /// <summary>Level 1-3 = heading, 0 = body text.</summary>
    public static void ApplyHeading(Paragraph p, int level)
    {
        p.FontSize = level == 0 ? BodySize : HeadingSizes[level - 1];
        p.FontWeight = level == 0 ? FontWeights.Normal : level == 3 ? FontWeights.SemiBold : FontWeights.Bold;
        p.Margin = level == 0 ? new Thickness(0, 0, 0, 10) : new Thickness(0, level == 1 ? 20 : 16, 0, 6);
        ClearRunSizes(p.Inlines);
    }

    /// <summary>Headings are recognised by size, so the HTML keeps h1/h2/h3 after a save/load round trip.</summary>
    public static int HeadingLevel(Paragraph p)
    {
        var size = p.FontSize;
        if (size >= 26) return 1;
        if (size >= 19.5) return 2;
        return size >= 16.5 && p.FontWeight.ToOpenTypeWeight() >= 600 ? 3 : 0;
    }

    private static void ClearRunSizes(InlineCollection inlines)
    {
        foreach (var i in inlines)
        {
            i.ClearValue(TextElement.FontSizeProperty);
            i.ClearValue(TextElement.FontWeightProperty);
            if (i is Span s) ClearRunSizes(s.Inlines);
        }
    }

    public static IEnumerable<Paragraph> Paragraphs(IEnumerable<Block> blocks)
    {
        foreach (var b in blocks)
        {
            IEnumerable<Paragraph> children = b switch
            {
                Paragraph p => [p],
                List l => l.ListItems.SelectMany(li => Paragraphs(li.Blocks)),
                Table t => t.RowGroups.SelectMany(g => g.Rows).SelectMany(r => r.Cells).SelectMany(c => Paragraphs(c.Blocks)),
                Section s => Paragraphs(s.Blocks),
                _ => [],
            };
            foreach (var p in children) yield return p;
        }
    }

    // ---------- Pictures ----------

    /// <summary>The pictures of a document, wherever they are: paragraphs, lists, tables.</summary>
    public static IEnumerable<Image> Images(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is Image image) yield return image;
            else foreach (var inner in Images(child)) yield return inner;
        }
    }

    /// <summary>A picture's width on the page: as wide as it is, up to the text column, and no taller than about half a page.</summary>
    public static double FitWidth(BitmapSource bitmap) =>
        Math.Round(Math.Min(Math.Min(bitmap.PixelWidth, ContentWidth), bitmap.PixelWidth * 540.0 / Math.Max(1, bitmap.PixelHeight)));

    /// <summary>
    /// The library file a picture shows (“Pictures/Lanternwood/birch-hollow.jpg”). It travels with the picture in the
    /// document as its tooltip, the one free text a stored picture keeps, and shows when hovering it. Null for a picture
    /// held inside the document (earlier versions, see <see cref="Media.Adopt"/>).
    /// </summary>
    public static string? MediaPath(Image image) => image.ToolTip is string path && MediaFiles.IsMediaPath(path) ? path : null;

    /// <summary>A file of the library on its own line, centred: a picture as wide as it is (up to the text column), else its card.</summary>
    public static Paragraph MediaParagraph(MediaItem item) => new(new InlineUIContainer(new Image
    {
        Source = item.Display, ToolTip = item.Path, Stretch = Stretch.Uniform,
        Width = item.IsPicture ? FitWidth(item.Display) : item.Display.Width, // a card's size is its own, at any DPI
    })) { TextAlignment = TextAlignment.Center };

    /// <summary>Pictures in a grid with a caption under each: two columns for 2 or 4 pictures, three otherwise.</summary>
    public static Table Moodboard(IReadOnlyList<MediaItem> pictures)
    {
        var columns = pictures.Count switch { 1 => 1, 2 or 4 => 2, _ => 3 };
        var cellWidth = Math.Floor(ContentWidth / columns) - 16; // less the cell padding, with a little room
        var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 4, 0, 12) };
        for (var c = 0; c < columns; c++) table.Columns.Add(new TableColumn());
        var group = new TableRowGroup();
        foreach (var row in pictures.Chunk(columns))
        {
            var tableRow = new TableRow();
            foreach (var picture in row)
            {
                var fill = new Image { Source = picture.Display, ToolTip = picture.Path, Width = cellWidth, Stretch = Stretch.Uniform }; // every cell as wide
                var image = new Paragraph(new InlineUIContainer(fill)) { TextAlignment = TextAlignment.Center, Margin = new Thickness(0) };
                var caption = new Paragraph(new Run(Media.Caption(picture.Path))) { TextAlignment = TextAlignment.Center, FontSize = CaptionSize, Foreground = GuidanceBrush, Margin = new Thickness(0, 2, 0, 0) };
                tableRow.Cells.Add(new TableCell(image) { Padding = new Thickness(6), Blocks = { caption } });
            }
            group.Rows.Add(tableRow);
        }
        table.RowGroups.Add(group);
        return table;
    }

    /// <summary>A table whose every cell starts with a picture, as <see cref="Moodboard"/> makes them.</summary>
    private static bool IsMoodboard(Table table) =>
        table.RowGroups.SelectMany(g => g.Rows).SelectMany(r => r.Cells).ToList() is { Count: > 0 } cells
        && cells.All(c => c.Blocks.FirstBlock is Paragraph p && p.Inlines.Any(i => i is InlineUIContainer { Child: Image }));

    // ---------- Templates ----------

    /// <summary>
    /// Builds a document from a template and the form's answers (same order as sections).
    /// Unanswered sections keep their prompt as grey guidance; lines starting with "- " become bullets.
    /// </summary>
    public static FlowDocument FromTemplate(Template template, IReadOnlyList<string> answers)
    {
        var doc = Create();
        for (var i = 0; i < template.Sections.Length; i++)
        {
            var section = template.Sections[i];
            doc.Blocks.Add(Heading($"{i + 1}. {section.Heading}", 2));
            var answer = i < answers.Count ? answers[i].Trim() : "";
            if (answer.Length == 0)
                doc.Blocks.Add(new Paragraph(new Run(section.Prompt) { Foreground = GuidanceBrush, FontStyle = FontStyles.Italic }));
            else
                doc.Blocks.AddRange(AnswerBlocks(answer).ToList());
        }
        if (doc.Blocks.Count == 0) doc.Blocks.Add(new Paragraph());
        return doc;
    }

    private static IEnumerable<Block> AnswerBlocks(string answer)
    {
        List? list = null;
        foreach (var raw in answer.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length > 1 && line[0] is '-' or '*' or '•' && line[1] == ' ')
            {
                list ??= new List { MarkerStyle = TextMarkerStyle.Disc };
                list.ListItems.Add(new ListItem(new Paragraph(new Run(line[2..].Trim()))));
                continue;
            }
            if (list is not null) { yield return list; list = null; }
            if (line.Length > 0) yield return new Paragraph(new Run(line));
        }
        if (list is not null) yield return list;
    }

    // ---------- HTML ----------

    public static string ToHtml(FlowDocument doc)
    {
        var sb = new StringBuilder();
        WriteBlocks(sb, doc.Blocks);
        return sb.ToString();
    }

    private static void WriteBlocks(StringBuilder sb, IEnumerable<Block> blocks)
    {
        foreach (var b in blocks) WriteBlock(sb, b);
    }

    private static void WriteBlock(StringBuilder sb, Block block)
    {
        switch (block)
        {
            case Paragraph p:
                var level = HeadingLevel(p);
                var tag = level > 0 ? $"h{level}" : "p";
                sb.Append('<').Append(tag);
                if (p.TextAlignment is TextAlignment.Center or TextAlignment.Right or TextAlignment.Justify)
                    sb.Append(" style=\"text-align:").Append(p.TextAlignment.ToString().ToLowerInvariant()).Append('"');
                sb.Append('>');
                var start = sb.Length;
                foreach (var i in p.Inlines) WriteInline(sb, i, p);
                if (sb.Length == start) sb.Append("<br>");
                sb.Append("</").Append(tag).Append('>');
                break;
            case List l:
                var listTag = l.MarkerStyle is TextMarkerStyle.Decimal or TextMarkerStyle.LowerLatin or TextMarkerStyle.UpperLatin
                    or TextMarkerStyle.LowerRoman or TextMarkerStyle.UpperRoman ? "ol" : "ul";
                sb.Append('<').Append(listTag).Append('>');
                foreach (var li in l.ListItems)
                {
                    sb.Append("<li>");
                    WriteBlocks(sb, li.Blocks);
                    sb.Append("</li>");
                }
                sb.Append("</").Append(listTag).Append('>');
                break;
            case Table t:
                sb.Append(IsMoodboard(t) ? "<table class=\"pictures\">" : "<table>");
                foreach (var row in t.RowGroups.SelectMany(g => g.Rows))
                {
                    sb.Append("<tr>");
                    foreach (var cell in row.Cells)
                    {
                        sb.Append("<td");
                        if (cell.ColumnSpan > 1) sb.Append(" colspan=\"").Append(cell.ColumnSpan).Append('"');
                        if (cell.RowSpan > 1) sb.Append(" rowspan=\"").Append(cell.RowSpan).Append('"');
                        sb.Append('>');
                        WriteBlocks(sb, cell.Blocks);
                        sb.Append("</td>");
                    }
                    sb.Append("</tr>");
                }
                sb.Append("</table>");
                break;
            case Section s:
                WriteBlocks(sb, s.Blocks);
                break;
            case BlockUIContainer u:
                sb.Append("<p>").Append(ImageTag(u.Child)).Append("</p>");
                break;
        }
    }

    private static void WriteInline(StringBuilder sb, Inline inline, Paragraph p)
    {
        switch (inline)
        {
            case Run r when r.Text.Length > 0:
                WriteRun(sb, r, p);
                break;
            case LineBreak:
                sb.Append("<br>");
                break;
            case Hyperlink h:
                var href = h.NavigateUri is { IsAbsoluteUri: true, Scheme: "http" or "https" or "mailto" } uri ? uri.AbsoluteUri : null;
                if (href is not null) sb.Append("<a href=\"").Append(WebUtility.HtmlEncode(href)).Append("\">");
                foreach (var c in h.Inlines) WriteInline(sb, c, p);
                if (href is not null) sb.Append("</a>");
                break;
            case Span s:
                foreach (var c in s.Inlines) WriteInline(sb, c, p);
                break;
            case InlineUIContainer u:
                sb.Append(ImageTag(u.Child));
                break;
        }
    }

    private static void WriteRun(StringBuilder sb, Run r, Paragraph p)
    {
        var css = new StringBuilder();
        if (Math.Abs(r.FontSize - p.FontSize) > 0.5)
            css.Append(CultureInfo.InvariantCulture, $"font-size:{r.FontSize:0.#}px;");
        if (r.Foreground is SolidColorBrush fg && !(p.Foreground is SolidColorBrush pf && pf.Color == fg.Color))
            css.Append("color:").Append(Hex(fg.Color)).Append(';');
        if (r.Background is SolidColorBrush bg && bg.Color.A > 0)
            css.Append("background:").Append(Hex(bg.Color)).Append(';');

        var tags = new List<string>();
        if (r.FontWeight.ToOpenTypeWeight() >= 600 && p.FontWeight.ToOpenTypeWeight() < 600) tags.Add("strong");
        if (r.FontStyle != FontStyles.Normal && p.FontStyle == FontStyles.Normal) tags.Add("em");
        if (IsUnderlined(r, p)) tags.Add("u");

        foreach (var t in tags) sb.Append('<').Append(t).Append('>');
        if (css.Length > 0) sb.Append("<span style=\"").Append(css).Append("\">");
        sb.Append(WebUtility.HtmlEncode(r.Text));
        if (css.Length > 0) sb.Append("</span>");
        for (var i = tags.Count - 1; i >= 0; i--) sb.Append("</").Append(tags[i]).Append('>');
    }

    // TextDecorations is not inherited, so look at the run and the spans around it.
    private static bool IsUnderlined(TextElement e, Paragraph p)
    {
        for (DependencyObject? cur = e; cur is Inline i && cur != p; cur = i.Parent)
            if (i.TextDecorations?.Any(d => d.Location == TextDecorationLocation.Underline) == true) return true;
        return p.TextDecorations?.Any(d => d.Location == TextDecorationLocation.Underline) == true;
    }

    private static readonly string[] BrowserPictures = [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".avif", ".svg", ".ico"];

    /// <summary>
    /// A library file by its address (<see cref="MediaFiles.Url"/>): a picture links to itself at full size, a video or
    /// a sound plays, any other file downloads. A picture held inside the document (earlier versions) is inlined.
    /// </summary>
    private static string ImageTag(UIElement? child)
    {
        if (child is not Image image) return "";
        var width = (int)(double.IsNaN(image.Width) ? (image.Source as BitmapSource)?.PixelWidth ?? 0 : image.Width);
        if (MediaPath(image) is { } path)
        {
            var url = WebUtility.HtmlEncode(MediaFiles.Url(path));
            var name = WebUtility.HtmlEncode(Path.GetFileName(path));
            var link = $"<a class=\"file\" href=\"{url}\">{name}</a>";
            return MediaFiles.FolderFor(path) switch
            {
                "Pictures" when BrowserPictures.Contains(Path.GetExtension(path).ToLowerInvariant()) =>
                    $"<a href=\"{url}\" target=\"_blank\"><img src=\"{url}\" width=\"{width}\" alt=\"{name}\"></a>",
                "Videos" => $"<video controls preload=\"metadata\" src=\"{url}\" width=\"{(int)ContentWidth}\"></video><br>{link}",
                "Audio" => $"<audio controls preload=\"metadata\" src=\"{url}\"></audio><br>{link}",
                _ => link,
            };
        }
        if (image.Source is not BitmapSource bitmap) return "";
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return $"<img src=\"data:image/png;base64,{Convert.ToBase64String(ms.ToArray())}\" width=\"{width}\" alt=\"\">";
    }

    // ---------- Dark theme ----------

    /// <summary>
    /// Document colours (text, highlight, table) and how the dark theme shows them. Documents are always stored,
    /// exported and shared with their paper colours; only the editor's page swaps them.
    /// </summary>
    private static readonly (uint Paper, uint Screen)[] DarkColors =
    [
        (0x1F1F24, 0xE6E6EC), (0xC62828, 0xFF8A80), (0xD96C00, 0xFFB061), (0x1B7F3B, 0x6FD08F), // text
        (0x1F5FD6, 0x8AB4FF), (0x5B5FEF, 0x9EA1FF), (0x8B3FC6, 0xC79BF2),
        (0xFFF176, 0x5E5310), (0xC8F2C2, 0x1E4A27), (0xCFE3FF, 0x1F3A63), (0xFFD3E6, 0x5E2440), (0xE4E4EA, 0x3A3A44), // highlight
        (0xF3F3F7, 0x2A2A31), (0xC9C9D2, 0x4B4B57), // table header and lines
    ];

    private static readonly Dictionary<uint, uint> ToScreen =
        new(DarkColors.ToDictionary(c => c.Paper, c => c.Screen)) { [0x000000] = 0xE6E6EC }; // + pasted black text
    private static readonly Dictionary<uint, uint> ToPaper = DarkColors.ToDictionary(c => c.Screen, c => c.Paper);

    private static readonly DependencyProperty[] ColorProperties = new[]
    {
        TextElement.ForegroundProperty, TextElement.BackgroundProperty, Block.BorderBrushProperty, TableCell.BorderBrushProperty,
    }.Distinct().ToArray();

    /// <summary>How the dark theme shows a document colour.</summary>
    public static Color OnScreen(Color paper) =>
        paper.A == 255 && ToScreen.TryGetValue(Rgb(paper), out var c) ? FromRgb(c) : paper;

    /// <summary>Gives the document the colours of the dark theme's page.</summary>
    public static void ShowDark(FlowDocument doc) => Recolor(doc, ToScreen);

    /// <summary>Gives the document back its paper colours.</summary>
    public static void ShowLight(FlowDocument doc) => Recolor(doc, ToPaper);

    private static void Recolor(FrameworkContentElement e, Dictionary<uint, uint> map)
    {
        foreach (var p in ColorProperties)
            if (e.ReadLocalValue(p) is SolidColorBrush { Color.A: 255 } brush && map.TryGetValue(Rgb(brush.Color), out var c))
                e.SetValue(p, Frozen(FromRgb(c)));
        foreach (var child in LogicalTreeHelper.GetChildren(e).OfType<FrameworkContentElement>().ToList()) Recolor(child, map);
    }

    private static uint Rgb(Color c) => (uint)(c.R << 16 | c.G << 8 | c.B);

    private static Color FromRgb(uint c) => Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c);

    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
