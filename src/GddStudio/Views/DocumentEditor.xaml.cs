using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GddStudio.Knowledge;
using GddStudio.Models;
using GddStudio.Services;
using GddStudio.ViewModels;
using Microsoft.Win32;

namespace GddStudio.Views;

/// <summary>
/// The integrated word processor. Formatting is a view concern, so it lives here;
/// saving goes through <see cref="MainViewModel.SaveDocument"/>.
/// </summary>
public partial class DocumentEditor : UserControl
{
    private static readonly double[] FontSizesPt = [8, 9, 10, 11, 12, 14, 16, 18, 20, 24, 28, 32, 36, 48, 72];

    private static readonly (string Name, Color Color)[] TextColors =
    [
        ("Automatic", Color.FromRgb(0x1F, 0x1F, 0x24)), ("Grey", Color.FromRgb(0x8A, 0x8A, 0x96)),
        ("Red", Color.FromRgb(0xC6, 0x28, 0x28)), ("Orange", Color.FromRgb(0xD9, 0x6C, 0x00)),
        ("Green", Color.FromRgb(0x1B, 0x7F, 0x3B)), ("Blue", Color.FromRgb(0x1F, 0x5F, 0xD6)),
        ("Indigo", Color.FromRgb(0x5B, 0x5F, 0xEF)), ("Purple", Color.FromRgb(0x8B, 0x3F, 0xC6)),
    ];

    private static readonly (string Name, Color Color)[] HighlightColors =
    [
        ("None", Colors.Transparent), ("Yellow", Color.FromRgb(0xFF, 0xF1, 0x76)), ("Green", Color.FromRgb(0xC8, 0xF2, 0xC2)),
        ("Blue", Color.FromRgb(0xCF, 0xE3, 0xFF)), ("Pink", Color.FromRgb(0xFF, 0xD3, 0xE6)), ("Grey", Color.FromRgb(0xE4, 0xE4, 0xEA)),
    ];

    private readonly DispatcherTimer _wordCountTimer, _autosaveTimer;
    private GddDocument? _doc;
    private bool _loading, _dirty, _syncing;

    public DocumentEditor()
    {
        InitializeComponent();
        StageBox.ItemsSource = Catalog.Stages;
        StatusBox.ItemsSource = Catalog.Statuses.Select(st => new KeyValuePair<DocStatus, string>(st, Catalog.StatusText(st))).ToList();
        FontFamilyBox.ItemsSource = Fonts.SystemFontFamilies.OrderBy(f => f.Source).ToList();
        FontSizeBox.ItemsSource = FontSizesPt;

        CommandBindings.Add(new CommandBinding(ApplicationCommands.Save, (_, _) => Save(), (_, e) => e.CanExecute = _doc is not null));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Print, (_, _) => Print(), (_, e) => e.CanExecute = _doc is not null));
        CommandManager.AddPreviewExecutedHandler(Rtb, (_, e) =>
        {
            if (e.Command == ApplicationCommands.Paste) ClearGuidance(); // pasted text replaces the placeholder
        });

        _wordCountTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _wordCountTimer.Tick += (_, _) => { _wordCountTimer.Stop(); UpdateWordCount(); };
        // Documents save themselves shortly after the last change, like online editors.
        _autosaveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _autosaveTimer.Tick += (_, _) => { _autosaveTimer.Stop(); if (_dirty) Save(quiet: true); };
    }

    private MainViewModel Vm => (MainViewModel)DataContext;

    // ---------- Lifecycle ----------

    public void Load(GddDocument? doc)
    {
        _loading = true;
        _doc = doc;
        Meta.DataContext = doc;
        Rtb.Document = doc is null ? DocFormat.Create() : DocFormat.Load(doc.Content);
        Rtb.IsUndoEnabled = false; // clears the undo stack of the previous document
        Rtb.IsUndoEnabled = true;
        TemplateRun.Text = doc is null ? "" : Catalog.Template(doc.TemplateKey).Name;
        UpdateWordCount();
        SetDirty(false);
        // Bindings settle after this call; whatever they touch is not a user edit.
        Dispatcher.BeginInvoke(() => { _loading = false; SetDirty(false); }, DispatcherPriority.ContextIdle);
        if (doc is not null)
            Dispatcher.BeginInvoke(() =>
            {
                Rtb.Focus();
                Rtb.CaretPosition = Rtb.Document.ContentStart;
                PageScroll.ScrollToHome(); // focusing scrolls the text box, not the page top, into view
            }, DispatcherPriority.ContextIdle);
    }

    /// <summary>Saves pending changes before the document closes. False keeps it open (the save failed and the user said so).</summary>
    public bool ConfirmClose()
    {
        if (!_dirty || _doc is null || Save()) return true;
        var discard = MessageBox.Show(Window.GetWindow(this)!, $"“{_doc.Title}” could not be saved. Close it and lose the latest changes?",
            "GDD Studio", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
        if (discard) SetDirty(false);
        return discard;
    }

    /// <param name="quiet">Autosave: a failure shows in the status bar instead of a message box, and is retried at the next change.</param>
    private bool Save(bool quiet = false)
    {
        if (_doc is null) return false;
        if (string.IsNullOrWhiteSpace(_doc.Title)) _doc.Title = "Untitled document";
        try
        {
            DocFormat.Fill(_doc, Rtb.Document);
            Vm.SaveDocument(_doc);
            SetDirty(false);
            return true;
        }
        catch (Exception ex)
        {
            if (quiet) SavedText.Text = $"Not saved: {ex.Message}";
            else
                MessageBox.Show(Window.GetWindow(this)!, $"The document could not be saved:\n\n{ex.Message}", "GDD Studio",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        if (ConfirmClose()) Vm.CloseEditor();
    }

    private void SetDirty(bool dirty)
    {
        _dirty = dirty;
        _autosaveTimer.Stop();
        if (dirty) _autosaveTimer.Start();
        SavedText.Text = _doc is null ? "" : dirty ? "Editing…" : $"All changes saved · {_doc.Updated}";
    }

    private void OnMetaChanged(object sender, RoutedEventArgs e)
    {
        if (!_loading && _doc is not null) SetDirty(true);
    }

    /// <summary>Approving a document that still shows template guidance asks first.</summary>
    private void OnStatusChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _doc is null) return;
        var todo = DocFormat.GuidanceRuns(Rtb.Document).Count();
        if (todo > 0 && e.AddedItems is [KeyValuePair<DocStatus, string> { Key: DocStatus.Approved }]
            && e.RemovedItems is [KeyValuePair<DocStatus, string> previous])
        {
            var sections = todo == 1 ? "1 section still shows" : $"{todo} sections still show";
            var approve = MessageBox.Show(Window.GetWindow(this)!,
                $"{sections} the template guidance instead of an answer. Approve “{_doc.Title}” anyway?",
                "Approve document", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
            if (!approve)
            {
                Dispatcher.BeginInvoke(() => StatusBox.SelectedValue = previous.Key);
                return;
            }
        }
        SetDirty(true);
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        SetDirty(true);
        _wordCountTimer.Stop();
        _wordCountTimer.Start();
    }

    private void UpdateWordCount()
    {
        var text = new TextRange(Rtb.Document.ContentStart, Rtb.Document.ContentEnd).Text;
        var words = Regex.Matches(text, @"\S+").Count;
        WordCountRun.Text = words == 1 ? "1 word" : $"{words:N0} words";
        var todo = DocFormat.GuidanceRuns(Rtb.Document).Count();
        TodoText.Text = todo == 0 ? "Every section is written" : todo == 1 ? "1 section to write" : $"{todo} sections to write";
        NextButton.Visibility = todo == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    // ---------- Guidance (template placeholders) ----------

    /// <summary>The template guidance the selection lies in, if any.</summary>
    private Run? GuidanceAtSelection()
    {
        var sel = Rtb.Selection;
        return sel.Start.Paragraph?.Inlines.OfType<Run>().FirstOrDefault(r => DocFormat.IsGuidance(r)
            && r.ElementStart.CompareTo(sel.Start) <= 0 && r.ElementEnd.CompareTo(sel.End) >= 0);
    }

    /// <summary>
    /// Replaces the guidance under the selection with plain body text, so what the user types is never grey italic.
    /// False when the selection is not in guidance.
    /// </summary>
    private bool ClearGuidance(string replacement = "")
    {
        if (GuidanceAtSelection() is not { Parent: Paragraph paragraph } guidance) return false;
        var text = new Run(replacement);
        Rtb.BeginChange();
        paragraph.Inlines.InsertAfter(guidance, text);
        paragraph.Inlines.Remove(guidance);
        Rtb.EndChange();
        Rtb.CaretPosition = text.ContentEnd;
        return true;
    }

    private void OnRtbTextInput(object sender, TextCompositionEventArgs e)
    {
        if (e.Text.Length > 0 && !char.IsControl(e.Text[0]) && ClearGuidance(e.Text)) e.Handled = true;
    }

    private void OnRtbKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Back or Key.Delete when ClearGuidance():
                e.Handled = true;
                break;
            case Key.Enter:
                ClearGuidance(); // then Enter starts a new paragraph as usual
                break;
            case Key.F11:
                GoToNextGuidance();
                e.Handled = true;
                break;
        }
    }

    /// <summary>A click in guidance selects all of it, like a placeholder in a word processor.</summary>
    private void OnRtbMouseUp(object sender, MouseButtonEventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        if (Rtb.Selection.IsEmpty && GuidanceAtSelection() is { } guidance) Rtb.Selection.Select(guidance.ContentStart, guidance.ContentEnd);
    }, DispatcherPriority.Input);

    private void OnNextGuidance(object sender, RoutedEventArgs e) => GoToNextGuidance();

    /// <summary>Selects the next section still showing guidance (after the selection, wrapping around) and scrolls to it.</summary>
    private void GoToNextGuidance()
    {
        var all = DocFormat.GuidanceRuns(Rtb.Document).ToList();
        if (all.Count == 0) return;
        var next = all.FirstOrDefault(r => r.ElementStart.CompareTo(Rtb.Selection.End) >= 0) ?? all[0];
        Rtb.Focus();
        Rtb.Selection.Select(next.ContentStart, next.ContentEnd);
        var at = next.ContentStart.GetCharacterRect(LogicalDirection.Forward);
        Rtb.BringIntoView(new Rect(at.X, Math.Max(0, at.Y - 120), 1, at.Height + 240)); // with its heading and some context
    }

    // ---------- Formatting ----------

    private void OnSelectionChanged(object sender, RoutedEventArgs e)
    {
        _syncing = true;
        var sel = Rtb.Selection;
        BoldButton.IsChecked = sel.GetPropertyValue(TextElement.FontWeightProperty) is FontWeight w && w.ToOpenTypeWeight() >= 600;
        ItalicButton.IsChecked = sel.GetPropertyValue(TextElement.FontStyleProperty) is FontStyle s && s != FontStyles.Normal;
        UnderlineButton.IsChecked = sel.GetPropertyValue(Inline.TextDecorationsProperty) is TextDecorationCollection d && d.Count > 0;
        FontFamilyBox.SelectedItem = sel.GetPropertyValue(TextElement.FontFamilyProperty) as FontFamily;
        FontSizeBox.SelectedItem = sel.GetPropertyValue(TextElement.FontSizeProperty) is double px
            ? FontSizesPt.Cast<double?>().FirstOrDefault(pt => Math.Abs(pt!.Value - px * 72 / 96) < 0.3)
            : null;
        _syncing = false;
    }

    private void OnFontFamily(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || FontFamilyBox.SelectedItem is not FontFamily family) return;
        Rtb.Selection.ApplyPropertyValue(TextElement.FontFamilyProperty, family);
        Rtb.Focus();
    }

    private void OnFontSize(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || FontSizeBox.SelectedItem is not double pt) return;
        Rtb.Selection.ApplyPropertyValue(TextElement.FontSizeProperty, pt * 96 / 72);
        Rtb.Focus();
    }

    private void OnHeading(object sender, RoutedEventArgs e)
    {
        var level = int.Parse((string)((FrameworkElement)sender).Tag);
        var sel = Rtb.Selection;
        Rtb.BeginChange();
        foreach (var p in DocFormat.Paragraphs(Rtb.Document.Blocks).ToList())
            if (p.ContentEnd.CompareTo(sel.Start) >= 0 && p.ContentStart.CompareTo(sel.End) <= 0)
                DocFormat.ApplyHeading(p, level);
        Rtb.EndChange();
        Rtb.Focus();
    }

    private void OnTextColor(object sender, RoutedEventArgs e) =>
        ShowPalette((FrameworkElement)sender, TextElement.ForegroundProperty, TextColors);

    private void OnHighlight(object sender, RoutedEventArgs e) =>
        ShowPalette((FrameworkElement)sender, TextElement.BackgroundProperty, HighlightColors);

    private void ShowPalette(FrameworkElement anchor, DependencyProperty property, (string Name, Color Color)[] colors)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        foreach (var (name, color) in colors)
        {
            var item = new MenuItem
            {
                Header = name,
                Icon = new Border { Width = 14, Height = 14, Background = new SolidColorBrush(color), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) },
            };
            item.Click += (_, _) =>
            {
                Rtb.Selection.ApplyPropertyValue(property, new SolidColorBrush(color));
                Rtb.Focus();
            };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    // ---------- Insert ----------

    private void OnTableMenu(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = TableButton, Placement = PlacementMode.Bottom };
        foreach (var (rows, cols) in new[] { (2, 2), (3, 3), (4, 3), (5, 4), (6, 5) })
        {
            var item = new MenuItem { Header = $"{cols} columns × {rows} rows" };
            item.Click += (_, _) => InsertBlock(NewTable(rows, cols));
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private static Table NewTable(int rows, int cols)
    {
        var line = new SolidColorBrush(Color.FromRgb(0xC9, 0xC9, 0xD2));
        var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 4, 0, 12) };
        for (var c = 0; c < cols; c++) table.Columns.Add(new TableColumn());
        var group = new TableRowGroup();
        for (var r = 0; r < rows; r++)
        {
            var row = new TableRow();
            if (r == 0) { row.FontWeight = FontWeights.SemiBold; row.Background = new SolidColorBrush(Color.FromRgb(0xF3, 0xF3, 0xF7)); }
            for (var c = 0; c < cols; c++)
                row.Cells.Add(new TableCell(new Paragraph { Margin = new Thickness(0) })
                {
                    BorderBrush = line, BorderThickness = new Thickness(0.5), Padding = new Thickness(7, 4, 7, 4),
                });
            group.Rows.Add(row);
        }
        table.RowGroups.Add(group);
        return table;
    }

    private void OnInsertImage(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Insert picture",
            Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|All files|*.*",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad; // don't keep the file locked
            bitmap.UriSource = new Uri(dialog.FileName);
            bitmap.EndInit();
            bitmap.Freeze();
            var image = new Image { Source = bitmap, Width = Math.Min(bitmap.PixelWidth, 640), Stretch = Stretch.Uniform };
            InsertBlock(new Paragraph(new InlineUIContainer(image)));
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this)!, $"This picture could not be opened:\n\n{ex.Message}", "GDD Studio",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Inserts a block after the caret's paragraph, keeping an empty paragraph after it to type into.</summary>
    private void InsertBlock(Block block)
    {
        Rtb.BeginChange();
        if (Rtb.CaretPosition.Paragraph is { } p) p.SiblingBlocks.InsertAfter(p, block);
        else Rtb.Document.Blocks.Add(block);
        if (block.NextBlock is null) block.SiblingBlocks.InsertAfter(block, new Paragraph());
        Rtb.EndChange();
        Rtb.Focus();
    }

    // ---------- Export ----------

    private void OnExportMenu(object sender, RoutedEventArgs e)
    {
        ExportButton.ContextMenu.PlacementTarget = ExportButton;
        ExportButton.ContextMenu.Placement = PlacementMode.Bottom;
        ExportButton.ContextMenu.IsOpen = true;
    }

    /// <summary>A copy of the document with its title on top, for files and print.</summary>
    private FlowDocument ExportCopy()
    {
        var copy = DocFormat.Load(DocFormat.Save(Rtb.Document));
        var d = _doc!;
        var title = DocFormat.Heading(d.Title, 1);
        var meta = string.Join(" · ", new[] { d.ProjectName, d.TypeName, d.StageName, d.StatusText, d.Author, DateTime.Now.ToString("yyyy-MM-dd") }
            .Where(s => s.Length > 0));
        var metaLine = new Paragraph(new Run(meta)) { Foreground = DocFormat.GuidanceBrush, Margin = new Thickness(0, 0, 0, 18) };
        if (copy.Blocks.FirstBlock is { } first) copy.Blocks.InsertBefore(first, title);
        else copy.Blocks.Add(title);
        copy.Blocks.InsertAfter(title, metaLine);
        return copy;
    }

    private void OnExportRtf(object sender, RoutedEventArgs e)
    {
        if (AskExportPath("Rich Text Format, opens in Word (*.rtf)|*.rtf", ".rtf") is not { } path) return;
        Export(() =>
        {
            var copy = ExportCopy();
            using var file = File.Create(path);
            new TextRange(copy.ContentStart, copy.ContentEnd).Save(file, DataFormats.Rtf);
        });
    }

    private void OnExportHtml(object sender, RoutedEventArgs e)
    {
        if (AskExportPath("Web page (*.html)|*.html", ".html") is not { } path) return;
        Export(() =>
        {
            var snapshot = new GddDocument
            {
                Title = _doc!.Title, ProjectName = _doc.ProjectName, TemplateKey = _doc.TemplateKey, StageKey = _doc.StageKey,
                Status = _doc.Status, Author = _doc.Author, UpdatedUtc = DateTime.UtcNow, Html = DocFormat.ToHtml(Rtb.Document),
            };
            File.WriteAllText(path, WebPages.Document(snapshot, standalone: true));
        });
    }

    private void Print()
    {
        var dialog = new PrintDialog();
        if (dialog.ShowDialog() != true) return;
        var copy = ExportCopy();
        copy.PageWidth = dialog.PrintableAreaWidth;
        copy.PageHeight = dialog.PrintableAreaHeight;
        copy.PagePadding = new Thickness(72);
        copy.ColumnWidth = double.PositiveInfinity;
        dialog.PrintDocument(((IDocumentPaginatorSource)copy).DocumentPaginator, _doc!.Title);
    }

    private string? AskExportPath(string filter, string extension)
    {
        var name = string.Concat(_doc!.Title.Split(Path.GetInvalidFileNameChars())).Trim();
        var dialog = new SaveFileDialog
        {
            Title = "Export document", Filter = filter, DefaultExt = extension, AddExtension = true,
            FileName = name.Length > 0 ? name : "Document",
        };
        return dialog.ShowDialog(Window.GetWindow(this)) == true ? dialog.FileName : null;
    }

    private void Export(Action write)
    {
        try { write(); }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this)!, $"The export failed:\n\n{ex.Message}", "GDD Studio",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
