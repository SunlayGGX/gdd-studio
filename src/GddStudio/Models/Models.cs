using GddStudio.Knowledge;

namespace GddStudio.Models;

public enum DocStatus { Draft, InReview, Approved, Obsolete }

public sealed record Project(long Id, string Name, string Genre, string Platforms, string Description);

/// <summary>A document of the library. List queries leave <see cref="Content"/> null.</summary>
public sealed class GddDocument
{
    public long Id { get; set; }
    public long ProjectId { get; set; }
    public string ProjectName { get; set; } = "";
    public string Title { get; set; } = "";
    public string TemplateKey { get; set; } = "blank";
    public string StageKey { get; set; } = "concept";
    public DocStatus Status { get; set; }
    public string Author { get; set; } = "";
    public DateTime UpdatedUtc { get; set; }

    /// <summary>The editor's FlowDocument, as a XamlPackage (keeps images).</summary>
    public byte[]? Content { get; set; }
    /// <summary>HTML rendering, made at save time so the web viewer never touches WPF.</summary>
    public string Html { get; set; } = "";
    /// <summary>Plain text, for search.</summary>
    public string Plain { get; set; } = "";

    public string TypeName => Catalog.Template(TemplateKey).Name;
    public string StageName => Catalog.Stage(StageKey).Name;
    public string StatusText => Catalog.StatusText(Status);
    public string Updated => UpdatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
}

/// <summary>A document a pipeline stage expects, and the project's latest document of that type if any.</summary>
public sealed record Deliverable(Template Template, GddDocument? Doc)
{
    public string StatusText => Doc?.StatusText ?? "Missing";
    public string ActionText => Doc is null ? "Create" : "Open";
}

public sealed record StageProgress(int Number, Stage Stage, IReadOnlyList<Deliverable> Deliverables)
{
    public string Progress =>
        $"{Deliverables.Count(d => d.Doc?.Status == DocStatus.Approved)} of {Deliverables.Count} approved";
}

public sealed record Option(string Key, string Name);
