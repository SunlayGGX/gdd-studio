using System.Windows;
using System.Windows.Data;
using GddStudio.Knowledge;
using GddStudio.Models;

namespace GddStudio.Views;

/// <summary>Creates a project or edits its fact sheet (<see cref="Catalog.Facts"/>).</summary>
public partial class ProjectWindow : Window
{
    public sealed class FactField(Fact fact, string value)
    {
        public Fact Fact { get; } = fact;
        public string Value { get; set; } = value;
    }

    public bool IsNew { get; }
    public string SaveText => IsNew ? "Create project" : "Save";
    public string ProjectName { get; set; }
    public IReadOnlyList<FactField> Fields { get; }
    /// <summary>The user asked to delete the project; the caller confirms and deletes.</summary>
    public bool DeleteRequested { get; private set; }

    public Dictionary<string, string> Facts => Fields.ToDictionary(f => f.Fact.Key, f => f.Value.Trim());

    public ProjectWindow(Project? project)
    {
        IsNew = project is null;
        ProjectName = project?.Name ?? "";
        Fields = Catalog.Facts.Select(f => new FactField(f, project?.Fact(f.Key) ?? "")).ToList();
        DataContext = this;
        InitializeComponent();
        var grouped = new ListCollectionView(Fields.ToList());
        grouped.GroupDescriptions.Add(new PropertyGroupDescription("Fact.Group"));
        FactList.ItemsSource = grouped;
        Title = IsNew ? "New project" : $"{project!.Name} · fact sheet";
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(ProjectName))
        {
            MessageBox.Show(this, "Give the game a title.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
            NameBox.Focus();
            return;
        }
        DialogResult = true;
    }

    private void OnOpenGuide(object sender, RoutedEventArgs e) => GuideView.ShowWindow(this);

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        DeleteRequested = true;
        DialogResult = true;
    }
}
