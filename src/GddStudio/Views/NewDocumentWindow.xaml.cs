using System.Windows;
using GddStudio.Knowledge;

namespace GddStudio.Views;

/// <summary>The guided form shown when a document is created from a template.</summary>
public partial class NewDocumentWindow : Window
{
    public sealed class SectionAnswer(int number, Section section)
    {
        public int Number { get; } = number;
        public string Heading { get; } = section.Heading;
        public string Prompt { get; } = section.Prompt;
        public string Answer { get; set; } = "";
    }

    public Template DocTemplate { get; }
    public IReadOnlyList<Stage> Stages => Catalog.Stages;
    public IReadOnlyList<SectionAnswer> Answers { get; }
    public bool HasQuestions => Answers.Count > 0;
    public string DocumentTitle { get; set; }
    public string DocumentAuthor { get; set; }
    public string StageKey { get; set; }

    public NewDocumentWindow(Template template, string author)
    {
        DocTemplate = template;
        Answers = template.Sections.Select((s, i) => new SectionAnswer(i + 1, s)).ToList();
        DocumentTitle = template.Key == "blank" ? "" : template.Name;
        DocumentAuthor = author;
        StageKey = template.StageKey.Length > 0 ? template.StageKey : Catalog.Stages[0].Key;
        InitializeComponent();
        DataContext = this;
    }

    private void OnCreate(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(DocumentTitle))
        {
            MessageBox.Show(this, "Give the document a title.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
            TitleBox.Focus();
            return;
        }
        DialogResult = true;
    }
}
