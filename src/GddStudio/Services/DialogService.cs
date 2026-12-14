using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using GddStudio.Knowledge;
using GddStudio.Models;
using GddStudio.Views;

namespace GddStudio.Services;

/// <summary>Modal dialogs, kept out of the view-model.</summary>
public sealed class DialogService
{
    private static Window? Owner => Application.Current.MainWindow;

    /// <summary>The main window, for prompts Windows shows itself (network sign-in).</summary>
    public IntPtr OwnerHandle => Owner is { } window ? new WindowInteropHelper(window).Handle : IntPtr.Zero;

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

    public bool Ask(string title, string message) =>
        MessageBox.Show(Owner!, message, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) == MessageBoxResult.Yes;

    public string? PickFolder(string title)
    {
        var dialog = new OpenFolderDialog { Title = title };
        return dialog.ShowDialog(Owner) == true ? dialog.FolderName : null;
    }

    public string? PickLibraryFile()
    {
        var dialog = new OpenFileDialog { Title = "Open a library", Filter = "GDD Studio library (*.db)|*.db|All files|*.*" };
        return dialog.ShowDialog(Owner) == true ? dialog.FileName : null;
    }

    public void Inform(string title, string message, bool error = false) =>
        MessageBox.Show(Owner!, message, title, MessageBoxButton.OK, error ? MessageBoxImage.Error : MessageBoxImage.Information);
}
