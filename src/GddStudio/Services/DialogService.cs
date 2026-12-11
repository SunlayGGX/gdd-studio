using System.Windows;
using GddStudio.Knowledge;
using GddStudio.Models;
using GddStudio.Views;

namespace GddStudio.Services;

/// <summary>Modal dialogs, kept out of the view-model.</summary>
public sealed class DialogService
{
    private static Window? Owner => Application.Current.MainWindow;

    /// <summary>New project when <paramref name="project"/> is null, else its fact sheet.</summary>
    public ProjectWindow? AskProject(Project? project)
    {
        var w = new ProjectWindow(project) { Owner = Owner };
        return w.ShowDialog() == true ? w : null;
    }

    public NewDocumentWindow? AskNewDocument(Template template, string author, Project project)
    {
        var w = new NewDocumentWindow(template, author, project) { Owner = Owner };
        return w.ShowDialog() == true ? w : null;
    }

    public bool Confirm(string title, string message) =>
        MessageBox.Show(Owner!, message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    public void Inform(string title, string message, bool error = false) =>
        MessageBox.Show(Owner!, message, title, MessageBoxButton.OK, error ? MessageBoxImage.Error : MessageBoxImage.Information);
}
