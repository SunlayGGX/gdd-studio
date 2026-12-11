using System.IO;
using System.Windows;
using System.Windows.Threading;
using GddStudio.Services;
using GddStudio.ViewModels;

namespace GddStudio;

/// <summary>Entry point and composition root.</summary>
public partial class App : Application
{
    private MainViewModel? _viewModel;

    /// <summary>%LocalAppData%\GDD Studio — kept on uninstall so no document is ever lost.</summary>
    public static string DataFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GDD Studio");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;

        Library library;
        try
        {
            library = new Library(Path.Combine(DataFolder, "library.db"));
            library.FillMissingTodo(content => DocFormat.GuidanceRuns(DocFormat.Load(content)).Count());
        }
        catch (Exception ex)
        {
            MessageBox.Show($"The document library could not be opened:\n\n{ex.Message}", "GDD Studio",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        _viewModel = new MainViewModel(library, new ShareServer(library), new DialogService());
        MainWindow = new MainWindow(_viewModel);
        MainWindow.Show();
        _viewModel.RestoreSharing();
        _ = _viewModel.CheckForUpdatesAtStartupAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // Off the UI thread: awaiting there while blocking it would deadlock.
        if (_viewModel is { } vm) Task.Run(vm.ShutdownAsync).Wait(TimeSpan.FromSeconds(3));
        base.OnExit(e);
    }

    private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(e.Exception.Message, "GDD Studio — unexpected error", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
