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

    /// <summary>The library file, unless Settings names another one (moved to a shared folder, say).</summary>
    public static string DefaultLibraryPath { get; } = Path.Combine(DataFolder, "library.db");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;

        Settings settings;
        ILibrary? library;
        try
        {
            settings = new Settings(Path.Combine(DataFolder, "settings.json"),
                () => File.Exists(DefaultLibraryPath) ? new Library(DefaultLibraryPath) : null);
            library = OpenLibrary(settings);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"The document library could not be opened:\n\n{ex.Message}", "GDD Studio",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }
        if (library is null)
        {
            Shutdown();
            return;
        }

        _viewModel = new MainViewModel(settings, library, new DialogService());
        MainWindow = new MainWindow(_viewModel);
        MainWindow.Show();
        _viewModel.RestoreSharing();
        _ = _viewModel.CheckForUpdatesAtStartupAsync();
    }

    /// <summary>The team library if this computer joined one, else the library file. Null when the user chose to quit.</summary>
    private static ILibrary? OpenLibrary(Settings settings)
    {
        if (Invitation.Parse(settings.Get("team")) is { } team)
            while (true)
            {
                try { return Task.Run(() => RemoteLibrary.ConnectAsync(team)).GetAwaiter().GetResult(); }
                catch (Exception ex)
                {
                    var answer = AskRetry($"{ex.Message}\n\nTry again?\n\nNo: work in your own library on this computer this time. " +
                        "You stay in the team: the next start tries the team library again.");
                    if (answer == MessageBoxResult.Cancel) return null;
                    if (answer == MessageBoxResult.No) break;
                }
            }

        var path = settings.Get("library") is { Length: > 0 } chosen ? chosen : DefaultLibraryPath;
        while (path != DefaultLibraryPath)
        {
            string reason;
            if (NetworkShare.Connect(path, IntPtr.Zero) is { } problem) reason = problem.TrimEnd('.');
            else if (!File.Exists(path)) reason = "it is not there"; // a missing file in a shared folder must not become a new, empty library
            else
                try { return Ready(new Library(path)); }
                catch (Exception ex) { reason = ex.Message; }
            var answer = AskRetry($"The library {path} cannot be opened: {reason}.\n\n" +
                "If it is in a shared folder, check that this computer can reach it. Try again?\n\n" +
                "No: work in this computer's own library this time.");
            if (answer == MessageBoxResult.Cancel) return null;
            if (answer == MessageBoxResult.No) path = DefaultLibraryPath;
        }
        return Ready(new Library(DefaultLibraryPath));

        static Library Ready(Library library)
        {
            library.FillMissingTodo(content => DocFormat.GuidanceRuns(DocFormat.Load(content)).Count());
            return library;
        }
    }

    private static MessageBoxResult AskRetry(string message) =>
        MessageBox.Show(message, "GDD Studio", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning, MessageBoxResult.Yes);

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
