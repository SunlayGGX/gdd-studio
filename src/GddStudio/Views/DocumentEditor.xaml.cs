using System.Diagnostics;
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
using GddStudio.Helpers;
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

        CommandBindings.Add(new CommandBinding(ApplicationCommands.Save, (_, _) => Save(), (_, e) => e.CanExecute = _doc is not null && !Rtb.IsReadOnly));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Print, (_, _) => Print(), (_, e) => e.CanExecute = _doc is not null));
        CommandManager.AddPreviewExecutedHandler(Rtb, (_, e) =>
        {
            if (e.Command != ApplicationCommands.Paste || Rtb.IsReadOnly) return;
            if (StoreFiles(() => Media.FromData(Clipboard.GetDataObject(), Vm.ActiveLibrary, _doc!.ProjectName)) is { Count: > 0 } items)
            {
                InsertMedia(items, moodboard: false);
                e.Handled = true;
                return;
            }
            ClearGuidance(); // pasted text replaces the placeholder
            Dispatcher.BeginInvoke(() => AdoptPictures(null), DispatcherPriority.Background); // pictures inside pasted rich text
        });

        _wordCountTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _wordCountTimer.Tick += (_, _) => { _wordCountTimer.Stop(); UpdateWordCount(); };
        // Documents save themselves shortly after the last change, like online editors.
        _autosaveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _autosaveTimer.Tick += (_, _) => { _autosaveTimer.Stop(); if (_dirty) Save(quiet: true); };
        Theme.Changed += OnThemeChanged; // the editor lives as long as the window
        PageScroll.SizeChanged += (_, _) => FitPage();
    }

    /// <summary>The page shows the document in the theme's colours; it is still stored with its paper colours.</summary>
    private void OnThemeChanged()
    {
        var wasLoading = _loading;
        _loading = true; // a recolouring is not an edit
        Rtb.BeginChange();
        if (Theme.IsDark) DocFormat.ShowDark(Rtb.Document); else DocFormat.ShowLight(Rtb.Document);
        Rtb.EndChange();
        Rtb.IsUndoEnabled = false; // undo would bring the other theme's colours back
        Rtb.IsUndoEnabled = true;
        _loading = wasLoading;
    }

    /// <summary>A copy of the document with its paper colours, as it is stored, exported and printed.</summary>
    private FlowDocument PaperCopy()
    {
        var copy = DocFormat.Load(DocFormat.Save(Rtb.Document));
        if (Theme.IsDark) DocFormat.ShowLight(copy);
        return copy;
    }

    private MainViewModel Vm => (MainViewModel)DataContext;

    /// <summary>A narrow window (or the writing help beside the page) takes the page's side margins, never its text column.</summary>
    private void FitPage()
    {
        var side = Math.Clamp((PageScroll.ActualWidth - DocFormat.ContentWidth - 40) / 2, 24, 88);
        Page.Width = DocFormat.ContentWidth + 2 * side;
        Page.Padding = new Thickness(side, 72, side, 72);
    }

    // ---------- Lifecycle ----------

    public void Load(GddDocument? doc)
    {
        _loading = true;
        var reload = doc is not null && doc.Id == _doc?.Id; // the same document, changed by a teammate: keep the reader's place
        var offset = PageScroll.VerticalOffset;
        _doc = doc;
        Meta.DataContext = doc;
        var flow = doc is null ? DocFormat.Create() : DocFormat.Load(doc.Content);
        if (Theme.IsDark) DocFormat.ShowDark(flow);
        Media.Show(flow, Vm.ActiveLibrary);
        Rtb.Document = flow;
        Rtb.IsUndoEnabled = false; // clears the undo stack of the previous document
        Rtb.IsUndoEnabled = true;
        TemplateRun.Text = doc is null ? "" : Catalog.Template(doc.TemplateKey).Name;
        UpdateWordCount();
        UpdateHelp();
        SetDirty(false);
        ApplyLock();
        // Bindings settle after this call; whatever they touch is not a user edit.
        Dispatcher.BeginInvoke(() =>
        {
            _loading = false;
            SetDirty(false);
            AdoptPictures(_doc?.Content); // earlier versions kept pictures inside documents: they move to the library folder
        }, DispatcherPriority.ContextIdle);
        if (reload)
            Dispatcher.BeginInvoke(() => PageScroll.ScrollToVerticalOffset(offset), DispatcherPriority.ContextIdle);
        else if (doc is not null)
            Dispatcher.BeginInvoke(() =>
            {
                Rtb.Focus();
                Rtb.CaretPosition = Rtb.Document.ContentStart;
                PageScroll.ScrollToHome(); // focusing scrolls the text box, not the page top, into view
            }, DispatcherPriority.ContextIdle);
    }

    /// <summary>Moves the pictures the document holds inside itself to the library folder (see <see cref="Media.Adopt"/>).</summary>
    /// <param name="content">The stored document they come from, to keep their bytes as stored; null for pasted ones.</param>
    private void AdoptPictures(byte[]? content)
    {
        if (_doc is null || Rtb.IsReadOnly) return;
        try
        {
            using (new WaitCursor())
                if (Media.Adopt(Rtb.Document, Vm.ActiveLibrary, _doc.ProjectName, _doc.Title, content)) SetDirty(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { } // tried again next time
    }

    /// <summary>Read-only while someone else edits the document (see <see cref="MainViewModel.EditingLockedBy"/>).</summary>
    public void ApplyLock()
    {
        var readOnly = Vm.EditingLockedBy is not null;
        if (readOnly && _dirty && _doc is not null && _doc.Id == Vm.EditingDocument?.Id)
        {
            // This computer was cut off long enough for its lock to lapse, and someone else took the document.
            Rtb.SelectAll();
            Rtb.Copy();
            SetDirty(false);
            MessageBox.Show(Window.GetWindow(this)!,
                $"{Vm.EditingLockedBy} started editing “{_doc.Title}” while this computer could not reach the library, so your latest changes could not be saved.\n\n" +
                "They are on the clipboard: paste them somewhere safe.", "GDD Studio", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        Rtb.IsReadOnly = readOnly;
        TitleBox.IsReadOnly = readOnly;
        AuthorBox.IsReadOnly = readOnly;
        StageBox.IsEnabled = StatusBox.IsEnabled = FormatBar.IsEnabled = !readOnly;
        CommandManager.InvalidateRequerySuggested();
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

    /// <param name="quiet">Autosave: a failure shows in the status bar instead of a message box, and is retried every few seconds.</param>
    private bool Save(bool quiet = false)
    {
        if (_doc is null || Rtb.IsReadOnly) return false;
        if (string.IsNullOrWhiteSpace(_doc.Title)) _doc.Title = "Untitled document";
        try
        {
            DocFormat.Fill(_doc, Theme.IsDark ? PaperCopy() : Rtb.Document);
            Vm.SaveDocument(_doc);
            SetDirty(false);
            return true;
        }
        catch (Exception ex)
        {
            if (quiet)
            {
                SavedText.Text = $"Not saved: {ex.Message}";
                if (ex is DocumentLockedException) return false;
                _autosaveTimer.Interval = TimeSpan.FromSeconds(5); // the library may be back by then
                _autosaveTimer.Start();
            }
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
        _autosaveTimer.Interval = TimeSpan.FromSeconds(1.5);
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
        if (Rtb.IsReadOnly) return false;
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
        UpdateHelp();
    }

    // ---------- Writing help ----------

    private void OnHelpVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => UpdateHelp();

    private void OnHideHelp(object sender, RoutedEventArgs e) => Vm.ShowWritingHelp = false;

    /// <summary>Shows the example and the tip of the template section the caret is in.</summary>
    private void UpdateHelp()
    {
        if (_doc is null || !HelpPanel.IsVisible) return;
        var template = Catalog.Template(_doc.TemplateKey);
        var section = SectionAtCaret(template);
        HelpHeading.Text = section?.Heading ?? template.Name;
        HelpPrompt.Text = section?.Prompt
            ?? (template.Sections.Length > 0 ? "Click in a section to see an example and a tip for it." : template.Purpose);
        HelpSection.Visibility = section is null ? Visibility.Collapsed : Visibility.Visible;
        HelpExample.Text = section?.Example ?? "";
        HelpTip.Text = section?.Tip ?? "";
        HelpAdvice.Text = template.Advice;
    }

    /// <summary>The nearest heading at or before the caret that names a section of the template.</summary>
    private Knowledge.Section? SectionAtCaret(Template template)
    {
        if (template.Sections.Length == 0) return null;
        DependencyObject? at = Rtb.CaretPosition.Parent;
        while (at is TextElement { Parent: var parent and not FlowDocument }) at = parent; // the top-level block
        for (var block = at as Block; block is not null; block = block.PreviousBlock)
            if (block is Paragraph p && DocFormat.HeadingLevel(p) > 0
                && Catalog.SectionFor(template, new TextRange(p.ContentStart, p.ContentEnd).Text) is { } section)
                return section;
        return null;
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
        foreach (var (name, paper) in colors)
        {
            var color = Theme.IsDark ? DocFormat.OnScreen(paper) : paper; // saved back as the paper colour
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

    private void OnInsertImage(object sender, RoutedEventArgs e) => PickFiles("Insert pictures", Media.PictureFilter, moodboard: false);

    private void OnInsertMoodboard(object sender, RoutedEventArgs e) => PickFiles("Insert a moodboard: choose its pictures", Media.PictureFilter, moodboard: true);

    private void OnAttachFiles(object sender, RoutedEventArgs e) =>
        PickFiles("Attach files: videos, sounds, 3D models, PDFs…", "All files|*.*", moodboard: false);

    private void PickFiles(string title, string filter, bool moodboard)
    {
        var dialog = new OpenFileDialog { Title = title, Filter = filter, Multiselect = true };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        if (StoreFiles(() => dialog.FileNames.Select(f => Media.AddFile(Vm.ActiveLibrary, _doc!.ProjectName, f)).ToList()) is { Count: > 0 } items)
            InsertMedia(items, moodboard);
    }

    /// <summary>Stores files in the library folder with a wait cursor; a file that can't be stored is reported, and nothing is inserted.</summary>
    private List<MediaItem>? StoreFiles(Func<List<MediaItem>> store)
    {
        try
        {
            using (new WaitCursor()) return store();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException
                                   or System.Runtime.InteropServices.COMException)
        {
            MessageBox.Show(Window.GetWindow(this)!, $"A file could not be added to the library:\n\n{ex.Message}", "GDD Studio",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
    }

    /// <summary>
    /// Files each on their own line, or the pictures together in a moodboard, after the caret's paragraph, or in its
    /// place when it is empty. The caret goes after them.
    /// </summary>
    private void InsertMedia(IReadOnlyList<MediaItem> items, bool moodboard)
    {
        ClearGuidance();
        var at = Rtb.CaretPosition.Paragraph;
        var pictures = items.Where(i => i.IsPicture).ToList();
        List<Block> blocks = moodboard && pictures.Count > 0
            ? [DocFormat.Moodboard(pictures), .. items.Where(i => !i.IsPicture).Select(DocFormat.MediaParagraph)]
            : [.. items.Select(DocFormat.MediaParagraph)];
        Rtb.BeginChange();
        foreach (var block in Enumerable.Reverse(blocks)) InsertBlock(block); // each goes right after the caret's paragraph
        if (at is { NextBlock: not null } && at.Inlines.All(i => i is Run { Text.Length: 0 })) at.SiblingBlocks.Remove(at);
        // The caret goes on an empty line under the files, ready to type: not into the next heading, nor onto a
        // picture there, which has no caret position (the next insert would then land at the end of the document).
        if (blocks[^1].NextBlock is not Paragraph next || !next.Inlines.All(i => i is Run { Text.Length: 0 }))
            blocks[^1].SiblingBlocks.InsertAfter(blocks[^1], new Paragraph());
        Rtb.EndChange();
        Rtb.CaretPosition = blocks[^1].NextBlock!.ContentStart;
    }

    private sealed class WaitCursor : IDisposable
    {
        private readonly Cursor? _previous = Mouse.OverrideCursor;
        public WaitCursor() => Mouse.OverrideCursor = Cursors.Wait;
        public void Dispose() => Mouse.OverrideCursor = _previous;
    }

    // ---------- Files on the page: drop, menu, full size ----------

    private void OnPageDragOver(object sender, DragEventArgs e)
    {
        if (Rtb.IsReadOnly || !Media.HasFiles(e.Data)) return;
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    /// <summary>Dropped files go where they are dropped; several pictures together make a moodboard.</summary>
    private void OnPageDrop(object sender, DragEventArgs e)
    {
        if (Rtb.IsReadOnly || !Media.HasFiles(e.Data)) return;
        e.Handled = true;
        var point = e.GetPosition(Rtb);
        Rtb.CaretPosition = Rtb.GetPositionFromPoint(point, snapToText: true) // on the margins: the start or the end
            ?? (point.Y < 0 ? Rtb.Document.ContentStart : Rtb.Document.ContentEnd);
        if (StoreFiles(() => Media.FromData(e.Data, Vm.ActiveLibrary, _doc!.ProjectName)) is { Count: > 0 } items)
            InsertMedia(items, moodboard: items.Count(i => i.IsPicture) > 1);
    }

    /// <summary>Double-click: a picture at full size, any other file in its app.</summary>
    private void OnRtbMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && MediaAt(e) is { } image && DocFormat.MediaPath(image) is { } path)
        {
            e.Handled = true;
            if (Media.IsPicture(path)) ShowFullSize(path);
            else OpenFile(path);
        }
    }

    /// <summary>
    /// The picture or file card under the mouse. Not the event's source: once a click selects a picture, the next clicks
    /// land on the selection's highlight drawn over it.
    /// </summary>
    private Image? MediaAt(MouseEventArgs e)
    {
        var point = e.GetPosition(Rtb);
        return DocFormat.Images(Rtb.Document).FirstOrDefault(i => i.IsVisible && Rtb.IsAncestorOf(i)
            && i.TransformToAncestor(Rtb).TransformBounds(new Rect(i.RenderSize)).Contains(point));
    }

    /// <summary>Right-click on a picture or a file: its size, opening it, a copy of it, where it is, and removing it.</summary>
    private void OnRtbRightMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (MediaAt(e) is not { } image) return;
        e.Handled = true; // instead of the text menu
        var path = DocFormat.MediaPath(image);
        var picture = path is null || Media.IsPicture(path);
        var editable = !Rtb.IsReadOnly;
        var inGrid = image.Parent is InlineUIContainer { Parent: Paragraph { Parent: TableCell } };
        var menu = new ContextMenu { PlacementTarget = image };
        if (editable && picture && !inGrid)
        {
            foreach (var (name, share) in new[] { ("Small", 0.25), ("Medium", 0.5), ("Large", 0.75), ("Page width", 1.0) })
            {
                var width = Math.Round(DocFormat.ContentWidth * share);
                var item = new MenuItem { Header = name, IsCheckable = true, IsChecked = Math.Abs(image.Width - width) < 1 };
                item.Click += (_, _) =>
                {
                    image.Width = width;
                    image.ClearValue(HeightProperty); // keeps the picture's proportions
                    SetDirty(true);
                };
                menu.Items.Add(item);
            }
            menu.Items.Add(new Separator());
        }
        if (path is not null)
        {
            if (picture) menu.Items.Add(Item("View full size", () => ShowFullSize(path)));
            menu.Items.Add(Item(picture ? "Open in another app" : "Open", () => OpenFile(path)));
            if (picture) menu.Items.Add(Item("Copy picture", () => Run(() => Clipboard.SetImage(Media.FullQuality(Vm.ActiveLibrary, path)))));
            menu.Items.Add(Item("Save a copy as…", () => SaveCopy(path)));
            if (Vm.ActiveLibrary.MediaFile(path) is { } file)
                menu.Items.Add(Item("Show in folder", () => Process.Start("explorer.exe", $"/select,\"{file}\"")));
        }
        if (editable && image.Parent is InlineUIContainer or BlockUIContainer) // in a line of text, or on its own (pasted by 1.1)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(Item(picture ? "Delete picture" : "Remove from the document", () =>
            {
                Rtb.BeginChange();
                if (image.Parent is Inline inline) inline.SiblingInlines?.Remove(inline);
                else if (image.Parent is Block block) block.SiblingBlocks?.Remove(block);
                Rtb.EndChange();
                SetDirty(true);
            }));
        }
        if (menu.Items.Count > 0) menu.IsOpen = true;
    }

    private static MenuItem Item(string header, Action click)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => click();
        return item;
    }

    private void OpenFile(string path) => Run(() => Media.Open(Vm.ActiveLibrary, path));

    /// <summary>The file itself, copied as it is.</summary>
    private void SaveCopy(string path)
    {
        var extension = Path.GetExtension(path);
        var dialog = new SaveFileDialog
        {
            Title = "Save a copy", FileName = Path.GetFileName(path), DefaultExt = extension, AddExtension = true,
            Filter = $"{MediaFiles.KindOf(path)} (*{extension})|*{extension}|All files|*.*",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        Run(() =>
        {
            using var data = Vm.ActiveLibrary.OpenMedia(path);
            using var copy = File.Create(dialog.FileName);
            data.CopyTo(copy);
        });
    }

    /// <summary>Does something with a library file, with a wait cursor; a missing or unreachable file is reported.</summary>
    private void Run(Action action)
    {
        try
        {
            using (new WaitCursor()) action();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException
                                   or System.ComponentModel.Win32Exception or System.Runtime.InteropServices.COMException)
        {
            MessageBox.Show(Window.GetWindow(this)!, ex is FileNotFoundException
                    ? "This file is no longer in the library folder."
                    : $"This file could not be opened:\n\n{ex.Message}", "GDD Studio", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>The picture at its full size on a dark background, as large as the screen allows. A click or Escape closes it.</summary>
    private void ShowFullSize(string path)
    {
        BitmapSource? bitmap = null;
        Run(() => bitmap = Media.FullQuality(Vm.ActiveLibrary, path));
        if (bitmap is null) return;
        var window = new Window
        {
            Title = Path.GetFileName(path), Owner = Window.GetWindow(this), WindowState = WindowState.Maximized, ShowInTaskbar = false,
            Background = new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x18)),
            Content = new Image { Source = bitmap, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(24) },
        };
        window.MouseLeftButtonDown += (_, _) => window.Close(); // not on button up: a double-click's last release lands here
        window.KeyDown += (_, k) => { if (k.Key == Key.Escape) window.Close(); };
        window.ShowDialog();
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
        var copy = PaperCopy();
        Media.Show(copy, Vm.ActiveLibrary);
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
                Status = _doc.Status, Author = _doc.Author, UpdatedUtc = DateTime.UtcNow, Html = DocFormat.ToHtml(PaperCopy()),
            };
            // The page's pictures and files, copied as they are into a folder beside it, as browsers save a page.
            var folder = Path.GetFileNameWithoutExtension(path) + " files";
            var copied = new Dictionary<string, string>();
            snapshot.Html = MediaFiles.ReplaceUrls(snapshot.Html, media =>
            {
                if (copied.TryGetValue(media, out var url)) return url;
                var name = Path.GetFileName(media);
                for (var n = 2; copied.ContainsValue($"{Uri.EscapeDataString(folder)}/{Uri.EscapeDataString(name)}"); n++)
                    name = $"{Path.GetFileNameWithoutExtension(media)} ({n}){Path.GetExtension(media)}";
                try
                {
                    using var data = Vm.ActiveLibrary.OpenMedia(media);
                    var target = Path.Combine(Path.GetDirectoryName(path)!, folder, name);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    using var file = File.Create(target);
                    data.CopyTo(file);
                }
                catch (FileNotFoundException) { } // missing from the library: the page shows it missing too
                return copied[media] = $"{Uri.EscapeDataString(folder)}/{Uri.EscapeDataString(name)}";
            });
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
