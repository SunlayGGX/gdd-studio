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
/// Navigation, projects, the document list, pipeline progress and network sharing.
/// The rich-text editing itself lives in the DocumentEditor view.
/// </summary>
public partial class MainViewModel : ObservableObject
{
    public const int DefaultPort = 8470;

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
        foreach (var project in library.GetProjects()) Projects.Add(project);
        var last = library.GetSetting("project");
        SelectedProject = Projects.FirstOrDefault(x => x.Id.ToString(CultureInfo.InvariantCulture) == last) ?? Projects.FirstOrDefault();
        SelectedTemplate = Catalog.Templates[0];
        StageFilters = [new("", "All stages"), .. Catalog.Stages.Select(s => new Option(s.Key, s.Name))];
    }

    /// <summary>Set by the window: asks the editor whether unsaved changes may be dropped.</summary>
    public Func<bool>? ConfirmCloseEditor { get; set; }

    public string LibraryPath => _library.FilePath;
    public IReadOnlyList<Template> Templates => Catalog.Templates;
    public IReadOnlyList<Stage> Stages => Catalog.Stages;
    public IReadOnlyList<DocStatus> Statuses => Catalog.Statuses;
    public IReadOnlyList<Option> StageFilters { get; }

    public ObservableCollection<Project> Projects { get; } = [];
    public ObservableCollection<GddDocument> Documents { get; } = [];
    public ObservableCollection<StageProgress> Pipeline { get; } = [];
    public ObservableCollection<string> ShareUrls { get; } = [];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasProject))] private Project? _selectedProject;
    public bool HasProject => SelectedProject is not null;

    /// <summary>Pipeline, Documents, Templates, Sharing or Editor.</summary>
    [ObservableProperty] private string _view = "Pipeline";
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _stageFilter = "";
    [ObservableProperty] private GddDocument? _selectedDocument;
    [ObservableProperty] private Template? _selectedTemplate;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsEditing))] private GddDocument? _editingDocument;
    public bool IsEditing => EditingDocument is not null;

    [ObservableProperty] private string _author;
    [ObservableProperty] private int _port;
    [ObservableProperty] private bool _sharingEnabled;
    [ObservableProperty] private string _shareStatus = "Sharing is off.";
    [ObservableProperty] private string _shareSummary = "Not shared on the network";

    partial void OnSelectedProjectChanged(Project? value)
    {
        _library.SetSetting("project", value?.Id.ToString(CultureInfo.InvariantCulture) ?? "");
        Refresh();
    }

    partial void OnSearchChanged(string value) => RefreshDocuments();
    partial void OnStageFilterChanged(string value) => RefreshDocuments();
    partial void OnAuthorChanged(string value) => _library.SetSetting("author", value);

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
            if (StageFilter.Length == 0 || d.StageKey == StageFilter) Documents.Add(d);
    }

    private void RefreshPipeline()
    {
        Pipeline.Clear();
        if (SelectedProject is null) return;
        var docs = _library.GetDocuments(SelectedProject.Id, null); // newest first: the latest of each type wins
        var number = 1;
        foreach (var stage in Catalog.Stages)
            Pipeline.Add(new StageProgress(number++, stage, Catalog.TemplatesFor(stage.Key)
                .Select(t => new Deliverable(t, docs.FirstOrDefault(d => d.TemplateKey == t.Key)))
                .ToList()));
    }

    // ---------- Commands ----------

    [RelayCommand]
    private void Navigate(string view) => View = view;

    [RelayCommand]
    private void NewProject()
    {
        var form = _dialogs.AskProject();
        if (form is null) return;
        var project = _library.AddProject(form.ProjectName.Trim(), form.Genre.Trim(), form.Platforms.Trim(), form.Description.Trim());
        Projects.Add(project);
        SelectedProject = project;
    }

    [RelayCommand]
    private void CreateDocument(Template? template)
    {
        template ??= SelectedTemplate;
        if (template is null) return;
        if (SelectedProject is null) NewProject();
        if (SelectedProject is null || !CanLeaveEditor()) return;

        var form = _dialogs.AskNewDocument(template, Author);
        if (form is null) return;
        var doc = new GddDocument
        {
            ProjectId = SelectedProject.Id,
            ProjectName = SelectedProject.Name,
            Title = form.DocumentTitle.Trim(),
            TemplateKey = template.Key,
            StageKey = form.StageKey,
            Status = DocStatus.Draft,
            Author = form.DocumentAuthor.Trim(),
        };
        DocFormat.Fill(doc, DocFormat.FromTemplate(template, form.Answers.Select(a => a.Answer).ToList()));
        _library.Save(doc);
        Refresh();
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
    private void OpenDeliverable(Deliverable item)
    {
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
