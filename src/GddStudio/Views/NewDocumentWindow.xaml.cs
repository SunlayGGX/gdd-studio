using System.Windows;
using GddStudio.Knowledge;
using GddStudio.Models;

namespace GddStudio.Views;

/// <summary>The guided form shown when a document is created from a template.</summary>
public partial class NewDocumentWindow : Window
{
    public sealed class SectionAnswer(int number, Section section, string answer)
    {
        public int Number { get; } = number;
        public string Heading { get; } = section.Heading;
        public string Prompt { get; } = section.Prompt;
        public string Example { get; } = section.Example;
        public string Tip { get; } = section.Tip;
        public bool Prefilled { get; } = answer.Length > 0;
        public string Answer { get; set; } = answer;
    }

    public Template DocTemplate { get; }
    public IReadOnlyList<Stage> Stages => Catalog.Stages;
    public IReadOnlyList<SectionAnswer> Answers { get; }
    public bool HasQuestions => Answers.Count > 0;
    public string DocumentTitle { get; set; }
    public string DocumentAuthor { get; set; }
    public string StageKey { get; set; }
    /// <summary>Copy answers to empty fact sheet entries, so the next templates pre-fill them.</summary>
    public bool SaveToFactSheet { get; set; } = true;
    public bool CanSaveToFactSheet { get; }

    public NewDocumentWindow(Template template, string author, Project project)
    {
        DocTemplate = template;
        Answers = template.Sections.Select((s, i) => new SectionAnswer(i + 1, s, Catalog.Prefill(s, project))).ToList();
        CanSaveToFactSheet = template.Sections.Any(s => s.Facts is [var key] && key != "title" && project.Fact(key).Length == 0);
        DocumentTitle = template.Key == "blank" ? "" : template.Name;
        DocumentAuthor = author;
        StageKey = template.StageKey.Length > 0 ? template.StageKey : Catalog.Stages[0].Key;
        InitializeComponent();
        DataContext = this;
    }

    private void OnOpenGuide(object sender, RoutedEventArgs e) => GuideView.ShowWindow(this);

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
