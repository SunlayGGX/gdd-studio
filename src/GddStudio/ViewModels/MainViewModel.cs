using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GddStudio.Knowledge;
using GddStudio.Models;
using GddStudio.Services;

namespace GddStudio.ViewModels;

/// <summary>
/// Navigation, projects, the document list, pipeline progress, network sharing and updates.
/// The rich-text editing itself lives in the DocumentEditor view.
/// </summary>
public partial class MainViewModel : ObservableObject
{
    public const int DefaultPort = 8470;

    /// <summary>Fact sheet entries shown in the pipeline header, in this order.</summary>
    private static readonly string[] SummaryFacts = ["genre", "platforms", "modes", "business", "engine", "release"];

    private readonly Library _library;
    private readonly ShareServer _server;
    private readonly DialogService _dialogs;
    private string _returnView = "Documents";

    public MainViewModel(Library library, ShareServer server, DialogService dialogs)
    {
        _library = library;
        _server = server;
        _dialogs = dialogs;
        _author = library.GetSetting("author") ?? Environment.UserName;
        _port = int.TryParse(library.GetSetting("port"), out var p) ? p : DefaultPort;
        _autoUpdate = library.GetSetting("autoupdate") != "0";
        StageFilters = [new("", "All stages"), .. Catalog.Stages.Select(s => new Option(s.Key, s.Name))];
        StatusFilters = [new("", "All statuses"), .. Catalog.Statuses.Select(s => new Option(s.ToString(), Catalog.StatusText(s)))];
        foreach (var project in library.GetProjects()) Projects.Add(project);
        var last = library.GetSetting("project");
        SelectedProject = Projects.FirstOrDefault(x => x.Id.ToString(CultureInfo.InvariantCulture) == last) ?? Projects.FirstOrDefault();
        SelectedTemplate = Catalog.Templates[0];
    }

    /// <summary>Set by the window: lets the editor save before the document is closed. False keeps it open.</summary>
    public Func<bool>? ConfirmCloseEditor { get; set; }

    public string LibraryPath => _library.FilePath;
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
    [ObservableProperty] private string _shareSummary = "Not shared on the network";

    [ObservableProperty] private bool _autoUpdate;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasUpdate))] private UpdateInfo? _update;
    public bool HasUpdate => Update is not null;
    [ObservableProperty] private string _updateStatus = "";
    [ObservableProperty] private bool _updating;

    partial void OnSelectedProjectChanged(Project? value)
    {
        _library.SetSetting("project", value?.Id.ToString(CultureInfo.InvariantCulture) ?? "");
        Refresh();
    }

    partial void OnSearchChanged(string value) => RefreshDocuments();
    partial void OnStageFilterChanged(string value) => RefreshDocuments();
    partial void OnStatusFilterChanged(string value) => RefreshDocuments();
    partial void OnAuthorChanged(string value) => _library.SetSetting("author", value);
    partial void OnAutoUpdateChanged(bool value) => _library.SetSetting("autoupdate", value ? "1" : "0");

    partial void OnPortChanged(int value)
    {
        _library.SetSetting("port", value.ToString(CultureInfo.InvariantCulture));
        if (SharingEnabled) _ = ApplySharingAsync();
    }

    partial void OnSharingEnabledChanged(bool value)
    {
        _library.SetSetting("sharing", value ? "1" : "0");
        _ = ApplySharingAsync();
    }

    /// <summary>Restores sharing if it was on when the app last closed.</summary>
    public void RestoreSharing() => SharingEnabled = _library.GetSetting("sharing") == "1";

    private async Task ApplySharingAsync()
    {
        ShareUrls.Clear();
        try
        {
            if (!SharingEnabled)
            {
                await _server.StopAsync();
                ShareStatus = "Sharing is off.";
                ShareSummary = "Not shared on the network";
                return;
            }
            if (Port is < 1024 or > 65535) throw new ArgumentOutOfRangeException(nameof(Port), "Choose a port between 1024 and 65535.");
            ShareStatus = "Starting…";
            await _server.StartAsync(Port);
            foreach (var url in ShareServer.LocalUrls(Port)) ShareUrls.Add(url);
            ShareStatus = $"Sharing on port {Port}. Collaborators on your network can open any of these addresses in a web browser:";
            ShareSummary = $"Shared on the network · port {Port}";
        }
        catch (Exception ex)
        {
            await _server.StopAsync();
            ShareStatus = $"Could not share on port {Port}: {ex.GetBaseException().Message}";
            ShareSummary = "Sharing failed: see Team sharing";
        }
    }

    public Task ShutdownAsync() => _server.StopAsync();

    // ---------- Lists ----------

    private void Refresh()
    {
        RefreshDocuments();
        RefreshPipeline();
    }

    private void RefreshDocuments()
    {
        Documents.Clear();
        if (SelectedProject is null) return;
        foreach (var d in _library.GetDocuments(SelectedProject.Id, Search))
            if ((StageFilter.Length == 0 || d.StageKey == StageFilter) && (StatusFilter.Length == 0 || d.Status.ToString() == StatusFilter))
                Documents.Add(d);
    }

    private void RefreshPipeline()
    {
        Pipeline.Clear();
        NextStep = null;
        if (SelectedProject is not { } project) return;
        var docs = _library.GetDocuments(project.Id, null); // newest first: the latest of each type wins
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
        if (EditingDocument?.ProjectId == project.Id)
        {
            EditingDocument = null;
            View = "Pipeline";
        }
        _library.DeleteProject(project.Id);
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
        _library.Save(doc);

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
        if (!_dialogs.Confirm("Delete document", $"Delete “{doc.Title}” permanently? This cannot be undone.")) return;
        _library.DeleteDocument(doc.Id);
        if (EditingDocument?.Id == doc.Id) EditingDocument = null;
        Refresh();
    }

    [RelayCommand]
    private void OpenUrl(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    [RelayCommand]
    private void CopyUrl(string url) => Clipboard.SetText(url);

    [RelayCommand]
    private void ShowLibraryFile() => Process.Start("explorer.exe", $"/select,\"{_library.FilePath}\"");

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
        if (View != "Editor") _returnView = View;
        EditingDocument = doc;
        View = "Editor";
    }

    private bool CanLeaveEditor() => EditingDocument is null || ConfirmCloseEditor?.Invoke() != false;

    public void SaveDocument(GddDocument doc)
    {
        _library.Save(doc);
        Refresh();
    }

    public void CloseEditor()
    {
        EditingDocument = null;
        View = _returnView;
    }
}
