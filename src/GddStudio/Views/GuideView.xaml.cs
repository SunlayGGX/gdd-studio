using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using GddStudio.Knowledge;

namespace GddStudio.Views;

/// <summary>The beginner's guide (<see cref="Guide"/>): chapters on the left, the chapter on the right.</summary>
public partial class GuideView : UserControl
{
    public GuideView()
    {
        InitializeComponent();
        ChapterList.SelectedIndex = 0;
    }

    /// <summary>The guide in its own window, for dialogs that can't leave their page.</summary>
    public static void ShowWindow(Window owner)
    {
        var window = new Window
        {
            Title = "GDD Studio guide", Content = new GuideView(), Owner = owner, Width = 1120, Height = 780,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        window.SetResourceReference(BackgroundProperty, "AppBackgroundBrush");
        window.Show();
    }

    private void OnChapter(object sender, SelectionChangedEventArgs e)
    {
        if (ChapterList.SelectedItem is GuideChapter chapter) Reader.Document = Render(chapter);
    }

    /// <summary>A chapter as a document in the theme's colours.</summary>
    public static FlowDocument Render(GuideChapter chapter)
    {
        var doc = new FlowDocument
        {
            FontFamily = new FontFamily("Segoe UI"), FontSize = 14.5, LineHeight = 22, PagePadding = new Thickness(32, 26, 32, 32),
            MaxPageWidth = 820, TextAlignment = TextAlignment.Left,
        };
        doc.SetResourceReference(TextElement.ForegroundProperty, "InkBrush");
        doc.Blocks.Add(new Paragraph(new Run(chapter.Title)) { FontSize = 26, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        doc.Blocks.Add(Muted(new Paragraph(new Run(chapter.Summary)) { Margin = new Thickness(0, 0, 0, 18) }));
        foreach (var block in chapter.Blocks) doc.Blocks.Add(Render(block));
        return doc;
    }

    private static Block Render(GuideBlock block) => block.Kind switch
    {
        GuideKind.Heading => new Paragraph(new Run(block.Text[0])) { FontSize = 19, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 20, 0, 6) },
        GuideKind.Bullets => List(block.Text, TextMarkerStyle.Disc),
        GuideKind.Steps => List(block.Text, TextMarkerStyle.Decimal),
        GuideKind.Term => new Paragraph
        {
            Margin = new Thickness(0, 0, 0, 12),
            Inlines = { new Bold(new Run(block.Text[0])), new LineBreak(), new Run(char.ToUpperInvariant(block.Text[1][0]) + block.Text[1][1..]) },
        },
        GuideKind.Example => Example(block.Text[0]),
        _ => new Paragraph(new Run(block.Text[0])) { Margin = new Thickness(0, 0, 0, 12) },
    };

    private static List List(IEnumerable<string> items, TextMarkerStyle marker)
    {
        var list = new List { MarkerStyle = marker, Margin = new Thickness(0, 0, 0, 12), Padding = new Thickness(24, 0, 0, 0) };
        foreach (var item in items) list.ListItems.Add(new ListItem(new Paragraph(new Run(item)) { Margin = new Thickness(0, 0, 0, 4) }));
        return list;
    }

    /// <summary>An example answer: italic, set off by a bar, one line per line of the example.</summary>
    private static Paragraph Example(string text)
    {
        var p = new Paragraph { FontStyle = FontStyles.Italic, Margin = new Thickness(0, 0, 0, 16), Padding = new Thickness(12, 2, 0, 2), BorderThickness = new Thickness(3, 0, 0, 0) };
        p.SetResourceReference(Block.BorderBrushProperty, "AccentBrush");
        Muted(p);
        p.Inlines.Add(new Run("Example: ") { FontStyle = FontStyles.Normal, FontWeight = FontWeights.SemiBold });
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0) p.Inlines.Add(new LineBreak());
            p.Inlines.Add(new Run(lines[i]));
        }
        return p;
    }

    private static Paragraph Muted(Paragraph p)
    {
        p.SetResourceReference(TextElement.ForegroundProperty, "MutedBrush");
        return p;
    }
}
