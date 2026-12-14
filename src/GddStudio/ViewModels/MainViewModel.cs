using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography.X509Certificates;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GddStudio.Helpers;
using GddStudio.Knowledge;
using GddStudio.Models;
using GddStudio.Services;

namespace GddStudio.ViewModels;

/// <summary>
/// Navigation, projects, the document list, pipeline progress, the team library and updates.
/// The rich-text editing itself lives in the DocumentEditor view.
/// </summary>
public partial class MainViewModel : ObservableObject
{
    public const int DefaultPort = 8470;

    /// <summary>Fact sheet entries shown in the pipeline header, in this order.</summary>
    private static readonly string[] SummaryFacts = ["genre", "platforms", "modes", "business", "engine", "release"];

    private readonly Settings _settings;
    private readonly ShareServer _server;
    private readonly DialogService _dialogs;
    private readonly DispatcherTimer _poll, _heartbeat;
    /// <summary>This running app, as the holder of document locks.</summary>
    private readonly string _session = Guid.NewGuid().ToString("N");
    private ILibrary _library;
    /// <summary>The library documents are read from and written to, with their pictures and files.</summary>
    public ILibrary ActiveLibrary => _library;
    private volatile string _teamCode;
    private X509Certificate2? _certificate;
    private long _revision = -1;
    private bool _polling, _sharingFailed;
    private string _returnView = "Documents";

    public MainViewModel(Settings settings, ILibrary library, DialogService dialogs)
    {
        _settings = settings;
        _library = library;
        _dialogs = dialogs;
        _teamCode = settings.Get("teamcode") is { Length: > 0 } code ? code : Invitation.NewCode();
        settings.Set("teamcode", _teamCode);
        _server = new ShareServer(() => _library, () => _teamCode);
        _author = settings.Get("author") ?? Environment.UserName;
        _port = int.TryParse(settings.Get("port"), out var p) ? p : DefaultPort;
        _autoUpdate = settings.Get("autoupdate") != "0";
        _showWritingHelp = settings.Get("writinghelp") != "0";
        _themeChoice = settings.Get("theme") ?? "System";
        Theme.Apply(_themeChoice); // before the window shows
        StageFilters = [new("", "All stages"), .. Catalog.Stages.Select(s => new Option(s.Key, s.Name))];
        StatusFilters = [new("", "All statuses"), .. Catalog.Statuses.Select(s => new Option(s.ToString(), Catalog.StatusText(s)))];
        ReloadProjects(settings.Get("project"));
        SelectedTemplate = Catalog.Templates[0];
        UpdateLibraryState();

        // What teammates (or other apps on a shared library file) change shows up within seconds.
        _poll = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _poll.Tick += async (_, _) => await PollAsync();
        _poll.Start();
        _heartbeat = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Library.LockSeconds / 3) };
        _heartbeat.Tick += (_, _) => RenewLock();
        _heartbeat.Start();
    }

    /// <summary>Set by the window: lets the editor save before the document is closed. False keeps it open.</summary>
    public Func<bool>? ConfirmCloseEditor { get; set; }

    public string LibraryPath => _library.Location;
    public bool IsTeamMember => _library is RemoteLibrary;
    public bool IsLibraryFile => _library is Library;
    public bool IsSharedFolder => _library is Library { IsShared: true };
    public string AppVersion => $"GDD Studio {Updater.Current}";
    public IReadOnlyList<Template> Templates => Catalog.Templates;
    public IReadOnlyList<Stage> Stages => Catalog.Stages;
    public IReadOnlyList<DocStatus> Statuses => Catalog.Statuses;
    public IReadOnlyList<Option> StageFilters { get; }
    public IReadOnlyList<Option> StatusFilters { get; }

    public ObservableCollection<Project> Projects { get; } = [];
    public ObservableCollection<GddDocument> Documents { get; } = [];
    public ObservableCollection<StageProgress> Pipeline { get; } = [];
    public ObservableCollection<string> ShareUrls { get; } = [];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasProject))] private Project? _selectedProject;
    public bool HasProject => SelectedProject is not null;

    /// <summary>Pipeline, Documents, Templates, Sharing, Settings or Editor.</summary>
    [ObservableProperty] private string _view = "Pipeline";
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _stageFilter = "";
    [ObservableProperty] private string _statusFilter = "";
    [ObservableProperty] private GddDocument? _selectedDocument;
    [ObservableProperty] private Template? _selectedTemplate;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsEditing))] private GddDocument? _editingDocument;
    public bool IsEditing => EditingDocument is not null;
    /// <summary>Who else is editing the open document: it is then read-only here and follows their changes.</summary>
    [ObservableProperty] private string? _editingLockedBy;

    // Pipeline guidance: what to do next, and what the project's fact sheet says.
    [ObservableProperty] private Deliverable? _nextStep;
    [ObservableProperty] private string _nextStepTitle = "";
    [ObservableProperty] private string _nextStepDetail = "";
    [ObservableProperty] private string _factSummary = "";
    [ObservableProperty] private string _factProgress = "";

    [ObservableProperty] private string _author;
    [ObservableProperty] private int _port;
    [ObservableProperty] private bool _sharingEnabled;
    [ObservableProperty] private string _shareStatus = "Sharing is off.";
    [ObservableProperty] private string _shareSummary = "Not shared with your team";
    /// <summary>What teammates paste in their Team page to read and write in this library.</summary>
    [ObservableProperty] private string _invitationText = "";
    [ObservableProperty] private string _joinText = "";
    [ObservableProperty] private string _teamStatus = "";
    [ObservableProperty] private bool _libraryOffline;
    /// <summary>The shared folder (NAS, file server, network drive) typed or picked on the Team page.</summary>
    [ObservableProperty] private string _sharedFolderPath = "";
    [ObservableProperty] private string _sharedFolderStatus = "";

    public IReadOnlyList<Option> ThemeChoices { get; } = [new("System", "Same as Windows"), new("Light", "Light"), new("Dark", "Dark")];
    [ObservableProperty] private string _themeChoice;

    [ObservableProperty] private bool _autoUpdate;
    /// <summary>The editor's side panel: an example and a tip for the section under the caret.</summary>
    [ObservableProperty] private bool _showWritingHelp;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasUpdate))] private UpdateInfo? _update;
    public bool HasUpdate => Update is not null;
    [ObservableProperty] private string _updateStatus = "";
    [ObservableProperty] private bool _updating;

    partial void OnSelectedProjectChanged(Project? value)
    {
        _settings.Set("project", value?.Id.ToString(CultureInfo.InvariantCulture) ?? "");
        Refresh();
    }

    partial void OnSearchChanged(string value) => RefreshDocuments();
    partial void OnStageFilterChanged(string value) => RefreshDocuments();
    partial void OnStatusFilterChanged(string value) => RefreshDocuments();
    partial void OnAuthorChanged(string value) => _settings.Set("author", value);
    partial void OnAutoUpdateChanged(bool value) => _settings.Set("autoupdate", value ? "1" : "0");

    partial void OnShowWritingHelpChanged(bool value) => _settings.Set("writinghelp", value ? "1" : "0");

    partial void OnThemeChoiceChanged(string value)
    {
        _settings.Set("theme", value);
        Theme.Apply(value);
    }

    partial void OnPortChanged(int value)
    {
        _settings.Set("port", value.ToString(CultureInfo.InvariantCulture));
        if (SharingEnabled) _ = ApplySharingAsync();
    }

    partial void OnSharingEnabledChanged(bool value)
    {
        _settings.Set("sharing", value ? "1" : "0");
        _ = ApplySharingAsync();
    }

    /// <summary>Restores sharing if it was on when the app last closed.</summary>
    public void RestoreSharing() => SharingEnabled = _library is Library && _settings.Get("sharing") == "1";

    private async Task ApplySharingAsync()
    {
        ShareUrls.Clear();
        InvitationText = "";
        _sharingFailed = false;
        try
        {
            if (!SharingEnabled)
            {
                await _server.StopAsync();
                ShareStatus = "Sharing is off.";
                return;
            }
            if (Port is < 1024 or > 65535) throw new ArgumentOutOfRangeException(nameof(Port), "Choose a port between 1024 and 65535.");
            ShareStatus = "Starting…";
            _certificate ??= TeamCertificate.LoadOrCreate(Path.Combine(App.DataFolder, "team-certificate.pfx"));
            await _server.StartAsync(Port, _certificate);
            foreach (var url in ShareServer.LocalUrls(Port)) ShareUrls.Add(url);
            InvitationText = MakeInvitation();
            ShareStatus = $"Sharing on port {Port}.";
        }
        catch (Exception ex)
        {
            await _server.StopAsync();
            ShareStatus = $"Could not share on port {Port}: {ex.GetBaseException().Message}";
            _sharingFailed = true;
        }
        finally
        {
            UpdateSummary();
        }
    }

    public Task ShutdownAsync()
    {
        ReleaseLock();
        return _server.StopAsync();
    }

    private void UpdateSummary() => ShareSummary = _library switch
    {
        RemoteLibrary team when LibraryOffline => $"Not connected to {team.HostName}",
        RemoteLibrary team => $"Team library on {team.HostName}",
        _ when LibraryOffline => "Can't reach the library file",
        _ when _sharingFailed => "Sharing failed: see Team",
        _ when SharingEnabled => $"Shared with your team · port {Port}",
        _ when IsSharedFolder => "Library in a shared folder",
        _ => "Not shared with your team",
    };

    private void UpdateLibraryState()
    {
        OnPropertyChanged(nameof(LibraryPath));
        OnPropertyChanged(nameof(IsTeamMember));
        OnPropertyChanged(nameof(IsLibraryFile));
        OnPropertyChanged(nameof(IsSharedFolder));
        SharedFolderStatus = _library is Library { IsShared: true } shared
            ? $"You work in the library in {Path.GetDirectoryName(shared.FilePath)}, together with every teammate who connects to it. No computer needs to stay on."
            : "";
        TeamStatus = _library is RemoteLibrary team
            ? $"You are writing in the team library on {team.HostName}. Your changes reach your teammates within seconds, and theirs reach you."
            : "";
        UpdateSummary();
    }

    // ---------- Team: joining, live changes, one writer per document ----------

    [RelayCommand]
    private async Task JoinTeam()
    {
        if (Invitation.Parse(JoinText) is not { } invitation)
        {
            TeamStatus = "This is not an invitation. Ask your teammate to copy it from their Team page: it starts with gdd://";
            return;
        }
        if (!CanLeaveEditor()) return;
        TeamStatus = "Connecting…";
        RemoteLibrary team;
        try { team = await RemoteLibrary.ConnectAsync(invitation); }
        catch (Exception ex)
        {
            TeamStatus = ex.Message;
            return;
        }

        if (CopyOwnProjectsInto(team, "the team library") is { } failed)
        {
            TeamStatus = failed;
            return;
        }
        _settings.Set("team", invitation.ToString());
        JoinText = "";
        UseLibrary(team);
    }

    [RelayCommand]
    private void LeaveTeam()
    {
        if (_library is not RemoteLibrary team || !CanLeaveEditor()) return;
        if (!_dialogs.Confirm("Leave the team library",
                $"Stop working in the team library on {team.HostName} and go back to your own library on this computer?\n\n" +
                "Nothing is deleted, and you can join again with the same invitation.")) return;
        var path = OwnLibraryPath();
        if (!File.Exists(path)) path = App.DefaultLibraryPath; // a shared folder that is gone must not get a new, empty library
        Library own;
        try { own = new Library(path); }
        catch (Exception ex)
        {
            _dialogs.Inform("Leave the team library", $"Your own library could not be opened:\n\n{ex.Message}", error: true);
            return;
        }
        _settings.Set("team", "");
        UseLibrary(own);
    }

    [RelayCommand]
    private void NewTeamCode()
    {
        if (!_dialogs.Confirm("New invitation",
                "Teammates who joined with the current invitation are cut off until they join again with the new one. Make a new invitation?")) return;
        _teamCode = Invitation.NewCode();
        _settings.Set("teamcode", _teamCode);
        if (InvitationText.Length > 0) InvitationText = MakeInvitation();
    }

    private string MakeInvitation() =>
        new Invitation(ShareServer.LocalHosts().ToList(), Port, _teamCode, TeamCertificate.Pin(_certificate!)).ToString();

    /// <summary>
    /// Offers to copy the projects of this computer's library into the one about to be used. Null when done or declined,
    /// else why it failed. A teammate already working in a shared library has nothing of their own to bring.
    /// </summary>
    private string? CopyOwnProjectsInto(ILibrary target, string targetName)
    {
        if (_library is not Library own || own.GetProjects() is not { Count: > 0 } mine) return null;
        if (!_dialogs.Ask("Your projects",
                $"Your library has {Plural(mine.Count, "project")}: {string.Join(", ", mine.Select(p => p.Name))}.\n\n" +
                $"Copy {(mine.Count == 1 ? "it" : "them")} into {targetName}? A project with the same name as one already there is merged into it.\n\n" +
                "Your library stays on this computer either way.")) return null;
        try
        {
            Libraries.CopyProjects(own, target, _session);
            return null;
        }
        catch (Exception ex) { return $"Your projects could not be copied: {ex.Message}"; }
    }

    // ---------- Library in a shared folder (NAS, file server, network drive) ----------

    [RelayCommand]
    private void BrowseSharedFolder()
    {
        if (_dialogs.PickFolder("The shared folder for the library") is { } folder) SharedFolderPath = NetworkShare.ToUnc(folder);
    }

    /// <summary>Works in the library of the shared folder, or offers to put this computer's library there when it has none yet.</summary>
    [RelayCommand]
    private void ConnectSharedFolder()
    {
        SharedFolderStatus = "";
        var input = SharedFolderPath.Trim().Trim('"');
        if (input.Length == 0)
        {
            SharedFolderStatus = @"Enter the address of the shared folder, such as \\NAS\GDD or Z:\GDD.";
            return;
        }
        if (!CanLeaveEditor()) return;
        string path;
        try { path = NetworkShare.ToUnc(input.EndsWith(".db", StringComparison.OrdinalIgnoreCase) ? input : Path.Combine(input, "library.db")); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        {
            SharedFolderStatus = $"This is not a folder address: {ex.Message}";
            return;
        }
        var folder = Path.GetDirectoryName(path)!;
        if (_library is Library { FilePath: var current } && string.Equals(current, path, StringComparison.OrdinalIgnoreCase))
        {
            SharedFolderStatus = "This is already the library you work in.";
            return;
        }
        if (!AcceptCloudFolder(path)) return;
        if (NetworkShare.Connect(path, _dialogs.OwnerHandle) is { } problem)
        {
            SharedFolderStatus = problem;
            return;
        }

        if (!File.Exists(path))
        {
            if (_library is not Library mine)
            {
                SharedFolderStatus = $"There is no library in {folder} yet. The teammate whose computer holds the team library puts it there first, from their Team page with this same address.";
                return;
            }
            if (_dialogs.Ask("Move your library to the shared folder",
                    $"There is no library in {folder} yet. Move yours there?\n\n" +
                    $"From then on you work in it there, together with every teammate who connects to {folder}: no computer needs to stay on. " +
                    "Your current file is kept as a backup."))
                MoveTo(mine, folder);
            return;
        }
        if (!Library.IsLibraryFile(path))
        {
            SharedFolderStatus = $"{path} is not a GDD Studio library.";
            return;
        }
        Library shared;
        try { shared = new Library(path); }
        catch (Exception ex)
        {
            SharedFolderStatus = $"The library could not be opened: {ex.Message}";
            return;
        }
        if (CopyOwnProjectsInto(shared, "the shared library") is { } failed)
        {
            SharedFolderStatus = failed;
            return;
        }
        if (_library is RemoteLibrary) _settings.Set("team", ""); // the shared folder replaces the teammate's computer
        _settings.Set("library", path);
        SharedFolderPath = "";
        UseLibrary(shared);
    }

    /// <summary>A cloud-synced folder only looks shared: asks before using one.</summary>
    private bool AcceptCloudFolder(string path) =>
        NetworkShare.SyncedBy(path) is not { } service || _dialogs.Confirm("Cloud folder",
            $"{Path.GetDirectoryName(path)} is synced by {service}: it is not shared live. Each computer writes its own copy and {service} " +
            "syncs it later, so when two people write in the library at the same time, changes are lost.\n\n" +
            "For a team, use a NAS, a file server or a network drive. Use this folder anyway?");

    /// <summary>Your library file: the one chosen in Settings, else the default one.</summary>
    private string OwnLibraryPath() => _settings.Get("library") is { Length: > 0 } path ? path : App.DefaultLibraryPath;

    /// <summary>Works in another library from now on: the team's, another file, or your own again.</summary>
    private void UseLibrary(ILibrary library)
    {
        ReleaseLock();
        EditingLockedBy = null;
        EditingDocument = null;
        if (View == "Editor") View = _returnView;
        if (library is RemoteLibrary && SharingEnabled) SharingEnabled = false; // only the library's own computer shares it
        _library = library;
        _revision = -1;
        LibraryOffline = false;
        ReloadProjects(null);
        Refresh();
        UpdateLibraryState();
    }

    /// <summary>Reloads what changed since the last look, every two seconds.</summary>
    private async Task PollAsync()
    {
        if (_polling) return;
        _polling = true;
        var library = _library;
        try
        {
            var revision = await Task.Run(() => library.Revision);
            if (library != _library) return;
            SetOffline(false, null);
            if (revision == _revision) return;
            _revision = revision;
            ReloadProjects(SelectedProject?.Id.ToString(CultureInfo.InvariantCulture));
            Refresh();
            if (EditingDocument is { } doc && EditingLockedBy is not null) FollowDocument(doc);
        }
        catch (Exception ex)
        {
            if (library != _library) return;
            SetOffline(true, ex.Message);
            _revision = -1; // everything reloads once it answers again
        }
        finally
        {
            _polling = false;
        }
    }

    private void SetOffline(bool offline, string? reason)
    {
        if (LibraryOffline == offline) return;
        LibraryOffline = offline;
        if (offline && _library is RemoteLibrary) TeamStatus = reason ?? "";
        else UpdateLibraryState();
        UpdateSummary();
    }

    /// <summary>Projects as the library has them now, keeping the selection.</summary>
    private void ReloadProjects(string? selectId)
    {
        var fresh = _library.GetProjects();
        if (fresh.Count == Projects.Count && fresh.Zip(Projects).All(x => Same(x.First, x.Second))) return;
        Projects.Clear();
        foreach (var project in fresh) Projects.Add(project);
        SelectedProject = Projects.FirstOrDefault(x => x.Id.ToString(CultureInfo.InvariantCulture) == selectId) ?? Projects.FirstOrDefault();
    }

    private static bool Same(Project a, Project b) =>
        a.Id == b.Id && a.Name == b.Name && a.Facts.Count == b.Facts.Count
        && a.Facts.All(f => b.Facts.TryGetValue(f.Key, out var v) && v == f.Value);

    /// <summary>A document someone else is editing: shows what they save, and becomes editable here when they close it.</summary>
    private void FollowDocument(GddDocument doc)
    {
        var fresh = _library.GetDocument(doc.Id);
        if (fresh is null)
        {
            CloseEditor();
            _dialogs.Inform("Document deleted", $"“{doc.Title}” was deleted.");
            return;
        }
        EditingLockedBy = _library.TryLock(doc.Id, Author, _session); // first: the editor loads in the matching mode
        if (EditingLockedBy is null || fresh.UpdatedUtc != doc.UpdatedUtc) EditingDocument = fresh;
    }

    /// <summary>Keeps the open document's lock alive; it lapses by itself if this app crashes or loses the network.</summary>
    private void RenewLock()
    {
        if (EditingDocument is not { Id: > 0 } doc || EditingLockedBy is not null) return;
        try { EditingLockedBy = _library.TryLock(doc.Id, Author, _session); }
        catch (Exception) { } // unreachable: the poll says so, and the next renewal tries again
    }

    private void ReleaseLock()
    {
        if (EditingDocument is not { Id: > 0 } doc || EditingLockedBy is not null) return;
        try { _library.Unlock(doc.Id, _session); }
        catch (Exception) { } // unreachable: the lock lapses by itself
    }

    private static string Plural(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";

    // ---------- Library file ----------

    [RelayCommand]
    private void MoveLibrary()
    {
        if (_library is not Library current || !CanLeaveEditor()) return;
        if (_dialogs.PickFolder("Move the library to this folder") is { } folder) MoveTo(current, folder);
    }

    private void MoveTo(Library current, string folder)
    {
        var target = NetworkShare.ToUnc(Path.Combine(folder, "library.db"));
        if (string.Equals(target, current.FilePath, StringComparison.OrdinalIgnoreCase) || !AcceptCloudFolder(target)) return;
        if (File.Exists(target))
        {
            _dialogs.Inform("Move the library", $"There is already a library in {folder}. Choose “Open a library…” to work in it, or pick another folder.");
            return;
        }
        Library moved;
        ReleaseLock(); // before the copy, else the copy keeps this lock and teammates see the document as being edited
        try
        {
            current.CopyTo(target);
            moved = new Library(target);
        }
        catch (Exception ex)
        {
            _dialogs.Inform("Move the library", $"The library could not be copied there:\n\n{ex.Message}", error: true);
            return;
        }
        _settings.Set("library", target);
        SharedFolderPath = "";
        UseLibrary(moved);
        var backup = current.RetireAsBackup();
        _dialogs.Inform("Library moved",
            $"The library now lives in {target}.\n\n" +
            (backup is null
                ? $"The old file stays in {current.FilePath}: teammates who opened it there must now open the new one.\n\n"
                : $"The old file is kept as a backup: {backup}\n\n") +
            (moved.IsShared
                ? $"Teammates enter {Path.GetDirectoryName(target)} on their Team page, under “Library in a shared folder”." +
                  (SharingEnabled ? " Those who joined through this computer keep working through it until they do." : "")
                : ""));
    }

    [RelayCommand]
    private void OpenLibraryFile()
    {
        if (_library is not Library current || !CanLeaveEditor()) return;
        if (_dialogs.PickLibraryFile() is not { } path) return;
        path = NetworkShare.ToUnc(path);
        if (string.Equals(path, current.FilePath, StringComparison.OrdinalIgnoreCase)) return;
        if (!Library.IsLibraryFile(path))
        {
            _dialogs.Inform("Open a library", "This file is not a GDD Studio library.", error: true);
            return;
        }
        if (!AcceptCloudFolder(path)) return;
        Library opened;
        try { opened = new Library(path); }
        catch (Exception ex)
        {
            _dialogs.Inform("Open a library", $"The library could not be opened:\n\n{ex.Message}", error: true);
            return;
        }
        _settings.Set("library", path == App.DefaultLibraryPath ? "" : path);
        UseLibrary(opened);
    }

    // ---------- Lists ----------

    private void Refresh()
    {
        RefreshDocuments();
        RefreshPipeline();
    }

    private void RefreshDocuments()
    {
        var selected = SelectedDocument?.Id;
        Documents.Clear();
        if (SelectedProject is null) return;
        foreach (var d in _library.GetDocuments(SelectedProject.Id, Search, _session))
            if ((StageFilter.Length == 0 || d.StageKey == StageFilter) && (StatusFilter.Length == 0 || d.Status.ToString() == StatusFilter))
                Documents.Add(d);
        SelectedDocument = Documents.FirstOrDefault(d => d.Id == selected);
    }

    private void RefreshPipeline()
    {
        Pipeline.Clear();
        NextStep = null;
        if (SelectedProject is not { } project) return;
        var docs = _library.GetDocuments(project.Id, null, _session); // newest first: the latest of each type wins
        var number = 1;
        foreach (var stage in Catalog.Stages)
            Pipeline.Add(new StageProgress(number++, stage, Catalog.TemplatesFor(stage.Key)
                .Select(t => new Deliverable(t, docs.FirstOrDefault(d => d.TemplateKey == t.Key)))
                .ToList()));

        // The next step is the first document of the pipeline that is not approved yet.
        NextStep = Pipeline.SelectMany(s => s.Deliverables).FirstOrDefault(d => d.Doc?.Status != DocStatus.Approved);
        NextStepTitle = NextStep switch
        {
            null => "Every document the pipeline expects is approved",
            { Doc: null } n => $"Write the {n.Template.Name}",
            { Doc.Todo: > 0 } n => $"Finish the {n.Template.Name}: {n.Doc.Todo} section{(n.Doc.Todo == 1 ? "" : "s")} to write",
            var n => $"Review and approve the {n.Template.Name}",
        };
        NextStepDetail = NextStep is null
            ? "Keep them current as the game changes: set a document back to Draft when it needs work."
            : $"{NextStep.Template.StageName} · {NextStep.Template.Purpose}";

        var filled = Catalog.Facts.Count(f => project.Fact(f.Key).Trim().Length > 0);
        FactProgress = $"Fact sheet: {filled} of {Catalog.Facts.Length} filled";
        var summary = string.Join("  ·  ", SummaryFacts.Select(project.Fact).Where(v => v.Trim().Length > 0));
        FactSummary = summary.Length > 0 ? summary : "Fill the fact sheet once and every template pre-fills its questions from it.";
    }

    // ---------- Projects ----------

    [RelayCommand]
    private void Navigate(string view) => View = view;

    [RelayCommand]
    private void NewProject()
    {
        var form = _dialogs.AskProject(null);
        if (form is null) return;
        var project = _library.AddProject(form.ProjectName.Trim(), form.Facts);
        Projects.Add(project);
        SelectedProject = project;
    }

    [RelayCommand]
    private void EditProject()
    {
        if (SelectedProject is not { } current) return;
        var form = _dialogs.AskProject(current);
        if (form is null) return;
        if (form.DeleteRequested) DeleteProject(current);
        else ReplaceProject(current with { Name = form.ProjectName.Trim(), Facts = form.Facts });
    }

    private void ReplaceProject(Project updated)
    {
        _library.UpdateProject(updated);
        var index = Projects.ToList().FindIndex(p => p.Id == updated.Id);
        if (index >= 0) Projects[index] = updated;
        SelectedProject = updated;
        if (EditingDocument?.ProjectId == updated.Id) EditingDocument.ProjectName = updated.Name;
    }

    private void DeleteProject(Project project)
    {
        var count = _library.GetDocuments(project.Id, null).Count;
        var what = count == 0 ? "" : count == 1 ? " and its document" : $" and its {count} documents";
        if (!_dialogs.Confirm("Delete project", $"Delete “{project.Name}”{what} permanently? This cannot be undone.")) return;
        try { _library.DeleteProject(project.Id, _session); }
        catch (DocumentLockedException ex)
        {
            _dialogs.Inform("Delete project", ex.Message);
            return;
        }
        if (EditingDocument?.ProjectId == project.Id)
        {
            EditingLockedBy = null;
            EditingDocument = null;
            View = "Pipeline";
        }
        Projects.Remove(project);
        SelectedProject = Projects.FirstOrDefault();
        if (SelectedProject is null) View = "Pipeline"; // the welcome page
    }

    // ---------- Documents ----------

    [RelayCommand]
    private void CreateDocument(Template? template)
    {
        template ??= SelectedTemplate;
        if (template is null) return;
        if (SelectedProject is null) NewProject();
        if (SelectedProject is not { } project || !CanLeaveEditor()) return;

        var form = _dialogs.AskNewDocument(template, Author, project);
        if (form is null) return;
        var answers = form.Answers.Select(a => a.Answer).ToList();
        var doc = new GddDocument
        {
            ProjectId = project.Id,
            ProjectName = project.Name,
            Title = form.DocumentTitle.Trim(),
            TemplateKey = template.Key,
            StageKey = form.StageKey,
            Status = DocStatus.Draft,
            Author = form.DocumentAuthor.Trim(),
        };
        DocFormat.Fill(doc, DocFormat.FromTemplate(template, answers));
        _library.Save(doc, _session);

        var learned = form.SaveToFactSheet ? Catalog.NewFacts(template, answers, project) : [];
        if (learned.Count > 0)
        {
            var facts = new Dictionary<string, string>(project.Facts);
            foreach (var (key, value) in learned) facts[key] = value;
            ReplaceProject(project with { Facts = facts });
        }
        else Refresh();
        OpenEditor(doc);
    }

    [RelayCommand]
    private void OpenDocument(GddDocument? doc)
    {
        doc ??= SelectedDocument;
        if (doc is null || !CanLeaveEditor()) return;
        var full = _library.GetDocument(doc.Id);
        if (full is null) { Refresh(); return; }
        OpenEditor(full);
    }

    [RelayCommand]
    private void OpenDeliverable(Deliverable? item)
    {
        if (item is null) return;
        if (item.Doc is null) CreateDocument(item.Template);
        else OpenDocument(item.Doc);
    }

    [RelayCommand]
    private void DeleteDocument(GddDocument? doc)
    {
        doc ??= SelectedDocument;
        if (doc is null) return;
        if (doc.EditingBy.Length > 0)
        {
            _dialogs.Inform("Delete document", $"{doc.EditingBy} is editing “{doc.Title}”. Try again when they close it.");
            return;
        }
        if (!_dialogs.Confirm("Delete document", $"Delete “{doc.Title}” permanently? This cannot be undone.")) return;
        try { _library.DeleteDocument(doc.Id, _session); }
        catch (DocumentLockedException ex)
        {
            _dialogs.Inform("Delete document", ex.Message);
            return;
        }
        if (EditingDocument?.Id == doc.Id)
        {
            EditingLockedBy = null;
            EditingDocument = null;
        }
        Refresh();
    }

    [RelayCommand]
    private void OpenUrl(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    [RelayCommand]
    private void CopyUrl(string url) => Clipboard.SetText(url);

    [RelayCommand]
    private void ShowLibraryFile()
    {
        if (_library is Library file) Process.Start("explorer.exe", $"/select,\"{file.FilePath}\"");
    }

    // ---------- Updates ----------

    /// <summary>The quiet check at startup: says nothing unless an update exists.</summary>
    public Task CheckForUpdatesAtStartupAsync()
    {
        Updater.DeleteDownloads(); // the installer of the update that just ran
        return AutoUpdate ? CheckAsync(manual: false) : Task.CompletedTask;
    }

    [RelayCommand]
    private Task CheckForUpdates() => CheckAsync(manual: true);

    private async Task CheckAsync(bool manual)
    {
        if (manual) UpdateStatus = "Checking for updates…";
        try
        {
            Update = await Updater.CheckAsync();
            UpdateStatus = Update is null ? $"GDD Studio {Updater.Current} is up to date." : $"GDD Studio {Update.Version} is available.";
        }
        catch (Exception ex)
        {
            UpdateStatus = manual ? $"Could not check for updates: {ex.GetBaseException().Message}" : "";
        }
    }

    [RelayCommand]
    private async Task InstallUpdate()
    {
        if (Update is not { } update || Updating) return;
        if (update.Url is null)
        {
            OpenUrl(Updater.Website); // the feed names no installer this app may download
            return;
        }
        if (!CanLeaveEditor()) return;
        Updating = true;
        try
        {
            var msi = await Updater.DownloadAsync(update, new Progress<int>(p => UpdateStatus = $"Downloading GDD Studio {update.Version}… {p}%"));
            UpdateStatus = "Starting the installer…";
            Updater.InstallAfterExit(msi);
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            UpdateStatus = $"The update could not be downloaded: {ex.GetBaseException().Message}";
            _dialogs.Inform("Update", UpdateStatus, error: true);
        }
        finally
        {
            Updating = false;
        }
    }

    // ---------- Editor ----------

    private void OpenEditor(GddDocument doc)
    {
        ReleaseLock();
        if (View != "Editor") _returnView = View;
        EditingLockedBy = _library.TryLock(doc.Id, Author, _session); // first: the editor loads in the matching mode
        EditingDocument = doc;
        View = "Editor";
    }

    private bool CanLeaveEditor() => EditingDocument is null || ConfirmCloseEditor?.Invoke() != false;

    public void SaveDocument(GddDocument doc)
    {
        _library.Save(doc, _session);
        Refresh();
    }

    public void CloseEditor()
    {
        ReleaseLock();
        EditingLockedBy = null;
        EditingDocument = null;
        View = _returnView;
    }
}
