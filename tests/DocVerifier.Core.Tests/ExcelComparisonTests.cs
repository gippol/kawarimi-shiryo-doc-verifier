using DocVerifier.Core.Comparison;
using DocVerifier.Core.Extractors;
using DocVerifier.Core.Models;

namespace DocVerifier.Core.Tests;

public sealed class ExcelComparisonTests
{
    private readonly ExcelExtractor _extractor = new();
    private readonly DocumentComparer _comparer = new();

    [Fact]
    public void SharedStringToInlineString_WithSameValues_PassesInCompatMode()
    {
        var cells = new Dictionary<string, string>
        {
            ["A1"] = "社員番号",
            ["B1"] = "氏名",
            ["A2"] = "EMP-001",
            ["B2"] = "山田太郎",
        };

        var origBytes = TestDocuments.CreateExcel("社員一覧", cells, useInlineStrings: false, creator: "山田太郎");
        var restBytes = TestDocuments.CreateExcel("社員一覧", cells, useInlineStrings: true, creator: "Anonymous");

        var orig = _extractor.Extract("book.xlsx", origBytes);
        var rest = _extractor.Extract("book.xlsx", restBytes);

        var compat = _comparer.Compare(orig, rest, new VerifyOptions { Mode = VerificationMode.KawarimiCompat });
        Assert.Equal(FileVerdict.MatchedWithExpectedDiffs, compat.Verdict);
        Assert.Equal(0, compat.ErrorCount);
        Assert.Contains(compat.Diffs, d => d.Category == "ExcelInlineStringConversion" && d.Severity == DiffSeverity.Expected);
        Assert.Contains(compat.Diffs, d => d.Category == "ForcedMaskMetadata" && d.Severity == DiffSeverity.Expected);

        var strict = _comparer.Compare(orig, rest, new VerifyOptions { Mode = VerificationMode.Strict });
        Assert.Equal(FileVerdict.Mismatch, strict.Verdict);
    }

    [Fact]
    public void FormulaSheetQuoteChange_IsExpectedInCompat_AndValueDiffIsError()
    {
        var origBytes = TestDocuments.CreateExcel(
            "売上",
            new Dictionary<string, string> { ["A1"] = "株式会社サンプル" },
            formulas: new Dictionary<string, (string, string)> { ["B1"] = ("売上!A1", "株式会社サンプル") });

        var restQuoteOnly = TestDocuments.CreateExcel(
            "売上",
            new Dictionary<string, string> { ["A1"] = "株式会社サンプル" },
            formulas: new Dictionary<string, (string, string)> { ["B1"] = ("'売上'!A1", "株式会社サンプル") });

        var resCompat = _comparer.Compare(
            _extractor.Extract("book.xlsx", origBytes),
            _extractor.Extract("book.xlsx", restQuoteOnly),
            new VerifyOptions { Mode = VerificationMode.KawarimiCompat });

        Assert.Equal(FileVerdict.MatchedWithExpectedDiffs, resCompat.Verdict);
        Assert.Contains(resCompat.Diffs, d => d.Category == "ExcelFormulaSheetQuote" && d.Severity == DiffSeverity.Expected);

        var restBroken = TestDocuments.CreateExcel(
            "売上",
            new Dictionary<string, string> { ["A1"] = "Company_001" },
            formulas: new Dictionary<string, (string, string)> { ["B1"] = ("'売上'!A1", "Company_001") });

        var resBroken = _comparer.Compare(
            _extractor.Extract("book.xlsx", origBytes),
            _extractor.Extract("book.xlsx", restBroken));

        Assert.Equal(FileVerdict.Mismatch, resBroken.Verdict);
        Assert.Contains(resBroken.Diffs, d => d.Location == "売上!A1" && d.Category == "CellValueMismatch");
    }

    [Fact]
    public void HiddenSheetAndMergedCellsChange_AreDetected()
    {
        var cells = new Dictionary<string, string> { ["A1"] = "ヘッダー" };
        var origBytes = TestDocuments.CreateExcel("非表示", cells, sheetState: "hidden", mergedRanges: ["A1:B1"]);
        var restBytes = TestDocuments.CreateExcel("非表示", cells, sheetState: null, mergedRanges: null);

        var res = _comparer.Compare(_extractor.Extract("book.xlsx", origBytes), _extractor.Extract("book.xlsx", restBytes));

        Assert.Equal(FileVerdict.Mismatch, res.Verdict);
        Assert.Contains(res.Diffs, d => d.Category == "SheetStateMismatch");
        Assert.Contains(res.Diffs, d => d.Category == "MergedCellsMismatch");
    }
}
