using System.Windows;
using GddStudio.Knowledge;
using GddStudio.Views;

namespace GddStudio.Services;

/// <summary>Modal dialogs, kept out of the view-model.</summary>
public sealed class DialogService
{
    private static Window? Owner => Application.Current.MainWindow;

    public NewProjectWindow? AskProject()
    {
        var w = new NewProjectWindow { Owner = Owner };
        return w.ShowDialog() == true ? w : null;
    }

    public NewDocumentWindow? AskNewDocument(Template template, string author)
    {
        var w = new NewDocumentWindow(template, author) { Owner = Owner };
        return w.ShowDialog() == true ? w : null;
    }

    public bool Confirm(string title, string message) =>
        MessageBox.Show(Owner!, message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
}
