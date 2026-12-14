using DocVerifier.Core.Models;

namespace DocVerifier.RoundTrip.Tests;

/// <summary>
/// KawarimiShiryo で実際に匿名化→復元したファイルを DocVerifier で検証する。
/// 場所ごとに 2 方向を確かめる:
/// - 正しく復元したら PASS（誤検知がない）
/// - 空の対応表で復元して機密語の場所にダミーが残ったら FAIL（見逃しがない）。
///   これは「KawarimiShiryo がその場所を書き換えている」ことと「DocVerifier がその場所を見ている」ことの両方の確認になる
/// </summary>
public sealed class RoundTripTests
{
    public static TheoryData<string> CaseNames => new(Fixtures.Cases.Keys);

    /// <summary>
    /// KawarimiShiryo 側の既知の不具合で、正しく復元できないケース（ケース名 → 期待する差分の種類と理由）。
    /// DocVerifier はこれを FAIL として検出できている。KawarimiShiryo を直したらテストが失敗するので、ここから消す。
    /// </summary>
    private static readonly Dictionary<string, (string Category, string Reason)> KnownKawarimiIssues = new()
    {
        // 例: ["Excel ヘッダー・フッター"] = ("HeaderFooterMismatch", "&C 直後のダミーが元に戻らない"),
        // （2026-12-15 に KawarimiShiryo の Restorer の境界判定を直して解消）
    };

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void CorrectRestore_Passes(string caseName)
    {
        using var harness = Prepare(caseName);
        var result = harness.Run();

        Assert.True(result.MappingCount > 0, "機密語が検出されていません（テストデータの誤り）。");

        if (KnownKawarimiIssues.TryGetValue(caseName, out var known))
        {
            Assert.False(result.Report.Passed,
                $"既知の不具合（{known.Reason}）が解消されたようです。KnownKawarimiIssues から外してください。\n" + result.Describe());
            Assert.Contains(result.Report.Files.SelectMany(f => f.Diffs), d => d.Category == known.Category);
            return;
        }

        Assert.True(result.Report.Passed, result.Describe());
    }

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void FailedRestore_Fails(string caseName)
    {
        using var harness = Prepare(caseName);
        var result = harness.Run(restoreWithMapping: false);

        Assert.False(result.Report.Passed, "ダミーが残ったままなのに PASS になりました。\n" + result.Describe());
    }

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void CorrectRestore_FailsInStrictMode_OnlyWhereKawarimiChangesBySpec(string caseName)
    {
        // strict でも、仕様上の差分（強制匿名化・削除パーツ等）が無いファイルは PASS のはず。
        // ここでは「strict で FAIL なら、その原因は compat で Expected に分類されている」ことを確かめる
        using var harness = Prepare(caseName);
        var compat = harness.Run();
        var strictFiles = new DocVerifier.Core.Comparison.FolderVerifier()
            .Verify(harness.Input, compat.RestoredDirectory, new VerifyOptions { Mode = VerificationMode.Strict });

        if (!strictFiles.Passed)
        {
            Assert.True(compat.Report.TotalExpectedDiffs > 0, compat.Describe());
        }
    }

    /// <summary>
    /// 仕様上元に戻らない書き換えを含むケース → compat で出るはずの想定内差分（null は「正規化で打ち消すだけで項目は出ない」）。
    /// strict では必ず FAIL することも確かめる（＝KawarimiShiryo が実際に書き換えており、compat の PASS が正規化のおかげであること）。
    /// </summary>
    public static TheoryData<string, string?> SpecCases => new()
    {
        { "Word 個人情報の削除", "SanitizedPartRemoved" },
        { "Excel グラフ", "SanitizedPartRemoved" },
        { "Excel 共有文字列セル", "ExcelInlineStringConversion" },
        { "Excel シート名と数式", "ExcelFormulaSheetQuote" },
        { "Word コメント", "ForcedMaskMetadata" },
        { "PowerPoint コメント", "ForcedMaskMetadata" },
        { "Office プロパティ一式", "ForcedMaskMetadata" },
        { "Excel スレッド形式コメント", null },
        { "PowerPoint 新形式コメント", null },
        { "Word 変更履歴の挿入", null },
    };

    [Theory]
    [MemberData(nameof(SpecCases))]
    public void SpecTransformation_IsExpectedInCompat_AndFailsInStrict(string caseName, string? expectedCategory)
    {
        using var harness = Prepare(caseName);
        var compat = harness.Run();
        Assert.True(compat.Report.Passed, compat.Describe());
        if (expectedCategory is not null)
        {
            Assert.Contains(compat.Report.Files.SelectMany(f => f.Diffs),
                d => d.Category == expectedCategory && d.Severity == DiffSeverity.Expected);
        }

        var strict = new DocVerifier.Core.Comparison.FolderVerifier()
            .Verify(harness.Input, compat.RestoredDirectory, new VerifyOptions { Mode = VerificationMode.Strict });
        Assert.False(strict.Passed, "strict でも PASS しました（KawarimiShiryo が書き換えていない＝テストデータが仕様上の書き換えを再現できていない）。");
    }

    private static RoundTripHarness Prepare(string caseName)
    {
        var harness = new RoundTripHarness();
        var (fileName, create) = Fixtures.Cases[caseName];
        create(harness.In(fileName));
        return harness;
    }
}
