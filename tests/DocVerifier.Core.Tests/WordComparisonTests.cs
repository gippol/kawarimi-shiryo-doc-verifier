using DocVerifier.Core.Comparison;
using DocVerifier.Core.Extractors;
using DocVerifier.Core.Models;

namespace DocVerifier.Core.Tests;

public sealed class WordComparisonTests
{
    private readonly WordExtractor _extractor = new();
    private readonly DocumentComparer _comparer = new();

    [Fact]
    public void ExactSameDocument_ReturnsExactMatch()
    {
        var bytes = TestDocuments.CreateWord(
            ["株式会社サンプルの提案書", "担当者: 山田太郎"],
            headerText: "社外秘",
            comment: ("山田太郎", "YT", "ここを確認"),
            tableRows: [["項目", "内容"], ["社名", "株式会社サンプル"]]);

        var orig = _extractor.Extract("doc.docx", bytes);
        var rest = _extractor.Extract("doc.docx", bytes);

        var res = _comparer.Compare(orig, rest);
        Assert.Equal(FileVerdict.ExactMatch, res.Verdict);
        Assert.Empty(res.Diffs);
    }

    [Fact]
    public void BodyAndTableMismatch_ReportsLevel1Errors()
    {
        var origBytes = TestDocuments.CreateWord(
            ["株式会社サンプルの提案書"],
            tableRows: [["項目", "内容"], ["担当者", "山田太郎"]]);
        var restBytes = TestDocuments.CreateWord(
            ["株式会社ダミーの提案書"],
            tableRows: [["項目", "内容"], ["担当者", "Person_001"]]);

        var res = _comparer.Compare(_extractor.Extract("doc.docx", origBytes), _extractor.Extract("doc.docx", restBytes));

        Assert.Equal(FileVerdict.Mismatch, res.Verdict);
        Assert.Contains(res.Diffs, d => d.Category == "ParagraphTextMismatch" && d.Severity == DiffSeverity.Error);
        Assert.Contains(res.Diffs, d => d.Location.Contains("表 1") && d.Severity == DiffSeverity.Error);
    }

    [Fact]
    public void ForcedMaskMetadata_IsExpectedInCompat_AndErrorInStrict()
    {
        var origBytes = TestDocuments.CreateWord(
            ["本文テキスト"],
            creator: "山田太郎",
            comment: ("山田太郎", "YT", "レビュー済み"));

        var restBytes = TestDocuments.CreateWord(
            ["本文テキスト"],
            creator: "Anonymous",
            comment: ("Anonymous", "AN", "レビュー済み"));

        var orig = _extractor.Extract("doc.docx", origBytes);
        var rest = _extractor.Extract("doc.docx", restBytes);

        var compat = _comparer.Compare(orig, rest, new VerifyOptions { Mode = VerificationMode.KawarimiCompat });
        Assert.Equal(FileVerdict.MatchedWithExpectedDiffs, compat.Verdict);
        Assert.Equal(0, compat.ErrorCount);
        Assert.True(compat.ExpectedDiffCount >= 4); // Creator, LastModifiedBy, Comment Author, Comment Initials

        var strict = _comparer.Compare(orig, rest, new VerifyOptions { Mode = VerificationMode.Strict });
        Assert.Equal(FileVerdict.Mismatch, strict.Verdict);
        Assert.True(strict.ErrorCount >= 4);
    }

    [Fact]
    public void RunSplitChangeWithSameText_IsReportedAsWarningDetail_AndFailsViaXmlPartCheck()
    {
        // KawarimiShiryo は Run の構成を変えないため、Run の分割・書式の変化は復元の異常として FAIL にする。
        // 構造化比較の RunFormatDiff（Warning）は、どこが変わったかの説明として残る。
        var origBytes = TestDocuments.CreateWord(["株式会社サンプル"], splitFirstParagraphRuns: true);
        var restBytes = TestDocuments.CreateWord(["株式会社サンプル"], splitFirstParagraphRuns: false);

        var orig = _extractor.Extract("doc.docx", origBytes);
        var rest = _extractor.Extract("doc.docx", restBytes);

        var result = _comparer.Compare(orig, rest, new VerifyOptions { FailOnWarning = false });
        Assert.Equal(FileVerdict.Mismatch, result.Verdict);
        Assert.Contains(result.Diffs, d => d.Category == "RunFormatDiff" && d.Severity == DiffSeverity.Warning);
        Assert.Contains(result.Diffs, d => d.Category == "XmlPartModified" && d.Location.EndsWith("word/document.xml") && d.Severity == DiffSeverity.Error);
    }

    [Fact]
    public void EmbeddedImageChanged_ReportsLevel0BinaryPartError()
    {
        var origBytes = TestDocuments.CreateWord(["図あり"], embeddedImageBytes: [1, 2, 3, 4]);
        var restBytes = TestDocuments.CreateWord(["図あり"], embeddedImageBytes: [1, 2, 3, 99]);

        var res = _comparer.Compare(_extractor.Extract("doc.docx", origBytes), _extractor.Extract("doc.docx", restBytes));

        Assert.Equal(FileVerdict.Mismatch, res.Verdict);
        Assert.Contains(res.Diffs, d => d.Level == DiffLevel.Level0Integrity && d.Category == "BinaryPartModified");
    }
}
