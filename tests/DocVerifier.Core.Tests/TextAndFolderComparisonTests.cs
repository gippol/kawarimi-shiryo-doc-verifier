using System.Text;
using DocVerifier.Core.Comparison;
using DocVerifier.Core.Models;
using DocVerifier.Core.Reporting;

namespace DocVerifier.Core.Tests;

public sealed class TextAndFolderComparisonTests
{
    static TextAndFolderComparisonTests()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    [Fact]
    public void TextEncodingAndLineEndingMismatch_AreDetectedAtLevel0()
    {
        var tempDir = CreateTempDir();
        try
        {
            var orig = Path.Combine(tempDir, "orig.txt");
            var rest = Path.Combine(tempDir, "rest.txt");

            File.WriteAllBytes(orig, Encoding.GetEncoding(932).GetBytes("社名: 株式会社サンプル\r\n担当: 山田太郎\r\n"));
            File.WriteAllBytes(rest, new UTF8Encoding(false).GetBytes("社名: 株式会社サンプル\n担当: 山田太郎\n"));

            var report = new FolderVerifier().Verify(orig, rest);
            Assert.False(report.Passed);
            var diffs = report.Files[0].Diffs;
            Assert.Contains(diffs, d => d.Level == DiffLevel.Level0Integrity && d.Category == "EncodingMismatch");
            Assert.Contains(diffs, d => d.Level == DiffLevel.Level0Integrity && d.Category == "LineEndingMismatch");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void CsvComparison_DetectsCellDiff_AndQuotingWarning()
    {
        var tempDir = CreateTempDir();
        try
        {
            var orig = Path.Combine(tempDir, "orig.csv");
            var rest = Path.Combine(tempDir, "rest.csv");

            File.WriteAllText(orig, "ID,氏名,会社\r\n1,\"山田太郎\",株式会社サンプル\r\n", new UTF8Encoding(false));
            File.WriteAllText(rest, "ID,氏名,会社\r\n1,山田太郎,Company_001\r\n", new UTF8Encoding(false));

            var report = new FolderVerifier().Verify(orig, rest);
            Assert.False(report.Passed);
            var diffs = report.Files[0].Diffs;
            Assert.Contains(diffs, d => d.Category == "CsvQuotingDiff" && d.Severity == DiffSeverity.Warning && d.Location == "2行2列");
            Assert.Contains(diffs, d => d.Category == "CsvCellMismatch" && d.Severity == DiffSeverity.Error && d.Location == "2行3列");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void FolderVerification_HandlesMissingExtraIgnoreAndGeneratesAllReports()
    {
        var tempDir = CreateTempDir();
        try
        {
            var origDir = Path.Combine(tempDir, "orig");
            var restDir = Path.Combine(tempDir, "rest");
            Directory.CreateDirectory(origDir);
            Directory.CreateDirectory(restDir);

            File.WriteAllBytes(Path.Combine(origDir, "ok.docx"), TestDocuments.CreateWord(["一致テスト"], creator: "山田太郎"));
            File.WriteAllBytes(Path.Combine(restDir, "ok.docx"), TestDocuments.CreateWord(["一致テスト"], creator: "Anonymous"));

            File.WriteAllText(Path.Combine(origDir, "missing.txt"), "元のみ");
            File.WriteAllText(Path.Combine(restDir, "extra.txt"), "復元のみ");
            File.WriteAllText(Path.Combine(origDir, "ignored.log"), "ログA");
            File.WriteAllText(Path.Combine(restDir, "ignored.log"), "ログB");

            // Office 一時ファイルは無視される
            File.WriteAllText(Path.Combine(origDir, "~$ok.docx"), "lock");

            var report = new FolderVerifier().Verify(origDir, restDir, new VerifyOptions
            {
                Mode = VerificationMode.KawarimiCompat,
                IgnorePatterns = ["*.log"],
            });

            Assert.False(report.Passed);
            Assert.Equal(3, report.TotalFiles); // ok.docx, missing.txt, extra.txt
            Assert.Equal(1, report.MatchedWithExpectedCount);
            Assert.Equal(1, report.MissingCount);
            Assert.Equal(1, report.ExtraCount);

            var mdPath = Path.Combine(tempDir, "out", "report.md");
            var htmlPath = Path.Combine(tempDir, "out", "report.html");
            var jsonPath = Path.Combine(tempDir, "out", "report.json");
            var dumpDir = Path.Combine(tempDir, "out", "normalized");

            MarkdownReportWriter.Write(report, mdPath);
            HtmlReportWriter.Write(report, htmlPath);
            JsonReportWriter.WriteReport(report, jsonPath);
            JsonReportWriter.DumpNormalizedSnapshots(report, dumpDir);

            Assert.True(File.Exists(mdPath));
            Assert.True(File.Exists(htmlPath));
            Assert.True(File.Exists(jsonPath));
            Assert.True(File.Exists(Path.Combine(dumpDir, "original", "ok.docx.json")));
            Assert.True(File.Exists(Path.Combine(dumpDir, "restored", "ok.docx.json")));
            Assert.Contains("ForcedMaskMetadata", File.ReadAllText(mdPath));
            Assert.Contains("文書復元検証レポート", File.ReadAllText(htmlPath));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static string CreateTempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), "DocVerifierTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
