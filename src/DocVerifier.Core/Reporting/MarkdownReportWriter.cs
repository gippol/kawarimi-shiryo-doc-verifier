using System.Text;
using DocVerifier.Core.Models;

namespace DocVerifier.Core.Reporting;

public static class MarkdownReportWriter
{
    public static string Render(VerificationReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# 文書復元検証レポート");
        sb.AppendLine();
        sb.AppendLine($"- **結果**: {(report.Passed ? "✅ PASS（一致）" : "❌ FAIL（不一致あり）")}");
        sb.AppendLine($"- **日時**: {report.GeneratedAt:yyyy-MM-dd HH:mm:ss zzz}");
        sb.AppendLine($"- **モード**: `{report.Mode}`{(report.FailOnWarning ? "（Warning も失敗扱い）" : string.Empty)}");
        sb.AppendLine($"- **元対象**: `{report.OriginalTarget}`");
        sb.AppendLine($"- **復元対象**: `{report.RestoredTarget}`");
        sb.AppendLine();

        sb.AppendLine("## サマリー");
        sb.AppendLine();
        sb.AppendLine("| 項目 | 件数 |");
        sb.AppendLine("|---|---:|");
        sb.AppendLine($"| 対象ファイル数 | {report.TotalFiles} |");
        sb.AppendLine($"| 完全一致 (ExactMatch) | {report.ExactMatchCount} |");
        sb.AppendLine($"| 想定内差分のみで一致 (MatchedWithExpectedDiffs) | {report.MatchedWithExpectedCount} |");
        sb.AppendLine($"| 不一致 (Mismatch) | {report.MismatchCount} |");
        sb.AppendLine($"| 復元側に欠損 (MissingInRestored) | {report.MissingCount} |");
        sb.AppendLine($"| 復元側に余剰 (ExtraInRestored) | {report.ExtraCount} |");
        sb.AppendLine($"| 解析エラー (Error) | {report.ErrorFileCount} |");
        sb.AppendLine($"| KawarimiShiryo が出力しなかった (NotExportedByKawarimi) | {report.NotExportedCount} |");
        sb.AppendLine($"| 差分内訳（Error / Warning / Expected） | {report.TotalErrors} / {report.TotalWarnings} / {report.TotalExpectedDiffs} |");
        sb.AppendLine();

        sb.AppendLine("## ファイル一覧");
        sb.AppendLine();
        sb.AppendLine("| ファイル | 形式 | 判定 | Error | Warning | Expected |");
        sb.AppendLine("|---|---|---|---:|---:|---:|");
        foreach (var file in report.Files)
        {
            sb.AppendLine($"| `{EscapeCell(file.RelativePath)}` | {EscapeCell(file.Format)} | {VerdictLabel(file.Verdict)} | {file.ErrorCount} | {file.WarningCount} | {file.ExpectedDiffCount} |");
        }

        sb.AppendLine();

        var filesWithDiffs = report.Files.Where(f => f.Diffs.Count > 0).ToList();
        if (filesWithDiffs.Count > 0)
        {
            sb.AppendLine("## 差分詳細");
            sb.AppendLine();
            foreach (var file in filesWithDiffs)
            {
                sb.AppendLine($"### `{file.RelativePath}` ({VerdictLabel(file.Verdict)})");
                sb.AppendLine();
                sb.AppendLine("| 重要度 | レベル | 種別 | 場所 | 説明 | 元 | 復元後 |");
                sb.AppendLine("|---|---|---|---|---|---|---|");
                foreach (var d in file.Diffs)
                {
                    sb.AppendLine($"| {SeverityLabel(d.Severity)} | {LevelLabel(d.Level)} | `{d.Category}` | {EscapeCell(d.Location)} | {EscapeCell(d.Message)} | {FormatValue(d.OriginalValue)} | {FormatValue(d.RestoredValue)} |");
                }

                sb.AppendLine();
            }
        }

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

    private static string VerdictLabel(FileVerdict v) => v switch
    {
        FileVerdict.ExactMatch => "✅ 完全一致",
        FileVerdict.MatchedWithExpectedDiffs => "🟡 一致（想定内差分あり）",
        FileVerdict.Mismatch => "❌ 不一致",
        FileVerdict.MissingInRestored => "❌ 欠損",
        FileVerdict.ExtraInRestored => "❌ 余剰",
        FileVerdict.Error => "💥 エラー",
        FileVerdict.NotExportedByKawarimi => "⏭️ 出力対象外（KawarimiShiryo）",
        _ => v.ToString(),
    };

    private static string SeverityLabel(DiffSeverity s) => s switch
    {
        DiffSeverity.Error => "❌ Error",
        DiffSeverity.Warning => "⚠️ Warning",
        DiffSeverity.Expected => "ℹ️ Expected",
        _ => s.ToString(),
    };

    private static string LevelLabel(DiffLevel l) => l switch
    {
        DiffLevel.Level0Integrity => "L0:整合性",
        DiffLevel.Level1Content => "L1:内容",
        DiffLevel.Level2StructureAndStyle => "L2:構造/書式",
        _ => l.ToString(),
    };

    private static string FormatValue(string? value)
    {
        if (value is null)
        {
            return "-";
        }

        var clipped = value.Length > 200 ? value[..200] + "…" : value;
        return $"`{EscapeCell(clipped).Replace("`", "\\`")}`";
    }

    private static string EscapeCell(string value) =>
        value.Replace("|", "\\|").Replace("\r\n", "<br>").Replace("\n", "<br>").Replace("\r", "<br>");
}
