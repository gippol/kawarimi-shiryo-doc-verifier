using DocVerifier.Core.Comparison;
using DocVerifier.Core.Models;
using KawarimiShiryo.Core.Catalog;
using KawarimiShiryo.Core.Detection;
using KawarimiShiryo.Core.Export;
using KawarimiShiryo.Core.Extraction;
using KawarimiShiryo.Core.Reporting;
using KawarimiShiryo.Core.Restore;

namespace DocVerifier.RoundTrip.Tests;

/// <summary>
/// 一時フォルダの input に置いたファイルを、KawarimiShiryo で匿名化（masked）→ 復元（restored）し、
/// DocVerifier で input と restored を比較する。
/// </summary>
internal sealed class RoundTripHarness : IDisposable
{
    /// <summary>検証用の機密語。辞書に登録して、どの場所にあっても必ず置き換わるようにする。</summary>
    public const string Secret = "鳳凰商事";

    public const string AuthorName = "山田太郎";

    public const string AuthorInitials = "YT";

    private static readonly Lazy<RuleSet> Rules = new(() =>
        RuleSetLoader.LoadFiles(Path.Combine(AppContext.BaseDirectory, "Rules", "default-rules.toml")));

    public RoundTripHarness()
    {
        Root = Path.Combine(Path.GetTempPath(), "docverifier-roundtrip", Guid.NewGuid().ToString("N"));
        Input = Directory.CreateDirectory(Path.Combine(Root, "input")).FullName;
    }

    public string Root { get; }

    public string Input { get; }

    public string In(string fileName) => Path.Combine(Input, fileName);

    /// <param name="restoreWithMapping">false のときは空の対応表で復元する（ダミーが残る＝復元失敗を再現する）。</param>
    /// <param name="useKawarimiReport">
    /// true のときは KawarimiShiryo が出力しないファイルを許し、アプリと同じ書き出しの記録（report-*.json）を作って DocVerifier に渡す。
    /// false のときは、KawarimiShiryo がファイルを外したらテストデータの誤りとして例外にする。
    /// </param>
    public RoundTripResult Run(bool restoreWithMapping = true, VerificationMode mode = VerificationMode.KawarimiCompat, bool useKawarimiReport = false)
    {
        var scan = new FileScanner().Scan(Input);
        if (scan.Skipped.Count > 0 && !useKawarimiReport)
        {
            throw new InvalidOperationException(
                "KawarimiShiryo がテスト用ファイルを読み込みませんでした: " +
                string.Join(", ", scan.Skipped.Select(s => $"{s.RelativePath} ({s.Reason}: {s.Detail})")));
        }

        var builder = new CatalogBuilder { Rules = Rules.Value, Dictionary = [new DictionaryTerm(Secret, SecretCategory.Company)] };
        var catalog = builder.Build(scan);

        var exporter = new Exporter(new Verifier(new FileScanner(), builder.CreateDetectors(), Rules.Value), Path.Combine(Root, "staging"));
        var session = exporter.Export(scan, catalog, Path.Combine(Root, "masked"));
        if (session.Skipped.Count > 0 && !useKawarimiReport)
        {
            throw new InvalidOperationException(
                "KawarimiShiryo が書き出しませんでした: " +
                string.Join(", ", session.Skipped.Select(s => $"{s.RelativePath} ({s.Reason}: {s.Detail})")));
        }

        // KawarimiShiryo 自身の検証で見つかったもの（残存の疑い等）は、ここでは確認済みとして先へ進める
        foreach (var finding in session.Findings)
        {
            finding.Acknowledged = true;
        }

        var masked = session.Commit();

        // アプリ（MainViewModel.Export.WriteReports）と同じく、確定後に書き出しの記録を作る
        string? reportPath = null;
        if (useKawarimiReport)
        {
            reportPath = Path.Combine(Root, "log", "report-test.json");
            Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
            File.WriteAllText(reportPath, ReportWriter.Manifest(session, scan.Skipped, scan.InputRoot));
        }

        // アプリ（MainViewModel.Export）と同じく、確定後に採用した値を対応表へ記録する
        catalog.RecordAcceptedToMapping();
        var restore = new Restorer(restoreWithMapping ? catalog.Mapping : new MappingTable())
            .RestoreFolder(masked, Path.Combine(Root, "restored"), new FileScanner());

        var report = new FolderVerifier().Verify(Input, restore.OutputDirectory, new VerifyOptions
        {
            Mode = mode,
            KawarimiSkipped = reportPath is null ? [] : KawarimiManifest.LoadSkipped(reportPath),
        });
        return new RoundTripResult(masked, restore.OutputDirectory, report, catalog.Mapping.Entries.Count, reportPath);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

internal sealed record RoundTripResult(string MaskedDirectory, string RestoredDirectory, VerificationReport Report, int MappingCount, string? KawarimiReportPath = null)
{
    public string Describe() =>
        string.Join("\n", Report.Files.SelectMany(f =>
            new[] { $"[{f.Verdict}] {f.RelativePath} {f.ErrorMessage}" }
                .Concat(f.Diffs.Select(d => $"  {d.Severity} {d.Category} @ {d.Location}\n    O: {d.OriginalValue}\n    R: {d.RestoredValue}"))));
}
