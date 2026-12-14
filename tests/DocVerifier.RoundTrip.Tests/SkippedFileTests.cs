using System.Text;
using DocVerifier.Core.Models;

namespace DocVerifier.RoundTrip.Tests;

/// <summary>
/// KawarimiShiryo が出力しなかったファイル（未対応の形式・暗号化・壊れたファイル）が、
/// 書き出しの記録を渡せば compat では想定内になり、渡さなければ従来どおり欠損になることを、実際の KawarimiShiryo で確かめる。
/// </summary>
public sealed class SkippedFileTests
{
    /// <summary>出力されないファイル → KawarimiShiryo の外す理由（SkipReason）。</summary>
    private static readonly Dictionary<string, string> SkippedFiles = new()
    {
        ["図面/設計.bin"] = "Unsupported",
        ["暗号化.docx"] = "Encrypted",
        ["壊れた.xlsx"] = "ParseFailed",
    };

    private static RoundTripHarness Prepare()
    {
        var harness = new RoundTripHarness();
        Directory.CreateDirectory(harness.In("図面"));
        File.WriteAllText(harness.In("宛先.txt"), $"宛先: {RoundTripHarness.Secret}\r\n", new UTF8Encoding(false));
        File.WriteAllBytes(harness.In(Path.Combine("図面", "設計.bin")), [0, 1, 2, 3]);
        // OLE 複合ファイルの先頭（パスワード付き Office ファイルの形）
        File.WriteAllBytes(harness.In("暗号化.docx"), [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0, 0, 0, 0]);
        File.WriteAllText(harness.In("壊れた.xlsx"), "これは xlsx ではない");
        return harness;
    }

    [Fact]
    public void FilesKawarimiDidNotExport_AreExpectedInCompat_WithKawarimiReport()
    {
        using var harness = Prepare();
        var result = harness.Run(useKawarimiReport: true);

        Assert.True(result.Report.Passed, result.Describe());
        Assert.Equal(SkippedFiles.Count, result.Report.NotExportedCount);
        foreach (var (rel, reason) in SkippedFiles)
        {
            var file = Assert.Single(result.Report.Files, f => f.RelativePath == rel);
            Assert.Equal(FileVerdict.NotExportedByKawarimi, file.Verdict);
            Assert.Equal(reason, file.Diffs.Single().OriginalValue);
        }

        // 出力されたファイルは通常どおり比較されている
        Assert.Contains(result.Report.Files, f => f.RelativePath == "宛先.txt" && f.Verdict == FileVerdict.ExactMatch);
    }

    [Fact]
    public void FilesKawarimiDidNotExport_AreMissing_WithoutKawarimiReport_OrInStrict()
    {
        using var harness = Prepare();
        var strict = harness.Run(useKawarimiReport: true, mode: VerificationMode.Strict);
        Assert.False(strict.Report.Passed);
        Assert.Equal(SkippedFiles.Count, strict.Report.MissingCount);
        Assert.All(strict.Report.Files.Where(f => f.Verdict == FileVerdict.MissingInRestored),
            f => Assert.Contains("KawarimiShiryo が出力しなかったファイルです", f.Diffs.Single().Message));

        var withoutReport = new DocVerifier.Core.Comparison.FolderVerifier().Verify(harness.Input, strict.RestoredDirectory);
        Assert.False(withoutReport.Passed);
        Assert.Equal(SkippedFiles.Count, withoutReport.MissingCount);
    }

    [Fact]
    public void FileLostAfterExport_IsStillMissing_EvenWithKawarimiReport()
    {
        using var harness = Prepare();
        var result = harness.Run(useKawarimiReport: true);

        // 出力したはずのファイルが、復元の後で失われた
        File.Delete(Path.Combine(result.RestoredDirectory, "宛先.txt"));
        var report = new DocVerifier.Core.Comparison.FolderVerifier().Verify(harness.Input, result.RestoredDirectory, new VerifyOptions
        {
            KawarimiSkipped = DocVerifier.Core.Comparison.KawarimiManifest.LoadSkipped(result.KawarimiReportPath!),
        });

        Assert.False(report.Passed);
        Assert.Equal(FileVerdict.MissingInRestored, report.Files.Single(f => f.RelativePath == "宛先.txt").Verdict);
    }
}
