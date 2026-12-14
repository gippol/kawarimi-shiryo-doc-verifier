using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocVerifier.Core.Comparison;
using DocVerifier.Core.Extractors;
using DocVerifier.Core.Models;
using Cust = DocumentFormat.OpenXml.CustomProperties;
using Ext = DocumentFormat.OpenXml.ExtendedProperties;
using VT = DocumentFormat.OpenXml.VariantTypes;
using W = DocumentFormat.OpenXml.Wordprocessing;
using WP = DocumentFormat.OpenXml.Drawing.Wordprocessing;

namespace DocVerifier.Core.Tests;

/// <summary>
/// 全 XML パーツの突き合わせ（最後の砦）のテスト。
/// 復元ファイルは KawarimiShiryo と同じく「元ファイルをその場で書き換えて」作る（リレーションシップ ID 等は保たれる）。
/// </summary>
public sealed class PackageCoverageTests
{
    private readonly WordExtractor _word = new();
    private readonly ExcelExtractor _excel = new();
    private readonly DocumentComparer _comparer = new();

    // --- 見逃しの防止: 構造化比較が見ていない場所の差分も FAIL にする ---

    [Fact]
    public void DeletedRevisionTextNotRestored_IsMismatch()
    {
        var orig = MutateWord(BaseWord(), d => Body(d).AppendChild(new W.Paragraph(
            new W.DeletedRun(new W.Run(new W.DeletedText("株式会社A社"))) { Id = "10", Author = "x" })));
        var rest = MutateWord(orig, d => Body(d).Descendants<W.DeletedText>().First().Text = "Company_001");

        AssertMismatchAt(Compare(_word, orig, rest), "word/document.xml");
    }

    [Fact]
    public void AltTextNotRestored_IsMismatch()
    {
        var orig = MutateWord(BaseWord(), d => Body(d).AppendChild(new W.Paragraph(new W.Run(new W.Drawing(
            new WP.Inline(new WP.DocProperties { Id = 1U, Name = "logo", Description = "A社ロゴ" }))))));
        var rest = MutateWord(orig, d => Body(d).Descendants<WP.DocProperties>().First().Description = "Company_001ロゴ");

        AssertMismatchAt(Compare(_word, orig, rest), "word/document.xml");
    }

    [Fact]
    public void CustomPropertyNotRestored_IsMismatch()
    {
        var orig = MutateWord(BaseWord(), d =>
        {
            var part = d.AddCustomFilePropertiesPart();
            part.Properties = new Cust.Properties(new Cust.CustomDocumentProperty(new VT.VTLPWSTR("A社"))
            {
                FormatId = "{D5CDD505-2E9C-101B-9397-08002B2CF9AE}",
                PropertyId = 2,
                Name = "顧客",
            });
        });
        var rest = MutateWord(orig, d =>
        {
            d.CustomFilePropertiesPart!.Properties!.Descendants<VT.VTLPWSTR>().First().Text = "Company_001";
            d.CustomFilePropertiesPart.Properties.Save();
        });

        AssertMismatchAt(Compare(_word, orig, rest), "docProps/custom.xml");
    }

    [Fact]
    public void HyperlinkBaseNotRestored_IsMismatch()
    {
        var orig = MutateWord(BaseWord(), d =>
            d.AddExtendedFilePropertiesPart().Properties = new Ext.Properties(new Ext.HyperlinkBase(@"\\a-corp\share")));
        var rest = MutateWord(orig, d =>
        {
            d.ExtendedFilePropertiesPart!.Properties!.HyperlinkBase!.Text = @"\\company-001\share";
            d.ExtendedFilePropertiesPart.Properties.Save();
        });

        AssertMismatchAt(Compare(_word, orig, rest), "docProps/app.xml");
    }

    [Fact]
    public void ChangeInUnmodeledPart_IsMismatch()
    {
        var orig = MutateWord(BaseWord(), d =>
            d.MainDocumentPart!.AddNewPart<StyleDefinitionsPart>("rIdStyles").Styles = new W.Styles(
                new W.Style(new W.StyleName { Val = "A社見出し" }) { StyleId = "a1", Type = W.StyleValues.Paragraph }));
        var rest = MutateWord(orig, d =>
        {
            var styles = d.MainDocumentPart!.StyleDefinitionsPart!.Styles!;
            styles.Descendants<W.StyleName>().First().Val = "Company_001見出し";
            styles.Save();
        });

        AssertMismatchAt(Compare(_word, orig, rest), "word/styles.xml");
    }

    // --- 誤検知の防止: KawarimiShiryo の仕様上元に戻らない変化は compat で想定内差分 ---

    [Fact]
    public void WordPersonalDataRemoval_IsExpectedInCompat_AndErrorInStrict()
    {
        var orig = MutateWord(BaseWord(), d =>
        {
            var thumbnail = d.AddThumbnailPart(ThumbnailPartType.Jpeg);
            thumbnail.FeedData(new MemoryStream([0xFF, 0xD8, 0xFF, 0xD9]));

            var people = d.MainDocumentPart!.AddNewPart<WordprocessingPeoplePart>("rIdPeople");
            people.FeedData(new MemoryStream(Encoding.UTF8.GetBytes(
                "<w15:people xmlns:w15=\"http://schemas.microsoft.com/office/word/2012/wordml\">" +
                "<w15:person w15:author=\"山田太郎\"><w15:presenceInfo w15:providerId=\"None\" w15:userId=\"山田太郎\"/></w15:person>" +
                "</w15:people>")));

            Body(d).AppendChild(new W.Paragraph(
                new W.InsertedRun(new W.Run(new W.Text("追記"))) { Id = "11", Author = "山田太郎" }));
        });

        // KawarimiShiryo の OfficeCommon.RemovePersonalData と WalkMetadata の強制匿名化を再現
        var rest = MutateWord(orig, d =>
        {
            d.DeletePart(d.ThumbnailPart!);
            d.MainDocumentPart!.DeletePart(d.MainDocumentPart.WordprocessingPeoplePart!);
            Body(d).Descendants<W.InsertedRun>().First().Author = "Anonymous";
            d.PackageProperties.Creator = "Anonymous";
            d.PackageProperties.LastModifiedBy = "Anonymous";
        });

        var compat = Compare(_word, orig, rest);
        Assert.True(compat.ErrorCount == 0, Describe(compat));
        Assert.Equal(FileVerdict.MatchedWithExpectedDiffs, compat.Verdict);
        Assert.True(compat.Diffs.Any(d => d.Category == "SanitizedPartRemoved" && d.Location.Contains("docProps/thumbnail.")), Describe(compat));
        Assert.Contains(compat.Diffs, d => d.Category == "SanitizedPartRemoved" && d.Location.EndsWith("people.xml"));

        var strict = Compare(_word, orig, rest, VerificationMode.Strict);
        Assert.Equal(FileVerdict.Mismatch, strict.Verdict);
    }

    [Fact]
    public void ExcelPersonListAnonymization_IsExpectedInCompat()
    {
        const string personsXml =
            "<personList xmlns=\"http://schemas.microsoft.com/office/spreadsheetml/2018/threadedcomments\">" +
            "<person displayName=\"{0}\" id=\"{{11111111-1111-1111-1111-111111111111}}\" userId=\"{0}\" providerId=\"{1}\"/></personList>";

        var baseBytes = TestDocuments.CreateExcel("Sheet1", new Dictionary<string, string> { ["A1"] = "値" });
        var orig = Mutate(baseBytes, b => SpreadsheetDocument.Open(b, true), d =>
            d.WorkbookPart!.AddNewPart<WorkbookPersonPart>("rIdPersons")
                .FeedData(new MemoryStream(Encoding.UTF8.GetBytes(string.Format(personsXml, "山田太郎", "AD")))));
        var rest = Mutate(orig, b => SpreadsheetDocument.Open(b, true), d =>
            d.WorkbookPart!.WorkbookPersonParts.First()
                .FeedData(new MemoryStream(Encoding.UTF8.GetBytes(string.Format(personsXml, "Anonymous", "None")))));

        var compat = Compare(_excel, orig, rest);
        Assert.True(compat.ErrorCount == 0, Describe(compat));

        var strict = Compare(_excel, orig, rest, VerificationMode.Strict);
        Assert.Equal(FileVerdict.Mismatch, strict.Verdict);
    }

    [Fact]
    public void ExactRoundTrip_IsExactMatch()
    {
        var orig = BaseWord();
        var rest = MutateWord(orig, _ => { });

        var result = Compare(_word, orig, rest, VerificationMode.Strict);
        Assert.True(result.Verdict == FileVerdict.ExactMatch, Describe(result));
    }

    // --- helpers ---

    private static byte[] BaseWord() => TestDocuments.CreateWord(["本文テキスト"]);

    private static W.Body Body(WordprocessingDocument d) => d.MainDocumentPart!.Document!.Body!;

    private static byte[] MutateWord(byte[] bytes, Action<WordprocessingDocument> mutate) =>
        Mutate(bytes, s => WordprocessingDocument.Open(s, true), mutate);

    private static byte[] Mutate<TDoc>(byte[] bytes, Func<Stream, TDoc> open, Action<TDoc> mutate)
        where TDoc : OpenXmlPackage
    {
        var ms = new MemoryStream();
        ms.Write(bytes);
        ms.Position = 0;
        using (var doc = open(ms))
        {
            mutate(doc);
        }

        return ms.ToArray();
    }

    private FileComparisonResult Compare(IDocumentExtractor extractor, byte[] orig, byte[] rest, VerificationMode mode = VerificationMode.KawarimiCompat)
    {
        var ext = extractor.Extensions.First();
        return _comparer.Compare(
            extractor.Extract("file" + ext, orig),
            extractor.Extract("file" + ext, rest),
            new VerifyOptions { Mode = mode });
    }

    private static void AssertMismatchAt(FileComparisonResult result, string partName)
    {
        Assert.Equal(FileVerdict.Mismatch, result.Verdict);
        Assert.Contains(result.Diffs, d =>
            d.Severity == DiffSeverity.Error && d.Category == "XmlPartModified" && d.Location == $"パッケージパーツ: {partName}");
    }

    private static string Describe(FileComparisonResult r) =>
        string.Join("\n", r.Diffs.Select(d => $"{d.Severity} {d.Category} {d.Location}\n  O: {d.OriginalValue}\n  R: {d.RestoredValue}"));
}
