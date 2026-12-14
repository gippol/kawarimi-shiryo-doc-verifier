using KawarimiShiryo.Core.Extraction;

namespace DocVerifier.RoundTrip.Tests;

/// <summary>
/// KawarimiShiryo の書き換え先と、DocVerifier の往復テスト・正規化規則の突き合わせ。
/// KawarimiShiryo に書き換え先や仕様上の書き換えが増えた（減った）ら失敗し、何を追加すればよいかを示す。
/// </summary>
public sealed class WriteSiteCoverageTests
{
    /// <summary>
    /// 往復テストのケースが無い書き換え場所と、その理由。ここに書いたものはカバーしていないことを明示的に認めたもの。
    /// （ここに載せても、全 XML パーツ比較で差分自体は検出される。往復テストで確かめていない、という意味）
    /// </summary>
    private static readonly Dictionary<string, string> Uncovered = new(StringComparer.Ordinal)
    {
    };

    /// <summary>
    /// KawarimiShiryo の仕様上元に戻らない書き換え（ソースから読み取ったもの）→ DocVerifier 側の対応。
    /// KawarimiShiryo 側が変わってこの一覧と合わなくなったら、XmlPartNormalizer の規則・ExpectedDiffClassifier・
    /// 往復テストを見直してから、この一覧を更新する。
    /// </summary>
    private static readonly Dictionary<string, string> SpecSnapshot = new(StringComparer.Ordinal)
    {
        ["ExcelHandler.cs: ClearUnreferencedSharedStrings: sharedItems[i].RemoveAllChildren();"] = "XmlPartNormalizer: sst は compat で比較しない（中身はセル側で比較）",
        ["ExcelHandler.cs: ForcedMaskValue = OfficeCommon.AnonymousName"] = "XmlPartNormalizer: x:authors/x:author を [masked] ／ 構造化比較: ExpectedDiffClassifier.IsForcedMaskMetadata(CommentAuthor)",
        ["ExcelHandler.cs: RemovePhonetics: element.Remove();"] = "XmlPartNormalizer: x:is の rPh・phoneticPr を除去",
        ["ExcelHandler.cs: SharedStringSlots: cell.CellValue?.Remove();"] = "XmlPartNormalizer: t=\"s\" のセルを InlineString に展開 ／ 構造化比較: ExcelInlineStringConversion",
        ["ExcelHandler.cs: SharedStringSlots: cell.DataType = S.CellValues.InlineString;"] = "XmlPartNormalizer: t=\"s\" のセルを InlineString に展開 ／ 構造化比較: ExcelInlineStringConversion",
        ["ExcelHandler.cs: if (write) ApplySheetRenamesToFormulas()"] = "XmlPartNormalizer: x:f・x:definedName・c:f のシート名クォートを除去 ／ 構造化比較: ExcelFormulaSheetQuote",
        ["ExcelHandler.cs: if (write) ClearUnreferencedSharedStrings()"] = "XmlPartNormalizer: sst は compat で比較しない",
        ["OfficeCommon.cs: Property(\"会社名\") ForcedMaskValue = \"Company\""] = "XmlPartNormalizer: ep:Company を [masked] ／ 構造化比較: ForcedMaskMetadata",
        ["OfficeCommon.cs: Property(\"作成者\") ForcedMaskValue = AnonymousName"] = "XmlPartNormalizer: dc:creator を [masked] ／ 構造化比較: ForcedMaskMetadata",
        ["OfficeCommon.cs: Property(\"最終更新者\") ForcedMaskValue = AnonymousName"] = "XmlPartNormalizer: cp:lastModifiedBy を [masked] ／ 構造化比較: ForcedMaskMetadata",
        ["OfficeCommon.cs: Property(\"管理者\") ForcedMaskValue = string.Empty"] = "XmlPartNormalizer: ep:Manager を [masked] ／ 構造化比較: ForcedMaskMetadata",
        ["OfficeCommon.cs: RemovePersonalData AnonymizeWordAuthors()"] = "XmlPartNormalizer: w:author 属性を [masked]",
        ["OfficeCommon.cs: RemovePersonalData ChartPart"] = "PackageInspector.FindSanitizedParts（グラフの埋め込みブック）＋ c:externalData を除去",
        ["OfficeCommon.cs: RemovePersonalData MainDocumentPart"] = "PackageInspector.FindSanitizedParts（people.xml）",
        ["OfficeCommon.cs: RemovePersonalData PowerPointAuthorsPart"] = "XmlPartNormalizer: p188:author の name・initials・userId・providerId を [masked]",
        ["OfficeCommon.cs: RemovePersonalData ThumbnailPart"] = "PackageInspector.FindSanitizedParts（サムネイル）",
        ["OfficeCommon.cs: RemovePersonalData WorkbookPersonPart"] = "XmlPartNormalizer: x18tc:person の displayName・userId・providerId を [masked]",
        ["OfficeCommon.cs: RemovePersonalData author.Initials = \"AN\""] = "XmlPartNormalizer: p188:author/@initials を [masked]",
        ["OfficeCommon.cs: RemovePersonalData author.Name = AnonymousName"] = "XmlPartNormalizer: p188:author/@name を [masked]",
        ["OfficeCommon.cs: RemovePersonalData author.ProviderId = \"None\""] = "XmlPartNormalizer: p188:author/@providerId を [masked]",
        ["OfficeCommon.cs: RemovePersonalData author.UserId = AnonymousName"] = "XmlPartNormalizer: p188:author/@userId を [masked]",
        ["OfficeCommon.cs: RemovePersonalData person.DisplayName = AnonymousName"] = "XmlPartNormalizer: x18tc:person/@displayName を [masked]",
        ["OfficeCommon.cs: RemovePersonalData person.ProviderId = \"None\""] = "XmlPartNormalizer: x18tc:person/@providerId を [masked]",
        ["OfficeCommon.cs: RemovePersonalData person.UserId = AnonymousName"] = "XmlPartNormalizer: x18tc:person/@userId を [masked]",
        ["OfficeCommon.cs: RemovePersonalData: chart.DeletePart(embedded);"] = "PackageInspector.FindSanitizedParts ＋ .rels・[Content_Types].xml の参照を除去 → SanitizedPartRemoved",
        ["OfficeCommon.cs: RemovePersonalData: external.Remove();"] = "XmlPartNormalizer: c:externalData を除去",
        ["OfficeCommon.cs: RemovePersonalData: main.DeletePart(people);"] = "PackageInspector.FindSanitizedParts ＋ 参照の除去 → SanitizedPartRemoved",
        ["OfficeCommon.cs: RemovePersonalData: package.DeletePart(thumbnail);"] = "PackageInspector.FindSanitizedParts ＋ 参照の除去 → SanitizedPartRemoved",
        ["OfficeCommon.cs: if (write) RemovePersonalData()"] = "上記 RemovePersonalData の各項目",
        ["PowerPointHandler.cs: ForcedMaskValue = \"AN\""] = "XmlPartNormalizer: p:cmAuthor/@initials を [masked] ／ 構造化比較: ForcedMaskMetadata(CommentInitials)",
        ["PowerPointHandler.cs: ForcedMaskValue = OfficeCommon.AnonymousName"] = "XmlPartNormalizer: p:cmAuthor/@name を [masked] ／ 構造化比較: ForcedMaskMetadata(CommentAuthor)",
        ["WordHandler.cs: ForcedMaskValue = \"AN\""] = "XmlPartNormalizer: w:comment/@w:initials を [masked] ／ 構造化比較: ForcedMaskMetadata(CommentInitials)",
        ["WordHandler.cs: ForcedMaskValue = OfficeCommon.AnonymousName"] = "XmlPartNormalizer: w:author 属性を [masked] ／ 構造化比較: ForcedMaskMetadata(CommentAuthor)",
    };

    [Fact]
    public void EveryKawarimiLocationKind_IsCoveredByRoundTripCase()
    {
        var sites = KawarimiWriteSites.LocationSites();
        Assert.NotEmpty(sites);

        var coveredBy = sites.ToDictionary(s => s.Key, _ => new SortedSet<string>(StringComparer.Ordinal));
        var scanner = new FileScanner();

        foreach (var (caseName, (fileName, create)) in Fixtures.Cases)
        {
            using var harness = new RoundTripHarness();
            var path = harness.In(fileName);
            create(path);

            var handler = scanner.FindHandler(path) ?? throw new InvalidOperationException($"{caseName}: 対応するハンドラーがありません");
            var isOffice = handler is WordHandler or ExcelHandler or PowerPointHandler;
            var segments = handler.Extract(fileName, File.ReadAllBytes(path))
                .Where(s => s.Text.Contains(RoundTripHarness.Secret, StringComparison.Ordinal) ||
                            s.Text.Contains(RoundTripHarness.AuthorName, StringComparison.Ordinal) ||
                            s.Text == RoundTripHarness.AuthorInitials);

            foreach (var segment in segments)
            {
                foreach (var site in sites.Where(s => s.AppliesTo(handler.GetType().Name, isOffice) && s.Matches(segment.Location)))
                {
                    coveredBy[site.Key].Add(caseName);
                }
            }
        }

        var missing = sites.Where(s => coveredBy[s.Key].Count == 0 && !Uncovered.ContainsKey(s.Key)).Select(s => s.Key).ToList();
        var staleUncovered = Uncovered.Keys.Where(k => !coveredBy.ContainsKey(k) || coveredBy[k].Count > 0).ToList();

        Assert.True(missing.Count == 0 && staleUncovered.Count == 0,
            (missing.Count > 0
                ? "往復テストのケースが無い書き換え場所があります。Fixtures にケースを追加するか、Uncovered に理由を書いてください:\n  " +
                  string.Join("\n  ", missing) + "\n"
                : string.Empty) +
            (staleUncovered.Count > 0
                ? "Uncovered に古い項目があります（カバー済み、またはソースから無くなった）:\n  " + string.Join("\n  ", staleUncovered) + "\n"
                : string.Empty) +
            "\n現在の対応:\n  " + string.Join("\n  ", sites.Select(s => $"{s.Key} ← {string.Join(", ", coveredBy[s.Key])}")));
    }

    [Fact]
    public void KawarimiSpecTransformations_MatchSnapshot()
    {
        var actual = KawarimiWriteSites.SpecTransformations();
        Assert.NotEmpty(actual);

        var added = actual.Where(a => !SpecSnapshot.ContainsKey(a)).ToList();
        var removed = SpecSnapshot.Keys.Where(k => !actual.Contains(k)).ToList();

        Assert.True(added.Count == 0 && removed.Count == 0,
            "KawarimiShiryo の仕様上の書き換えが変わりました。DocVerifier の正規化規則（XmlPartNormalizer 等）と往復テストを見直し、SpecSnapshot を更新してください。\n" +
            (added.Count > 0 ? "追加:\n  " + string.Join("\n  ", added) + "\n" : string.Empty) +
            (removed.Count > 0 ? "削除:\n  " + string.Join("\n  ", removed) + "\n" : string.Empty));
    }
}
