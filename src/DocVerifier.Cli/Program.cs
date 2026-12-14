using System.Text;
using DocVerifier.Core.Comparison;
using DocVerifier.Core.Models;
using DocVerifier.Core.Reporting;

namespace DocVerifier.Cli;

internal static class Program
{
    private static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        if (!CliArgs.TryParse(args, out var parsed, out var parseError))
        {
            if (parseError is not null)
            {
                WriteColored(ConsoleColor.Red, $"エラー: {parseError}");
                Console.WriteLine();
            }

            PrintHelp();
            return parseError is null ? 0 : 2;
        }

        try
        {
            var verifier = new FolderVerifier();
            var options = new VerifyOptions
            {
                Mode = parsed.Mode,
                FailOnWarning = parsed.FailOnWarning,
                IgnorePatterns = parsed.IgnorePatterns,
                KawarimiSkipped = parsed.KawarimiReportPath is null ? [] : KawarimiManifest.LoadSkipped(parsed.KawarimiReportPath),
            };

            var report = verifier.Verify(parsed.OriginalPath, parsed.RestoredPath, options);

            PrintConsoleReport(report, parsed.Quiet);

            if (parsed.ReportMdPath is not null)
            {
                MarkdownReportWriter.Write(report, parsed.ReportMdPath);
                Console.WriteLine($"Markdown レポートを出力しました: {Path.GetFullPath(parsed.ReportMdPath)}");
            }

            if (parsed.ReportHtmlPath is not null)
            {
                HtmlReportWriter.Write(report, parsed.ReportHtmlPath);
                Console.WriteLine($"HTML レポートを出力しました: {Path.GetFullPath(parsed.ReportHtmlPath)}");
            }

            if (parsed.ReportJsonPath is not null)
            {
                JsonReportWriter.WriteReport(report, parsed.ReportJsonPath);
                Console.WriteLine($"JSON レポートを出力しました: {Path.GetFullPath(parsed.ReportJsonPath)}");
            }

            if (parsed.DumpNormalizedDir is not null)
            {
                JsonReportWriter.DumpNormalizedSnapshots(report, parsed.DumpNormalizedDir);
                Console.WriteLine($"正規化 JSON スナップショットを出力しました: {Path.GetFullPath(parsed.DumpNormalizedDir)}");
            }

            return report.Passed ? 0 : 1;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or ArgumentException or InvalidDataException)
        {
            WriteColored(ConsoleColor.Red, $"エラー: {ex.Message}");
            return 2;
        }
        catch (Exception ex)
        {
            WriteColored(ConsoleColor.Red, $"予期しないエラー: {ex}");
            return 2;
        }
    }

    private static void PrintConsoleReport(VerificationReport report, bool quiet)
    {
        Console.WriteLine("============================================================");
        Console.Write("結果: ");
        if (report.Passed)
        {
            WriteColored(ConsoleColor.Green, "PASS（一致）");
        }
        else
        {
            WriteColored(ConsoleColor.Red, "FAIL（不一致あり）");
        }

        Console.WriteLine($"モード  : {report.Mode}{(report.FailOnWarning ? " / FailOnWarning" : string.Empty)}");
        Console.WriteLine($"元対象  : {report.OriginalTarget}");
        Console.WriteLine($"復元対象: {report.RestoredTarget}");
        Console.WriteLine(
            $"ファイル: 計 {report.TotalFiles}（完全一致 {report.ExactMatchCount} / 想定内差分のみ {report.MatchedWithExpectedCount} / 不一致 {report.MismatchCount} / 欠損 {report.MissingCount} / 余剰 {report.ExtraCount} / エラー {report.ErrorFileCount}{(report.NotExportedCount > 0 ? $" / 出力対象外 {report.NotExportedCount}" : string.Empty)}）");
        Console.WriteLine($"差分件数: Error {report.TotalErrors} / Warning {report.TotalWarnings} / Expected {report.TotalExpectedDiffs}");
        Console.WriteLine("============================================================");

        if (quiet)
        {
            return;
        }

        foreach (var file in report.Files)
        {
            var (color, badge) = file.Verdict switch
            {
                FileVerdict.ExactMatch => (ConsoleColor.Green, "[EXACT]   "),
                FileVerdict.MatchedWithExpectedDiffs => (ConsoleColor.Cyan, "[EXPECTED]"),
                FileVerdict.Mismatch => (ConsoleColor.Red, "[MISMATCH]"),
                FileVerdict.MissingInRestored => (ConsoleColor.Red, "[MISSING] "),
                FileVerdict.ExtraInRestored => (ConsoleColor.Red, "[EXTRA]   "),
                FileVerdict.NotExportedByKawarimi => (ConsoleColor.Cyan, "[SKIPPED] "),
                _ => (ConsoleColor.Red, "[ERROR]   "),
            };

            WriteColored(color, $"{badge} {file.RelativePath} ({file.Format}) - E:{file.ErrorCount} W:{file.WarningCount} Exp:{file.ExpectedDiffCount}");

            foreach (var d in file.Diffs)
            {
                var sevColor = d.Severity switch
                {
                    DiffSeverity.Error => ConsoleColor.Red,
                    DiffSeverity.Warning => ConsoleColor.Yellow,
                    _ => ConsoleColor.DarkCyan,
                };

                var levelTag = d.Level switch
                {
                    DiffLevel.Level0Integrity => "L0",
                    DiffLevel.Level1Content => "L1",
                    _ => "L2",
                };

                WriteColored(sevColor, $"    - [{d.Severity}/{levelTag}] {d.Location} ({d.Category}): {d.Message}");
                if (d.OriginalValue is not null || d.RestoredValue is not null)
                {
                    Console.WriteLine($"        元  : {Clip(d.OriginalValue)}");
                    Console.WriteLine($"        復元: {Clip(d.RestoredValue)}");
                }
            }
        }
    }

    private static string Clip(string? value)
    {
        if (value is null) return "(なし)";
        var single = value.Replace("\r\n", "\\n").Replace("\n", "\\n").Replace("\r", "\\r");
        return single.Length > 140 ? single[..140] + "…" : single;
    }

    private static void WriteColored(ConsoleColor color, string line)
    {
        if (Console.IsOutputRedirected)
        {
            Console.WriteLine(line);
            return;
        }

        var prev = Console.ForegroundColor;
        Console.ForegroundColor = color;
        try
        {
            Console.WriteLine(line);
        }
        finally
        {
            Console.ForegroundColor = prev;
        }
    }

    private static void PrintHelp()
    {
        Console.WriteLine("""
            DocVerifier (doc-verify) - 匿名化→復元ドキュメントの内容一致検証ツール

            使い方:
              doc-verify <元ファイルまたはフォルダ> <復元ファイルまたはフォルダ> [オプション]

            オプション:
              --mode <compat|strict>     判定モード（既定: compat）
                                           compat: KawarimiShiryo の仕様上の想定内差分を Expected 扱い
                                           strict: すべての差分を厳格に Error / Warning 扱い
              --fail-on-warning          Warning（Run 分割や書式変化等）も失敗（終了コード 1）にする
              --report-md <path>         Markdown 差分レポートを出力
              --report-html <path>       HTML 差分レポートを出力（ブラウザ表示・色付き差分）
              --report-json <path>       JSON 検証レポートを出力
              --dump-normalized <dir>    元・復元それぞれの正規化 JSON を指定フォルダへ出力
              --ignore-glob <pattern>    フォルダ比較時に除外するパターン（複数回指定可）
              --kawarimi-report <path>   KawarimiShiryo の書き出しの記録（ログフォルダの report-*.json）。
                                           記録にある「出力しなかったファイル」が復元側に無いことを、
                                           compat では想定内とする（strict では欠損のまま。理由を併記）
              --quiet                    サマリーのみ表示
              -h, --help                 このヘルプを表示

            終了コード:
              0  一致（PASS）
              1  不一致またはファイル過不足あり（FAIL）
              2  引数エラー・対象パス不存在
            """);
    }

    private sealed class CliArgs
    {
        public string OriginalPath { get; private set; } = string.Empty;
        public string RestoredPath { get; private set; } = string.Empty;
        public VerificationMode Mode { get; private set; } = VerificationMode.KawarimiCompat;
        public bool FailOnWarning { get; private set; }
        public string? ReportMdPath { get; private set; }
        public string? ReportHtmlPath { get; private set; }
        public string? ReportJsonPath { get; private set; }
        public string? DumpNormalizedDir { get; private set; }
        public List<string> IgnorePatterns { get; } = [];
        public string? KawarimiReportPath { get; private set; }
        public bool Quiet { get; private set; }

        public static bool TryParse(string[] args, out CliArgs result, out string? error)
        {
            result = new CliArgs();
            error = null;

            if (args.Length == 0 || args.Any(a => a is "-h" or "--help" or "/?"))
            {
                return false;
            }

            var positional = new List<string>();
            for (var i = 0; i < args.Length; i++)
            {
                var arg = args[i];
                switch (arg)
                {
                    case "--mode":
                        if (!TryTakeValue(args, ref i, arg, out var modeStr, out error)) return false;
                        if (modeStr.Equals("compat", StringComparison.OrdinalIgnoreCase))
                        {
                            result.Mode = VerificationMode.KawarimiCompat;
                        }
                        else if (modeStr.Equals("strict", StringComparison.OrdinalIgnoreCase))
                        {
                            result.Mode = VerificationMode.Strict;
                        }
                        else
                        {
                            error = $"--mode は compat または strict を指定してください（指定値: {modeStr}）。";
                            return false;
                        }

                        break;

                    case "--fail-on-warning":
                        result.FailOnWarning = true;
                        break;

                    case "--report-md":
                        if (!TryTakeValue(args, ref i, arg, out var md, out error)) return false;
                        result.ReportMdPath = md;
                        break;

                    case "--report-html":
                        if (!TryTakeValue(args, ref i, arg, out var html, out error)) return false;
                        result.ReportHtmlPath = html;
                        break;

                    case "--report-json":
                        if (!TryTakeValue(args, ref i, arg, out var json, out error)) return false;
                        result.ReportJsonPath = json;
                        break;

                    case "--dump-normalized":
                        if (!TryTakeValue(args, ref i, arg, out var dump, out error)) return false;
                        result.DumpNormalizedDir = dump;
                        break;

                    case "--ignore-glob":
                        if (!TryTakeValue(args, ref i, arg, out var glob, out error)) return false;
                        result.IgnorePatterns.Add(glob);
                        break;

                    case "--kawarimi-report":
                        if (!TryTakeValue(args, ref i, arg, out var kawarimiReport, out error)) return false;
                        result.KawarimiReportPath = kawarimiReport;
                        break;

                    case "--quiet":
                        result.Quiet = true;
                        break;

                    default:
                        if (arg.StartsWith('-'))
                        {
                            error = $"不明なオプションです: {arg}";
                            return false;
                        }

                        positional.Add(arg);
                        break;
                }
            }

            if (positional.Count != 2)
            {
                error = "元ファイル/フォルダ と 復元ファイル/フォルダ の 2 つのパスを指定してください。";
                return false;
            }

            result.OriginalPath = positional[0];
            result.RestoredPath = positional[1];
            return true;
        }

        private static bool TryTakeValue(string[] args, ref int index, string option, out string value, out string? error)
        {
            if (index + 1 >= args.Length)
            {
                value = string.Empty;
                error = $"オプション {option} の値が指定されていません。";
                return false;
            }

            value = args[++index];
            error = null;
            return true;
        }
    }
}
