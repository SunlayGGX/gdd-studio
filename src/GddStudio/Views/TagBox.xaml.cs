using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GddStudio.Helpers;

namespace GddStudio.Views;

/// <summary>
/// A list of tags shown as chips, with a filtered list of suggestions while typing.
/// Enter or a comma adds the highlighted suggestion or the typed text; Backspace on an empty box removes the last tag.
/// <see cref="Text"/> holds the tags joined by commas.
/// </summary>
public partial class TagBox : UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(TagBox),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((TagBox)d).ShowTags()));

    public static readonly DependencyProperty SuggestionsProperty = DependencyProperty.Register(nameof(Suggestions),
        typeof(IReadOnlyList<string>), typeof(TagBox), new PropertyMetadata(Array.Empty<string>()));

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public IReadOnlyList<string> Suggestions
    {
        get => (IReadOnlyList<string>)GetValue(SuggestionsProperty);
        set => SetValue(SuggestionsProperty, value);
    }

    private List<string> _tags = [];

    public TagBox()
    {
        InitializeComponent();
        IsKeyboardFocusWithinChanged += (_, e) =>
        {
            if (e.NewValue is true) return;
            Commit(Input.Text); // leaving the box keeps what was typed
            Suggest.IsOpen = false;
        };
    }

    private void ShowTags()
    {
        _tags = Tags.Split(Text);
        Panel.Children.RemoveRange(0, Panel.Children.Count - 1); // keep the input: it may have the keyboard focus
        for (var i = 0; i < _tags.Count; i++) Panel.Children.Insert(i, Chip(_tags[i]));
    }

    private FrameworkElement Chip(string tag)
    {
        var remove = new Button
        {
            Content = new TextBlock { Text = "", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 9, Margin = new Thickness(6, 1, 5, 0) },
            VerticalAlignment = VerticalAlignment.Center, Focusable = false, Cursor = Cursors.Hand, ToolTip = $"Remove {tag}",
            Style = (Style)FindResource("LinkButton"),
        };
        AutomationProperties.SetName(remove, $"Remove {tag}");
        remove.Click += (_, _) => SetTags(_tags.Where(t => t != tag));
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(new TextBlock { Text = tag, VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(remove);
        var chip = new Border
        {
            Child = panel, CornerRadius = new CornerRadius(11),
            Padding = new Thickness(9, 2, 3, 2), Margin = new Thickness(2, 3, 2, 3), Cursor = Cursors.Arrow,
        };
        chip.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush"); // follows the theme
        return chip;
    }

    private void SetTags(IEnumerable<string> tags) => Text = Tags.Join(tags);

    /// <summary>Adds the typed text (or the suggestion it matches) as a tag.</summary>
    private void Commit(string typed)
    {
        var tag = Tags.Normalize(Suggestions, typed);
        Input.Clear();
        if (tag.Length > 0 && !_tags.Contains(tag, StringComparer.OrdinalIgnoreCase)) SetTags([.. _tags, tag]);
        Suggest.IsOpen = false; // the full list would cover the dialog's buttons; typing or Down opens it again
    }

    private void Filter()
    {
        var items = Tags.Suggest(Suggestions, Input.Text, _tags);
        List.ItemsSource = items;
        List.SelectedIndex = Input.Text.Trim().Length > 0 && items.Count > 0 ? 0 : -1;
        Suggest.IsOpen = items.Count > 0 && Input.IsKeyboardFocused;
    }

    private void OnFrameClick(object sender, MouseButtonEventArgs e)
    {
        Input.Focus();
        e.Handled = true;
    }

    private void OnInputFocus(object sender, KeyboardFocusChangedEventArgs e) => Filter();

    private void OnInputChanged(object sender, TextChangedEventArgs e) => Filter();

    private void OnInputText(object sender, TextCompositionEventArgs e)
    {
        if (e.Text != ",") return;
        Commit(Input.Text);
        e.Handled = true;
    }

    private void OnInputKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down or Key.Up when List.Items.Count > 0:
                if (!Suggest.IsOpen) Suggest.IsOpen = true;
                var next = List.SelectedIndex + (e.Key == Key.Down ? 1 : -1);
                List.SelectedIndex = Math.Clamp(next, 0, List.Items.Count - 1);
                List.ScrollIntoView(List.SelectedItem);
                e.Handled = true;
                break;
            case Key.Enter when Suggest.IsOpen && List.SelectedItem is string pick:
                Commit(pick);
                e.Handled = true;
                break;
            case Key.Enter when Input.Text.Trim().Length > 0:
                Commit(Input.Text);
                e.Handled = true; // an empty box lets Enter reach the dialog's default button
                break;
            case Key.Back when Input.Text.Length == 0 && _tags.Count > 0:
                SetTags(_tags.Take(_tags.Count - 1));
                e.Handled = true;
                break;
            case Key.Escape when Suggest.IsOpen:
                Suggest.IsOpen = false;
                e.Handled = true; // closes the list, not the dialog
                break;
        }
    }

    private void OnPick(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is not string pick) return;
        Commit(pick);
        Input.Focus();
    }
}
