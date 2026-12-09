using System.Windows;

namespace GddStudio.Views;

public partial class NewProjectWindow : Window
{
    public string ProjectName { get; set; } = "";
    public string Genre { get; set; } = "";
    public string Platforms { get; set; } = "";
    public string Description { get; set; } = "";

    public NewProjectWindow()
    {
        InitializeComponent();
        DataContext = this;
    }

    private void OnCreate(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(ProjectName))
        {
            MessageBox.Show(this, "Give the project a title.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
            NameBox.Focus();
            return;
        }
        DialogResult = true;
    }
}
