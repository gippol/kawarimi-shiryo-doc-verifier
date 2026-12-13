using DocVerifier.Core.Comparison;
using DocVerifier.Core.Extractors;
using DocVerifier.Core.Models;

namespace DocVerifier.Core.Tests;

public sealed class PowerPointComparisonTests
{
    private readonly PowerPointExtractor _extractor = new();
    private readonly DocumentComparer _comparer = new();

    [Fact]
    public void MatchingSlideWithMaskedAuthor_PassesInCompatMode()
    {
        var origBytes = TestDocuments.CreatePowerPoint(
            "機密設計レビュー",
            "顧客: 株式会社サンプル",
            noteText: "発表者メモ: 山田太郎",
            hidden: true,
            creator: "山田太郎",
            comment: ("山田太郎", "YT", "修正不要"));

        var restBytes = TestDocuments.CreatePowerPoint(
            "機密設計レビュー",
            "顧客: 株式会社サンプル",
            noteText: "発表者メモ: 山田太郎",
            hidden: true,
            creator: "Anonymous",
            comment: ("Anonymous", "AN", "修正不要"));

        var res = _comparer.Compare(
            _extractor.Extract("deck.pptx", origBytes),
            _extractor.Extract("deck.pptx", restBytes),
            new VerifyOptions { Mode = VerificationMode.KawarimiCompat });

        Assert.Equal(FileVerdict.MatchedWithExpectedDiffs, res.Verdict);
        Assert.Equal(0, res.ErrorCount);
        Assert.Equal(3, res.ExpectedDiffCount); // Creator, CommentAuthor Name, Initials
    }

    [Fact]
    public void NotesOrHiddenStateMismatch_ReturnsMismatch()
    {
        var origBytes = TestDocuments.CreatePowerPoint("タイトル", "本文", noteText: "山田太郎", hidden: true);
        var restBytes = TestDocuments.CreatePowerPoint("タイトル", "本文", noteText: "Person_001", hidden: false);

        var res = _comparer.Compare(
            _extractor.Extract("deck.pptx", origBytes),
            _extractor.Extract("deck.pptx", restBytes));

        Assert.Equal(FileVerdict.Mismatch, res.Verdict);
        Assert.Contains(res.Diffs, d => d.Location.Contains("ノート") && d.Category == "SlideTextMismatch");
        Assert.Contains(res.Diffs, d => d.Category == "SlideHiddenStateMismatch");
    }
}
