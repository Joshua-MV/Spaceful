using System.Globalization;
using System.Net;
using System.Text;
using Spaceful.Core.Analysis;
using Spaceful.Core.FileSystem;
using Spaceful.Core.Formatting;

namespace Spaceful.Core.Reports;

/// <summary>
/// Exports analysis results to files the user chooses. Reports are written locally only.
/// CSV cells are protected against formula injection and HTML output is fully encoded,
/// because file names are attacker-controllable (e.g. a downloaded file named "=cmd|…").
/// </summary>
public static class ReportExporter
{
    public static string ToCsv(AnalysisResult result, int maxRows = 1000)
    {
        var sb = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;

        sb.AppendLine("Section,Name,Path,Bytes,Files,Last modified (UTC)");
        sb.AppendLine(Row("Summary", "Total", result.RootPath, result.TotalBytes.ToString(inv), result.FileCount.ToString(inv), result.CompletedUtc.ToString("u", inv)));

        foreach (var c in result.Categories)
        {
            sb.AppendLine(Row("Category", FileCategories.DisplayName(c.Category), string.Empty, c.Bytes.ToString(inv), c.Files.ToString(inv), string.Empty));
        }

        foreach (var folder in result.GetLargestFolders(maxRows))
        {
            sb.AppendLine(Row("Folder", folder.Name, folder.FullPath, folder.Size.ToString(inv), folder.FileCount.ToString(inv), string.Empty));
        }

        foreach (var file in result.LargestFiles.Take(maxRows))
        {
            sb.AppendLine(Row("File", file.Name, file.FullPath, file.Size.ToString(inv), "1", file.LastWriteUtc.ToString("u", inv)));
        }

        foreach (var ext in result.Extensions.Take(maxRows))
        {
            sb.AppendLine(Row("Extension", ext.Extension.Length == 0 ? "(none)" : ext.Extension, string.Empty, ext.Bytes.ToString(inv), ext.Files.ToString(inv), string.Empty));
        }

        return sb.ToString();
    }

    public static string ToHtml(AnalysisResult result, int maxRows = 200)
    {
        static string E(string s) => WebUtility.HtmlEncode(s);
        var sb = new StringBuilder();
        sb.Append("""
            <!doctype html><html lang="en"><head><meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'">
            <title>Spaceful storage report</title>
            <style>
            :root{color-scheme:light dark;--bg:#f7f6f4;--fg:#1e1d1b;--mute:#6b6862;--line:#e3e0dc;--accent:#3d7a68}
            @media (prefers-color-scheme:dark){:root{--bg:#1c1c1d;--fg:#ecebe8;--mute:#a19e98;--line:#333335;--accent:#7db8a3}}
            body{margin:0;background:var(--bg);color:var(--fg);font:14px/1.5 "Segoe UI Variable Text","Segoe UI",system-ui,sans-serif}
            main{max-width:960px;margin:0 auto;padding:40px 24px}
            h1{font:600 28px "Segoe UI Variable Display","Segoe UI",sans-serif;margin:0 0 4px}
            h2{font-size:16px;margin:36px 0 8px}
            .mute{color:var(--mute)} .stats{display:flex;gap:40px;flex-wrap:wrap;margin:24px 0}
            .stat b{display:block;font:600 22px "Segoe UI Variable Display","Segoe UI",sans-serif}
            table{width:100%;border-collapse:collapse} td,th{text-align:left;padding:6px 8px;border-bottom:1px solid var(--line);vertical-align:top}
            th{font-weight:600;color:var(--mute);font-size:12px} td.n{text-align:right;white-space:nowrap;font-variant-numeric:tabular-nums}
            td.p{word-break:break-all;color:var(--mute);font-size:12px}
            </style></head><body><main>
            """);
        sb.Append("<h1>Storage report</h1>");
        sb.Append(CultureInfo.InvariantCulture, $"<div class=\"mute\">{E(result.RootPath)} · {E(result.CompletedUtc.ToLocalTime().ToString("f", CultureInfo.CurrentCulture))}</div>");
        sb.Append("<div class=\"stats\">");
        sb.Append(CultureInfo.InvariantCulture, $"<div class=\"stat\"><b>{E(ByteSize.Format(result.TotalBytes))}</b><span class=\"mute\">Total size</span></div>");
        sb.Append(CultureInfo.InvariantCulture, $"<div class=\"stat\"><b>{result.FileCount:N0}</b><span class=\"mute\">Files</span></div>");
        sb.Append(CultureInfo.InvariantCulture, $"<div class=\"stat\"><b>{result.FolderCount:N0}</b><span class=\"mute\">Folders</span></div>");
        if (result.UnreadableFolderCount > 0)
        {
            sb.Append(CultureInfo.InvariantCulture, $"<div class=\"stat\"><b>{result.UnreadableFolderCount:N0}</b><span class=\"mute\">Folders not readable</span></div>");
        }

        sb.Append("</div>");

        sb.Append("<h2>By type</h2><table><tr><th>Category</th><th>Files</th><th>Size</th></tr>");
        foreach (var c in result.Categories.Where(c => c.Files > 0))
        {
            sb.Append(CultureInfo.InvariantCulture, $"<tr><td>{E(FileCategories.DisplayName(c.Category))}</td><td class=\"n\">{c.Files:N0}</td><td class=\"n\">{E(ByteSize.Format(c.Bytes))}</td></tr>");
        }

        sb.Append("</table><h2>Largest folders</h2><table><tr><th>Folder</th><th>Files</th><th>Size</th></tr>");
        foreach (var f in result.GetLargestFolders(maxRows))
        {
            sb.Append(CultureInfo.InvariantCulture, $"<tr><td>{E(f.Name)}<br><span class=\"mute\" style=\"font-size:12px;word-break:break-all\">{E(f.FullPath)}</span></td><td class=\"n\">{f.FileCount:N0}</td><td class=\"n\">{E(ByteSize.Format(f.Size))}</td></tr>");
        }

        sb.Append("</table><h2>Largest files</h2><table><tr><th>File</th><th>Modified</th><th>Size</th></tr>");
        foreach (var f in result.LargestFiles.Take(maxRows))
        {
            sb.Append(CultureInfo.InvariantCulture, $"<tr><td>{E(f.Name)}<br><span class=\"mute\" style=\"font-size:12px;word-break:break-all\">{E(f.FullPath)}</span></td><td class=\"n\">{E(f.LastWriteUtc.ToLocalTime().ToString("d", CultureInfo.CurrentCulture))}</td><td class=\"n\">{E(ByteSize.Format(f.Size))}</td></tr>");
        }

        sb.Append("</table><p class=\"mute\" style=\"margin-top:40px;font-size:12px\">Generated locally by Spaceful. This report was not uploaded anywhere.</p></main></body></html>");
        return sb.ToString();
    }

    internal static string Row(params string[] cells) => string.Join(',', cells.Select(Escape));

    /// <summary>RFC 4180 quoting plus neutralising of spreadsheet formula prefixes.</summary>
    internal static string Escape(string value)
    {
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            value = "'" + value;
        }

        if (value.IndexOfAny([',', '"', '\n', '\r']) >= 0)
        {
            return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        }

        return value;
    }
}
