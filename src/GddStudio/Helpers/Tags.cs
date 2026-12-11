namespace GddStudio.Helpers;

/// <summary>A tag list is stored as one comma-separated string, so it reads well when pasted into a document.</summary>
public static class Tags
{
    public static List<string> Split(string? text) =>
        (text ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .DistinctBy(t => t, StringComparer.OrdinalIgnoreCase).ToList();

    public static string Join(IEnumerable<string> tags) => string.Join(", ", tags);

    /// <summary>Suggestions not chosen yet that contain the query; those starting with it come first.</summary>
    public static List<string> Suggest(IEnumerable<string> all, string query, IEnumerable<string> chosen)
    {
        var q = query.Trim();
        var taken = new HashSet<string>(chosen, StringComparer.OrdinalIgnoreCase);
        return all.Where(s => !taken.Contains(s) && s.Contains(q, StringComparison.OrdinalIgnoreCase))
            .OrderBy(s => s.StartsWith(q, StringComparison.OrdinalIgnoreCase) ? 0 : 1) // stable: keeps list order within each rank
            .ToList();
    }

    /// <summary>The suggestion's spelling when the typed text matches one, else the typed text without commas.</summary>
    public static string Normalize(IEnumerable<string> all, string typed)
    {
        var t = typed.Replace(",", " ").Trim();
        return all.FirstOrDefault(s => s.Equals(t, StringComparison.OrdinalIgnoreCase)) ?? t;
    }
}
