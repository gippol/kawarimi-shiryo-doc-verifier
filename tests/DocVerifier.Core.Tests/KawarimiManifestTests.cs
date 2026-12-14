using DocVerifier.Core.Comparison;
using DocVerifier.Core.Models;

namespace DocVerifier.Core.Tests;

public class KawarimiManifestTests
{
    private const string Manifest = """
        {
          "format": "kawarimi-export-manifest",
          "version": 1,
          "exported": [ { "sourcePath": "資料/メモ.txt", "outputPath": "資料/メモ.txt", "format": "テキスト" } ],
          "skipped": [
            { "relativePath": "資料\\図面.bin", "reason": "Unsupported", "reasonText": "対応していない形式", "detail": "" },
            { "relativePath": "マクロ.xlsm", "reason": "UnsafeContent", "reasonText": "マクロ・埋め込みファイルを含む", "detail": "vbaProject.bin" }
          ]
        }
        """;

    [Fact]
    public void ParseSkipped_ReadsSkippedFiles_WithSlashSeparators()
    {
        var skipped = KawarimiManifest.ParseSkipped(Manifest);

        Assert.Equal(2, skipped.Count);
        Assert.Equal("資料/図面.bin", skipped[0].RelativePath);
        Assert.Equal("Unsupported", skipped[0].Reason);
        Assert.Equal("vbaProject.bin", skipped[1].Detail);
    }

    [Theory]
    [InlineData("""{ "format": "something-else", "version": 1, "skipped": [] }""")]
    [InlineData("""{ "format": "kawarimi-export-manifest", "version": 99, "skipped": [] }""")]
    public void ParseSkipped_RejectsOtherFormatsAndVersions(string json)
    {
        Assert.Throws<InvalidDataException>(() => KawarimiManifest.ParseSkipped(json));
    }

    [Fact]
    public void LoadSkipped_ReportsUnreadableFileAsInvalidData()
    {
        var path = Path.Combine(Path.GetTempPath(), $"docverifier-manifest-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "書き出し日時: これは report-*.txt");
        try
        {
            Assert.Throws<InvalidDataException>(() => KawarimiManifest.LoadSkipped(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void FilesSkippedByKawarimi_AreExpectedInCompat_AndStillMissingInStrict()
    {
        var root = Path.Combine(Path.GetTempPath(), "docverifier-tests", Guid.NewGuid().ToString("N"));
        var orig = Directory.CreateDirectory(Path.Combine(root, "orig")).FullName;
        var rest = Directory.CreateDirectory(Path.Combine(root, "rest")).FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(orig, "資料"));
            Directory.CreateDirectory(Path.Combine(rest, "資料"));
            File.WriteAllText(Path.Combine(orig, "資料", "メモ.txt"), "本文");
            File.WriteAllText(Path.Combine(rest, "資料", "メモ.txt"), "本文");
            File.WriteAllBytes(Path.Combine(orig, "資料", "図面.bin"), [1, 2, 3]);
            File.WriteAllBytes(Path.Combine(orig, "マクロ.xlsm"), [4, 5, 6]);
            File.WriteAllText(Path.Combine(orig, "消えた.txt"), "記録に無い欠損");

            var skipped = KawarimiManifest.ParseSkipped(Manifest);

            var compat = new FolderVerifier().Verify(orig, rest, new VerifyOptions { KawarimiSkipped = skipped });
            Assert.Equal(2, compat.NotExportedCount);
            var drawing = Assert.Single(compat.Files, f => f.RelativePath == "資料/図面.bin");
            Assert.Equal(FileVerdict.NotExportedByKawarimi, drawing.Verdict);
            var diff = Assert.Single(drawing.Diffs);
            Assert.Equal(DiffSeverity.Expected, diff.Severity);
            Assert.Contains("対応していない形式", diff.Message);

            // 記録に無い欠損は、記録を渡しても FAIL のまま
            Assert.Equal(1, compat.MissingCount);
            Assert.False(compat.Passed);

            File.WriteAllText(Path.Combine(rest, "消えた.txt"), "記録に無い欠損");
            Assert.True(new FolderVerifier().Verify(orig, rest, new VerifyOptions { KawarimiSkipped = skipped }).Passed);

            // 記録を渡さなければ従来どおり欠損
            var without = new FolderVerifier().Verify(orig, rest);
            Assert.Equal(2, without.MissingCount);
            Assert.False(without.Passed);

            // strict では欠損のまま、理由を添える
            var strict = new FolderVerifier().Verify(orig, rest, new VerifyOptions { Mode = VerificationMode.Strict, KawarimiSkipped = skipped });
            Assert.Equal(2, strict.MissingCount);
            Assert.False(strict.Passed);
            Assert.Contains("マクロ・埋め込みファイルを含む", strict.Files.Single(f => f.RelativePath == "マクロ.xlsm").Diffs.Single().Message);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void FileSkippedByKawarimi_ButPresentInRestored_IsComparedNormally()
    {
        var root = Path.Combine(Path.GetTempPath(), "docverifier-tests", Guid.NewGuid().ToString("N"));
        var orig = Directory.CreateDirectory(Path.Combine(root, "orig")).FullName;
        var rest = Directory.CreateDirectory(Path.Combine(root, "rest")).FullName;
        try
        {
            File.WriteAllText(Path.Combine(orig, "マクロ.xlsm"), "元");
            File.WriteAllText(Path.Combine(rest, "マクロ.xlsm"), "別物");

            var report = new FolderVerifier().Verify(orig, rest, new VerifyOptions { KawarimiSkipped = KawarimiManifest.ParseSkipped(Manifest) });

            Assert.Equal(0, report.NotExportedCount);
            Assert.False(report.Passed);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
