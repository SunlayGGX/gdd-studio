using System.Net;
using System.Text;
using GddStudio.Knowledge;
using GddStudio.Models;

namespace GddStudio.Services;

/// <summary>HTML pages of the network viewer, also used for "Export as HTML".</summary>
public static class WebPages
{
    public static string Index(IReadOnlyList<GddDocument> docs, string? query)
    {
        var sb = new StringBuilder();
        Head(sb, "Team library");
        sb.Append("<header class=\"top\"><a class=\"brand\" href=\"/\">GDD Studio</a><span class=\"sub\">Team library · read-only</span>")
          .Append("<form action=\"/\" method=\"get\"><input type=\"search\" name=\"q\" placeholder=\"Search documents\" value=\"")
          .Append(E(query)).Append("\"></form></header><main>");

        if (docs.Count == 0)
            sb.Append("<p class=\"empty\">").Append(string.IsNullOrWhiteSpace(query) ? "No documents yet." : "No document matches this search.").Append("</p>");

        foreach (var project in docs.GroupBy(d => d.ProjectName).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            sb.Append("<section><h2>").Append(E(project.Key)).Append("</h2>");
            foreach (var stage in Catalog.Stages)
            {
                var inStage = project.Where(d => d.StageKey == stage.Key).ToList();
                if (inStage.Count == 0) continue;
                sb.Append("<h3>").Append(E(stage.Name)).Append("</h3><table class=\"docs\">");
                foreach (var d in inStage)
                    sb.Append("<tr><td><a href=\"/doc/").Append(d.Id).Append("\">").Append(E(d.Title)).Append("</a></td><td>")
                      .Append(E(d.TypeName)).Append("</td><td>").Append(Status(d)).Append("</td><td>")
                      .Append(E(d.Author)).Append("</td><td class=\"muted\">").Append(E(d.Updated)).Append("</td></tr>");
                sb.Append("</table>");
            }
            sb.Append("</section>");
        }
        sb.Append("</main><footer>Shared from ").Append(E(Environment.MachineName)).Append(" with GDD Studio</footer></body></html>");
        return sb.ToString();
    }

    /// <param name="standalone">True for an exported file: no link back to the library.</param>
    public static string Document(GddDocument d, bool standalone)
    {
        var sb = new StringBuilder();
        Head(sb, d.Title);
        if (!standalone)
            sb.Append("<header class=\"top\"><a class=\"brand\" href=\"/\">GDD Studio</a><a class=\"sub\" href=\"/\">← Team library</a></header>");
        sb.Append("<main class=\"doc\"><h1 class=\"title\">").Append(E(d.Title)).Append("</h1><p class=\"meta\">")
          .Append(E(d.ProjectName)).Append(" · ").Append(E(d.TypeName)).Append(" · ").Append(E(d.StageName)).Append(" · ")
          .Append(Status(d));
        if (d.Author.Length > 0) sb.Append(" · ").Append(E(d.Author));
        sb.Append(" · Updated ").Append(E(d.Updated)).Append("</p><article>").Append(d.Html).Append("</article></main></body></html>");
        return sb.ToString();
    }

    private static string Status(GddDocument d) =>
        $"<span class=\"status s-{d.Status.ToString().ToLowerInvariant()}\">{E(d.StatusText)}</span>";

    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");

    private static void Head(StringBuilder sb, string title) => sb
        .Append("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\">")
        .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><title>")
        .Append(E(title)).Append(" · GDD Studio</title><style>").Append(Css).Append("</style></head><body>");

    private const string Css = """
        :root{--ink:#1f1f24;--muted:#6b6b78;--line:#e4e4ea;--accent:#5b5fef;--bg:#f7f7fa}
        *{box-sizing:border-box}
        body{margin:0;font:15px/1.6 "Segoe UI",system-ui,-apple-system,sans-serif;color:var(--ink);background:var(--bg)}
        a{color:var(--accent);text-decoration:none}a:hover{text-decoration:underline}
        .top{display:flex;gap:16px;align-items:center;padding:14px 32px;background:#fff;border-bottom:1px solid var(--line)}
        .brand{font-weight:700;font-size:17px;color:var(--ink)}
        .sub{color:var(--muted)}
        .top form{margin-left:auto}
        input[type=search]{width:280px;padding:7px 12px;border:1px solid var(--line);border-radius:8px;font:inherit}
        main{max-width:1040px;margin:0 auto;padding:28px 32px 56px}
        section{background:#fff;border:1px solid var(--line);border-radius:12px;padding:8px 24px 20px;margin-bottom:24px}
        section h2{font-size:21px;margin:16px 0 4px}section h3{font-size:13px;text-transform:uppercase;letter-spacing:.06em;color:var(--muted);margin:18px 0 6px}
        table{border-collapse:collapse;width:100%}
        .docs{table-layout:fixed}.docs td{padding:8px 10px;border-top:1px solid var(--line);overflow:hidden;text-overflow:ellipsis}
        .docs td:nth-child(1){width:36%;font-weight:600}.docs td:nth-child(2){width:26%}.docs td:nth-child(3){width:13%}
        .docs td:nth-child(5){width:150px}
        .muted{color:var(--muted);white-space:nowrap}
        .status{display:inline-block;padding:1px 10px;border-radius:99px;font-size:12px;font-weight:600;background:#eee;color:#555}
        .s-draft{background:#fff4d6;color:#8a5a00}.s-inreview{background:#e0e8ff;color:#2f47b8}
        .s-approved{background:#dcf5e6;color:#17663a}.s-obsolete{background:#ececf0;color:#777}
        .empty{color:var(--muted);text-align:center;padding:48px}
        .doc{max-width:860px;background:#fff;border:1px solid var(--line);border-radius:12px;margin:28px auto;padding:48px 64px}
        .title{font-size:32px;margin:0 0 4px}.meta{color:var(--muted);margin:0 0 28px}
        article h1{font-size:29px}article h2{font-size:21px;margin:26px 0 6px}article h3{font-size:17px}
        article p{margin:0 0 10px}article li p{margin:0}
        article table{margin:8px 0 16px}article td{border:1px solid #c9c9d2;padding:5px 9px;vertical-align:top}
        article tr:first-child td{background:#f3f3f7;font-weight:600}
        article img,article video{max-width:100%;height:auto}article a img{cursor:zoom-in}
        article a.file{display:inline-block;margin:2px 0;padding:6px 12px;border:1px solid var(--line);border-radius:8px;font-size:14px}
        article table.pictures{table-layout:fixed}
        article table.pictures td{border:0;padding:6px;text-align:center;font-size:12px;color:var(--muted)}
        article table.pictures tr:first-child td{background:none;font-weight:400}
        article table.pictures img{width:100%}
        footer{text-align:center;color:var(--muted);font-size:13px;padding:0 0 32px}
        @media print{body{background:#fff}.top,footer{display:none}.doc{border:0;margin:0;padding:0}}
        """;
}
