using System.Net;
using System.Text;
using DocVerifier.Core.Models;

namespace DocVerifier.Core.Reporting;

public static class HtmlReportWriter
{
    public static string Render(VerificationReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine("<html lang=\"ja\">");
        sb.AppendLine("<head>");
        sb.AppendLine("  <meta charset=\"utf-8\">");
        sb.AppendLine("  <meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        sb.AppendLine("  <title>文書復元検証レポート</title>");
        sb.AppendLine("  <style>");
        sb.AppendLine(Css);
        sb.AppendLine("  </style>");
        sb.AppendLine("</head>");
        sb.AppendLine("<body>");
        sb.AppendLine("  <header>");
        sb.AppendLine($"    <h1>文書復元検証レポート <span class=\"badge {(report.Passed ? "pass" : "fail")}\">{(report.Passed ? "PASS" : "FAIL")}</span></h1>");
        sb.AppendLine($"    <div class=\"meta\">日時: {H(report.GeneratedAt.ToString("yyyy-MM-dd HH:mm:ss zzz"))} / モード: <code>{H(report.Mode.ToString())}</code>{(report.FailOnWarning ? " / FailOnWarning" : string.Empty)}</div>");
        sb.AppendLine($"    <div class=\"meta\">元対象: <code>{H(report.OriginalTarget)}</code></div>");
        sb.AppendLine($"    <div class=\"meta\">復元対象: <code>{H(report.RestoredTarget)}</code></div>");
        sb.AppendLine("  </header>");

        sb.AppendLine("  <section class=\"cards\">");
        Card(sb, "対象ファイル", report.TotalFiles.ToString(), "neutral");
        Card(sb, "完全一致", report.ExactMatchCount.ToString(), "ok");
        Card(sb, "想定内差分のみ", report.MatchedWithExpectedCount.ToString(), "expected");
        if (report.NotExportedCount > 0)
        {
            Card(sb, "Kawarimi が出力しなかった", report.NotExportedCount.ToString(), "expected");
        }

        Card(sb, "不一致 / 欠損 / 余剰", (report.MismatchCount + report.MissingCount + report.ExtraCount + report.ErrorFileCount).ToString(), report.Passed ? "ok" : "err");
        Card(sb, "Error", report.TotalErrors.ToString(), report.TotalErrors == 0 ? "ok" : "err");
        Card(sb, "Warning", report.TotalWarnings.ToString(), report.TotalWarnings == 0 ? "neutral" : "warn");
        Card(sb, "Expected", report.TotalExpectedDiffs.ToString(), "expected");
        sb.AppendLine("  </section>");

        sb.AppendLine("  <section>");
        sb.AppendLine("    <h2>ファイル一覧</h2>");
        sb.AppendLine("    <table>");
        sb.AppendLine("      <thead><tr><th>ファイル</th><th>形式</th><th>判定</th><th class=\"num\">Error</th><th class=\"num\">Warning</th><th class=\"num\">Expected</th></tr></thead>");
        sb.AppendLine("      <tbody>");
        var fileIndex = 0;
        foreach (var file in report.Files)
        {
            fileIndex++;
            var anchor = file.Diffs.Count > 0 ? $"<a href=\"#file-{fileIndex}\">{H(file.RelativePath)}</a>" : H(file.RelativePath);
            sb.AppendLine($"        <tr><td>{anchor}</td><td>{H(file.Format)}</td><td>{VerdictBadge(file.Verdict)}</td><td class=\"num\">{file.ErrorCount}</td><td class=\"num\">{file.WarningCount}</td><td class=\"num\">{file.ExpectedDiffCount}</td></tr>");
        }

        sb.AppendLine("      </tbody>");
        sb.AppendLine("    </table>");
        sb.AppendLine("  </section>");

        var filesWithDiffs = report.Files.Select((f, idx) => (File: f, Index: idx + 1)).Where(x => x.File.Diffs.Count > 0).ToList();
        if (filesWithDiffs.Count > 0)
        {
            sb.AppendLine("  <section>");
            sb.AppendLine("    <h2>差分詳細</h2>");
            sb.AppendLine("    <div class=\"filters\">");
            sb.AppendLine("      <button class=\"active\" onclick=\"filterDiffs('all', this)\">すべて表示</button>");
            sb.AppendLine("      <button onclick=\"filterDiffs('Error', this)\">Error のみ</button>");
            sb.AppendLine("      <button onclick=\"filterDiffs('Warning', this)\">Warning のみ</button>");
            sb.AppendLine("      <button onclick=\"filterDiffs('Expected', this)\">Expected のみ</button>");
            sb.AppendLine("    </div>");

            foreach (var (file, idx) in filesWithDiffs)
            {
                sb.AppendLine($"    <div class=\"file-block\" id=\"file-{idx}\">");
                sb.AppendLine($"      <h3>{H(file.RelativePath)} {VerdictBadge(file.Verdict)}</h3>");
                sb.AppendLine("      <table class=\"diff-table\">");
                sb.AppendLine("        <thead><tr><th>重要度</th><th>レベル</th><th>場所 / 種別</th><th>元（Original）</th><th>復元後（Restored）</th></tr></thead>");
                sb.AppendLine("        <tbody>");
                foreach (var d in file.Diffs)
                {
                    var (origHtml, restHtml) = HighlightDiff(d.OriginalValue, d.RestoredValue);
                    sb.AppendLine($"          <tr class=\"diff-row\" data-severity=\"{d.Severity}\">");
                    sb.AppendLine($"            <td>{SeverityBadge(d.Severity)}</td>");
                    sb.AppendLine($"            <td>{LevelText(d.Level)}</td>");
                    sb.AppendLine($"            <td><div><strong>{H(d.Location)}</strong></div><div class=\"sub\"><code>{H(d.Category)}</code> — {H(d.Message)}</div></td>");
                    sb.AppendLine($"            <td class=\"code\">{origHtml}</td>");
                    sb.AppendLine($"            <td class=\"code\">{restHtml}</td>");
                    sb.AppendLine("          </tr>");
                }

                sb.AppendLine("        </tbody>");
                sb.AppendLine("      </table>");
                sb.AppendLine("    </div>");
            }

            sb.AppendLine("  </section>");
        }

        sb.AppendLine("  <script>");
        sb.AppendLine("    function filterDiffs(sev, btn) {");
        sb.AppendLine("      document.querySelectorAll('.filters button').forEach(b => b.classList.remove('active'));");
        sb.AppendLine("      btn.classList.add('active');");
        sb.AppendLine("      document.querySelectorAll('.diff-row').forEach(row => {");
        sb.AppendLine("        row.style.display = (sev === 'all' || row.dataset.severity === sev) ? '' : 'none';");
        sb.AppendLine("      });");
        sb.AppendLine("    }");
        sb.AppendLine("  </script>");
        sb.AppendLine("</body>");
        sb.AppendLine("</html>");
        return sb.ToString();
    }

    public static void Write(VerificationReport report, string outputPath)
    {
        var full = Path.GetFullPath(outputPath);
        if (Path.GetDirectoryName(full) is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(full, Render(report), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static (string OrigHtml, string RestHtml) HighlightDiff(string? orig, string? rest)
    {
        if (orig is null && rest is null) return ("<span class=\"muted\">-</span>", "<span class=\"muted\">-</span>");
        if (orig is null) return ("<span class=\"muted\">(なし)</span>", $"<span class=\"ins\">{H(rest!)}</span>");
        if (rest is null) return ($"<span class=\"del\">{H(orig)}</span>", "<span class=\"muted\">(なし)</span>");

        var prefix = 0;
        var min = Math.Min(orig.Length, rest.Length);
        while (prefix < min && orig[prefix] == rest[prefix])
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < min - prefix && orig[orig.Length - 1 - suffix] == rest[rest.Length - 1 - suffix])
        {
            suffix++;
        }

        return (
            FormatSpan(orig, prefix, suffix, "del"),
            FormatSpan(rest, prefix, suffix, "ins"));

        static string FormatSpan(string s, int pre, int suf, string cssClass)
        {
            var head = pre > 0 ? H(s[..pre]) : string.Empty;
            var midLen = s.Length - pre - suf;
            var mid = midLen > 0 ? $"<span class=\"{cssClass}\">{H(s.Substring(pre, midLen))}</span>" : string.Empty;
            var tail = suf > 0 ? H(s[^suf..]) : string.Empty;
            var res = head + mid + tail;
            return res.Length == 0 ? "<span class=\"muted\">(空文字)</span>" : res;
        }
    }

    private static void Card(StringBuilder sb, string label, string value, string kind)
    {
        sb.AppendLine($"    <div class=\"card {kind}\"><div class=\"card-label\">{H(label)}</div><div class=\"card-val\">{H(value)}</div></div>");
    }

    private static string VerdictBadge(FileVerdict v) => v switch
    {
        FileVerdict.ExactMatch => "<span class=\"badge pass\">完全一致</span>",
        FileVerdict.MatchedWithExpectedDiffs => "<span class=\"badge expected\">想定内差分のみ</span>",
        FileVerdict.Mismatch => "<span class=\"badge fail\">不一致</span>",
        FileVerdict.MissingInRestored => "<span class=\"badge fail\">欠損</span>",
        FileVerdict.ExtraInRestored => "<span class=\"badge fail\">余剰</span>",
        FileVerdict.Error => "<span class=\"badge fail\">エラー</span>",
        FileVerdict.NotExportedByKawarimi => "<span class=\"badge expected\">出力対象外</span>",
        _ => H(v.ToString()),
    };

    private static string SeverityBadge(DiffSeverity s) => s switch
    {
        DiffSeverity.Error => "<span class=\"badge fail\">Error</span>",
        DiffSeverity.Warning => "<span class=\"badge warn\">Warning</span>",
        DiffSeverity.Expected => "<span class=\"badge expected\">Expected</span>",
        _ => H(s.ToString()),
    };

    private static string LevelText(DiffLevel l) => l switch
    {
        DiffLevel.Level0Integrity => "L0: 整合性",
        DiffLevel.Level1Content => "L1: 内容",
        DiffLevel.Level2StructureAndStyle => "L2: 構造/書式",
        _ => l.ToString(),
    };

    private static string H(string s) => WebUtility.HtmlEncode(s);

    private const string Css = """
        :root { color-scheme: light dark; font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", "Yu Gothic UI", sans-serif; }
        body { margin: 24px; max-width: 1400px; line-height: 1.5; color: #1f2328; background: #ffffff; }
        @media (prefers-color-scheme: dark) {
          body { color: #e6edf3; background: #0d1117; }
          table, th, td { border-color: #30363d !important; }
          th { background: #161b22 !important; }
          .card { background: #161b22 !important; border-color: #30363d !important; }
          .code { background: #161b22 !important; }
          .del { background: #5a1e23 !important; color: #ffdcd7 !important; }
          .ins { background: #1b4721 !important; color: #aff5b4 !important; }
        }
        header { margin-bottom: 20px; }
        h1 { margin: 0 0 8px 0; font-size: 1.6rem; display: flex; align-items: center; gap: 10px; }
        .meta { font-size: 0.9rem; color: #656d76; }
        .cards { display: grid; grid-template-columns: repeat(auto-fit, minmax(150px, 1fr)); gap: 12px; margin: 18px 0; }
        .card { border: 1px solid #d0d7de; border-radius: 8px; padding: 12px; background: #f6f8fa; }
        .card-label { font-size: 0.8rem; color: #656d76; }
        .card-val { font-size: 1.5rem; font-weight: 700; margin-top: 4px; }
        .card.ok .card-val { color: #1a7f37; }
        .card.err .card-val { color: #cf222e; }
        .card.warn .card-val { color: #9a6700; }
        .card.expected .card-val { color: #0969da; }
        table { width: 100%; border-collapse: collapse; margin: 12px 0 24px; font-size: 0.9rem; }
        th, td { border: 1px solid #d0d7de; padding: 8px 10px; text-align: left; vertical-align: top; }
        th { background: #f6f8fa; }
        .num { text-align: right; font-variant-numeric: tabular-nums; }
        .badge { display: inline-block; padding: 2px 8px; border-radius: 999px; font-size: 0.78rem; font-weight: 600; }
        .badge.pass { background: #dafbe1; color: #116329; }
        .badge.fail { background: #ffebe9; color: #82071e; }
        .badge.warn { background: #fff8c5; color: #633c01; }
        .badge.expected { background: #ddf4ff; color: #0550ae; }
        .sub { font-size: 0.82rem; color: #656d76; margin-top: 2px; }
        .code { font-family: ui-monospace, SFMono-Regular, Consolas, monospace; white-space: pre-wrap; word-break: break-all; background: #fafbfc; max-width: 420px; }
        .del { background: #ffcecb; color: #82071e; border-radius: 3px; padding: 0 2px; }
        .ins { background: #aceebb; color: #116329; border-radius: 3px; padding: 0 2px; }
        .muted { color: #8c959f; font-style: italic; }
        .filters { margin-bottom: 12px; display: flex; gap: 8px; flex-wrap: wrap; }
        .filters button { padding: 5px 12px; border: 1px solid #d0d7de; border-radius: 6px; cursor: pointer; background: transparent; color: inherit; }
        .filters button.active { background: #0969da; color: #fff; border-color: #0969da; }
        .file-block { margin-bottom: 24px; }
        """;
}
