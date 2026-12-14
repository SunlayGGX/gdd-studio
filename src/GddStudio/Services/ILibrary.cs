using System.IO;
using GddStudio.Models;

namespace GddStudio.Services;

/// <summary>
/// The projects and documents the app works on: a library file (<see cref="Library"/>, on this computer or in a
/// shared folder) or a teammate's library reached over the network (<see cref="RemoteLibrary"/>).
/// <paramref name="session"/> arguments name the app instance that holds document locks: one per running app.
/// </summary>
public interface ILibrary
{
    /// <summary>Where it lives, for people: a file path or "the team library on ALEX-PC".</summary>
    string Location { get; }

    /// <summary>Grows with every change any app makes, so others know when to reload.</summary>
    long Revision { get; }

    List<Project> GetProjects();
    Project AddProject(string name, IReadOnlyDictionary<string, string> facts);
    void UpdateProject(Project p);
    /// <summary>Deletes the project and its documents; refused while someone else edits one of them.</summary>
    void DeleteProject(long id, string session);

    /// <summary>Documents without content, newest first, with who else is editing each. Null project = all projects.</summary>
    List<GddDocument> GetDocuments(long? projectId, string? search, string session = "");
    GddDocument? GetDocument(long id);
    /// <summary>Inserts (Id == 0) or updates; refused while someone else edits the document.</summary>
    void Save(GddDocument d, string session);
    void DeleteDocument(long id, string session);

    /// <summary>Takes or renews the edit lock of a document. Null when this session holds it, else who does.</summary>
    string? TryLock(long documentId, string holder, string session);
    void Unlock(long documentId, string session);

    /// <summary>
    /// Stores a picture, video or other file in the library's folders, as it is (see <see cref="MediaFiles"/>).
    /// Returns its path in the library: the one asked for, or beside it when another file has that name.
    /// </summary>
    string SaveMedia(string path, Stream data);
    /// <summary>A file of the library. <see cref="FileNotFoundException"/> when it is not there (any more).</summary>
    Stream OpenMedia(string path);
    /// <summary>The file itself, to open it in another app or show it in Explorer. Null for a teammate's library.</summary>
    string? MediaFile(string path);
}

public static class Libraries
{
    /// <summary>
    /// Adds the projects and documents of one library to another. A project whose name the target already has is
    /// merged into it: its documents are added and its fact sheet fills the target's empty facts.
    /// </summary>
    public static void CopyProjects(ILibrary from, ILibrary to, string session)
    {
        var existing = to.GetProjects();
        foreach (var project in from.GetProjects())
        {
            var target = existing.FirstOrDefault(p => string.Equals(p.Name.Trim(), project.Name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (target is null) target = to.AddProject(project.Name, project.Facts);
            else
            {
                var facts = new Dictionary<string, string>(target.Facts);
                foreach (var (key, value) in project.Facts)
                    if (facts.GetValueOrDefault(key, "").Trim().Length == 0) facts[key] = value;
                to.UpdateProject(target with { Facts = facts });
            }
            foreach (var listed in from.GetDocuments(project.Id, null))
                if (from.GetDocument(listed.Id) is { } doc)
                {
                    CopyMedia(from, to, doc);
                    doc.Id = 0;
                    doc.ProjectId = target.Id;
                    to.Save(doc, session);
                }
        }
    }

    /// <summary>Copies the files a document shows to another library; a file that takes another name there is renamed in the document.</summary>
    private static void CopyMedia(ILibrary from, ILibrary to, GddDocument doc)
    {
        var renames = new Dictionary<string, string>();
        foreach (var path in MediaFiles.PathsIn(doc.Html))
        {
            try
            {
                using var data = from.OpenMedia(path);
                if (to.SaveMedia(path, data) is var stored && stored != path) renames[path] = stored;
            }
            catch (FileNotFoundException) { } // already missing: the document shows it as missing there too
        }
        if (renames.Count > 0 && doc.Content is { } content) (doc.Content, doc.Html) = MediaFiles.Rename(content, doc.Html, renames);
    }
}

/// <summary>Someone else is editing the document (or one of the project's documents).</summary>
public sealed class DocumentLockedException(string message) : InvalidOperationException(message);
