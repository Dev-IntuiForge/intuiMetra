using System.Globalization;
using System.Net;

namespace IntuiMetra.Server.Automation;

/// <summary>A page for a group's intranet (M60): everything in one file, says when it was made, and reloads
/// itself every five minutes to pick up the next run's.</summary>
public static class WebPage
{
    public static void Table(TextWriter w, string title, IReadOnlyList<string> heads, IEnumerable<IReadOnlyList<string>> rows, IReadOnlyList<bool> numbers)
    {
        Start(w, title);
        w.Write("<div class=\"t\"><table><thead><tr>");
        for (var i = 0; i < heads.Count; i++) w.Write($"<th{(numbers[i] ? " class=\"n\"" : "")}>{E(heads[i])}</th>");
        w.WriteLine("</tr></thead><tbody>");
        foreach (var r in rows)
        {
            w.Write("<tr>");
            for (var i = 0; i < r.Count; i++) w.Write($"<td{(i < numbers.Count && numbers[i] ? " class=\"n\"" : "")}>{E(r[i])}</td>");
            w.WriteLine("</tr>");
        }
        w.WriteLine("</tbody></table></div></body></html>");
    }

    public static void Picture(TextWriter w, string title, byte[] png)
    {
        Start(w, title);
        w.WriteLine($"<img alt=\"{E(title)}\" src=\"data:image/png;base64,{Convert.ToBase64String(png)}\"></body></html>");
    }

    private static void Start(TextWriter w, string title) => w.WriteLine($$"""
        <!DOCTYPE html>
        <html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><meta http-equiv="refresh" content="300">
        <title>{{E(title)}}</title>
        <style>body{font:14px "Segoe UI",Arial,sans-serif;margin:20px;color:#1d2733}h1{font-size:20px;margin:0 0 2px}p{margin:0 0 14px;color:#667}img{max-width:100%;height:auto}
        .t{overflow-x:auto}table{border-collapse:collapse}th,td{padding:5px 10px;border-bottom:1px solid #dde2e7;text-align:left;white-space:nowrap}th{background:#f3f5f7;position:sticky;top:0}.n{text-align:right}</style></head>
        <body><h1>{{E(title)}}</h1><p>Updated {{E(DateTime.Now.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture))}}</p>
        """);

    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
}
