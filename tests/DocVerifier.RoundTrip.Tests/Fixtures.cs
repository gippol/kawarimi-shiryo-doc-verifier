using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using A = DocumentFormat.OpenXml.Drawing;
using Cust = DocumentFormat.OpenXml.CustomProperties;
using P = DocumentFormat.OpenXml.Presentation;
using S = DocumentFormat.OpenXml.Spreadsheet;
using V = DocumentFormat.OpenXml.Vml;
using VT = DocumentFormat.OpenXml.VariantTypes;
using W = DocumentFormat.OpenXml.Wordprocessing;
using WP = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using static DocVerifier.RoundTrip.Tests.RoundTripHarness;

namespace DocVerifier.RoundTrip.Tests;

/// <summary>
/// 機密語（<see cref="RoundTripHarness.Secret"/>）を「1 種類の場所だけ」に入れたテスト用ファイル。
/// 場所ごとに、正しく復元すれば PASS・復元に失敗すれば FAIL になることを確かめる。
/// </summary>
internal static class Fixtures
{
    public static readonly IReadOnlyDictionary<string, (string FileName, Action<string> Create)> Cases =
        new Dictionary<string, (string, Action<string>)>
        {
            // --- Word ---
            ["Word 本文"] = ("doc.docx", p => Docx(p, (_, body) => body.Append(Para($"{Secret}の資料")))),
            ["Word 英数字に挟まれた値"] = ("doc.docx", p => Docx(p, (_, body) => body.Append(Para($"第3{Secret}2024年度 ABC{Secret}XYZ")))),
            ["Word 表"] = ("doc.docx", p => Docx(p, (_, body) => body.Append(new W.Table(
                new W.TableRow(new W.TableCell(Para("会社")), new W.TableCell(Para(Secret))))))),
            ["Word ヘッダー"] = ("doc.docx", p => Docx(p, (d, body) =>
            {
                var header = d.MainDocumentPart!.AddNewPart<HeaderPart>("rIdHeader1");
                header.Header = new W.Header(Para($"{Secret} 社外秘"));
                body.Append(Para("本文"), new W.SectionProperties(new W.HeaderReference { Type = W.HeaderFooterValues.Default, Id = "rIdHeader1" }));
            })),
            ["Word 脚注"] = ("doc.docx", p => Docx(p, (d, body) =>
            {
                var notes = d.MainDocumentPart!.AddNewPart<FootnotesPart>("rIdFootnotes");
                notes.Footnotes = new W.Footnotes(new W.Footnote(Para($"出典: {Secret}")) { Id = 1 });
                body.Append(new W.Paragraph(new W.Run(new W.Text("本文")), new W.Run(new W.FootnoteReference { Id = 1 })));
            })),
            ["Word コメント"] = ("doc.docx", p => Docx(p, (d, body) =>
            {
                var comments = d.MainDocumentPart!.AddNewPart<WordprocessingCommentsPart>("rIdComments");
                comments.Comments = new W.Comments(new W.Comment(Para($"{Secret}に確認")) { Id = "1", Author = AuthorName, Initials = "YT" });
                body.Append(new W.Paragraph(
                    new W.CommentRangeStart { Id = "1" }, new W.Run(new W.Text("本文")), new W.CommentRangeEnd { Id = "1" },
                    new W.Run(new W.CommentReference { Id = "1" })));
            })),
            ["Word 変更履歴の削除文字"] = ("doc.docx", p => Docx(p, (_, body) => body.Append(new W.Paragraph(
                new W.Run(new W.Text("本文")),
                new W.DeletedRun(new W.Run(new W.DeletedText($"{Secret}向け"))) { Id = "1", Author = AuthorName }))))
            ,
            ["Word 変更履歴の挿入"] = ("doc.docx", p => Docx(p, (_, body) => body.Append(new W.Paragraph(
                new W.InsertedRun(new W.Run(new W.Text($"{Secret}向け"))) { Id = "1", Author = AuthorName })))),
            ["Word フィールドコード"] = ("doc.docx", p => Docx(p, (_, body) => body.Append(new W.Paragraph(
                new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.Begin }),
                new W.Run(new W.FieldCode($" HYPERLINK \"https://example.com/{Secret}/\" ") { Space = SpaceProcessingModeValues.Preserve }),
                new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.Separate }),
                new W.Run(new W.Text("リンク")),
                new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.End }))))),
            ["Word 代替テキスト"] = ("doc.docx", p => Docx(p, (_, body) => body.Append(new W.Paragraph(new W.Run(new W.Drawing(
                new WP.Inline(
                    new WP.Extent { Cx = 100, Cy = 100 },
                    new WP.DocProperties { Id = 1U, Name = "logo", Description = $"{Secret}のロゴ", Title = $"{Secret}" }))))))),
            ["Word テキストボックス"] = ("doc.docx", p => Docx(p, (_, body) => body.Append(new W.Paragraph(new W.Run(new W.Picture(
                new V.Shape(new V.TextBox(new W.TextBoxContent(Para($"{Secret} 御中")))) { Id = "tb1", Style = "width:100pt;height:50pt" })))))),
            ["Word カスタムプロパティ"] = ("doc.docx", p => Docx(p, (d, body) =>
            {
                body.Append(Para("本文"));
                d.AddCustomFilePropertiesPart().Properties = new Cust.Properties(
                    new Cust.CustomDocumentProperty(new VT.VTLPWSTR(Secret))
                    {
                        FormatId = "{D5CDD505-2E9C-101B-9397-08002B2CF9AE}",
                        PropertyId = 2,
                        Name = "顧客",
                    });
            })),
            ["Word タイトル"] = ("doc.docx", p => Docx(p, (d, body) =>
            {
                body.Append(Para("本文"));
                d.PackageProperties.Title = $"{Secret} 提案書";
            })),
            ["Word ハイパーリンク先"] = ("doc.docx", p => Docx(p, (d, body) =>
            {
                d.MainDocumentPart!.AddHyperlinkRelationship(new Uri($"https://example.com/{Secret}/page", UriKind.Absolute), true, "rIdLink1");
                body.Append(new W.Paragraph(new W.Hyperlink(new W.Run(new W.Text("リンク"))) { Id = "rIdLink1" }));
            })),
            ["Word 個人情報の削除"] = ("doc.docx", p => Docx(p, (d, body) =>
            {
                // 機密語は本文にも入れておく（空の対応表で復元したときに FAIL になることを確かめるため）
                body.Append(Para($"{Secret}の資料"));
                d.AddThumbnailPart(ThumbnailPartType.Jpeg).FeedData(new MemoryStream([0xFF, 0xD8, 0xFF, 0xD9]));
                d.MainDocumentPart!.AddNewPart<WordprocessingPeoplePart>("rIdPeople").FeedData(Utf8(
                    "<w15:people xmlns:w15=\"http://schemas.microsoft.com/office/word/2012/wordml\">" +
                    $"<w15:person w15:author=\"{AuthorName}\"><w15:presenceInfo w15:providerId=\"None\" w15:userId=\"{AuthorName}\"/></w15:person>" +
                    "</w15:people>"));
            })),

            // --- Excel ---
            ["Excel 共有文字列セル"] = ("book.xlsx", p => Xlsx(p, "一覧", ["顧客", Secret], useSharedStrings: true)),
            ["Excel インライン文字列セル"] = ("book.xlsx", p => Xlsx(p, "一覧", ["顧客", Secret], useSharedStrings: false)),
            ["Excel シート名と数式"] = ("book.xlsx", p => Xlsx(p, $"{Secret}", ["顧客", "値"], useSharedStrings: true, (wb, ws) =>
            {
                var row = ws.Worksheet!.GetFirstChild<S.SheetData>()!.Elements<S.Row>().First();
                row.Append(new S.Cell { CellReference = "C1", CellFormula = new S.CellFormula($"'{Secret}'!A1"), CellValue = new S.CellValue("顧客"), DataType = S.CellValues.String });
                wb.Workbook!.Append(new S.DefinedNames(new S.DefinedName($"'{Secret}'!$A$1:$B$1") { Name = "範囲" }));
            })),
            ["Excel コメント"] = ("book.xlsx", p => Xlsx(p, "一覧", ["顧客", "値"], useSharedStrings: true, (_, ws) =>
            {
                ws.AddNewPart<WorksheetCommentsPart>("rIdComments").Comments = new S.Comments(
                    new S.Authors(new S.Author(AuthorName)),
                    new S.CommentList(new S.Comment(new S.CommentText(new S.Text($"{Secret}に確認"))) { Reference = "A1", AuthorId = 0 }));
            })),
            ["Excel ヘッダー・フッター"] = ("book.xlsx", p => Xlsx(p, "一覧", ["顧客", "値"], useSharedStrings: true, (_, ws) =>
                ws.Worksheet!.Append(new S.HeaderFooter(new S.OddHeader($"&C{Secret} 社外秘"))))),
            ["Excel テーブルの列名"] = ("book.xlsx", p => Xlsx(p, "一覧", [Secret, "値"], useSharedStrings: true, (_, ws) =>
            {
                ws.AddNewPart<TableDefinitionPart>("rIdTable1").Table = new S.Table(
                    new S.AutoFilter { Reference = "A1:B2" },
                    new S.TableColumns(new S.TableColumn { Id = 1, Name = Secret }, new S.TableColumn { Id = 2, Name = "値" }) { Count = 2 },
                    new S.TableStyleInfo { Name = "TableStyleMedium2", ShowRowStripes = true })
                {
                    Id = 1, Name = "Table1", DisplayName = "Table1", Reference = "A1:B2",
                };
                ws.Worksheet!.Append(new S.TableParts(new S.TablePart { Id = "rIdTable1" }) { Count = 1 });
            })),
            ["Excel 数式の結果文字列"] = ("book.xlsx", p => Xlsx(p, "一覧", ["顧客", "値"], useSharedStrings: true, (_, ws) =>
            {
                var row = ws.Worksheet!.GetFirstChild<S.SheetData>()!.Elements<S.Row>().First();
                row.Append(new S.Cell { CellReference = "C1", CellFormula = new S.CellFormula("\"鳳凰\"&\"商事\""), CellValue = new S.CellValue(Secret), DataType = S.CellValues.String });
            })),

            // --- PowerPoint ---
            ["PowerPoint スライド本文"] = ("deck.pptx", p => Pptx(p, slideText: $"{Secret}御中")),
            ["PowerPoint ノート"] = ("deck.pptx", p => Pptx(p, slideText: "表紙", notesText: $"{Secret}向けに説明")),
            ["PowerPoint スライドマスター"] = ("deck.pptx", p => Pptx(p, slideText: "表紙", masterText: $"© {Secret}")),
            ["PowerPoint コメント"] = ("deck.pptx", p => Pptx(p, slideText: "表紙", commentText: $"{Secret}に確認")),
        };

    // --- Word ---

    private static void Docx(string path, Action<WordprocessingDocument, W.Body> build)
    {
        using var doc = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        doc.PackageProperties.Creator = AuthorName;
        doc.PackageProperties.LastModifiedBy = AuthorName;
        var main = doc.AddMainDocumentPart();
        main.Document = new W.Document(new W.Body());
        build(doc, main.Document.Body!);
        main.Document.Save();
    }

    private static W.Paragraph Para(string text) =>
        new(new W.Run(new W.Text(text) { Space = SpaceProcessingModeValues.Preserve }));

    // --- Excel ---

    private static void Xlsx(string path, string sheetName, string[] firstRow, bool useSharedStrings, Action<WorkbookPart, WorksheetPart>? extra = null)
    {
        using var doc = SpreadsheetDocument.Create(path, SpreadsheetDocumentType.Workbook);
        doc.PackageProperties.Creator = AuthorName;
        var wb = doc.AddWorkbookPart();
        wb.Workbook = new S.Workbook();
        var ws = wb.AddNewPart<WorksheetPart>("rIdSheet1");
        var sst = useSharedStrings ? wb.AddNewPart<SharedStringTablePart>("rIdSst") : null;
        if (sst is not null)
        {
            sst.SharedStringTable = new S.SharedStringTable();
        }

        var row = new S.Row { RowIndex = 1 };
        var col = 'A';
        foreach (var value in firstRow)
        {
            var cellRef = $"{col++}1";
            if (sst is not null)
            {
                sst.SharedStringTable!.Append(new S.SharedStringItem(new S.Text(value)));
                row.Append(new S.Cell
                {
                    CellReference = cellRef,
                    DataType = S.CellValues.SharedString,
                    CellValue = new S.CellValue((sst.SharedStringTable.ChildElements.Count - 1).ToString()),
                });
            }
            else
            {
                row.Append(new S.Cell { CellReference = cellRef, DataType = S.CellValues.InlineString, InlineString = new S.InlineString(new S.Text(value)) });
            }
        }

        ws.Worksheet = new S.Worksheet(new S.SheetData(row, new S.Row(new S.Cell { CellReference = "A2", CellValue = new S.CellValue("1") }) { RowIndex = 2 }));
        wb.Workbook.Append(new S.Sheets(new S.Sheet { Id = "rIdSheet1", SheetId = 1, Name = sheetName }));
        extra?.Invoke(wb, ws);
        ws.Worksheet.Save();
        wb.Workbook.Save();
    }

    // --- PowerPoint ---

    private static void Pptx(string path, string slideText, string? notesText = null, string? masterText = null, string? commentText = null)
    {
        using var doc = PresentationDocument.Create(path, PresentationDocumentType.Presentation);
        doc.PackageProperties.Creator = AuthorName;
        var pres = doc.AddPresentationPart();
        pres.Presentation = new P.Presentation(
            new P.SlideMasterIdList(new P.SlideMasterId { Id = 2147483648U, RelationshipId = "rIdMaster1" }),
            new P.SlideIdList(new P.SlideId { Id = 256U, RelationshipId = "rIdSlide1" }),
            new P.SlideSize { Cx = 9144000, Cy = 6858000 },
            new P.NotesSize { Cx = 6858000, Cy = 9144000 });

        var slide = pres.AddNewPart<SlidePart>("rIdSlide1");
        slide.Slide = new P.Slide(new P.CommonSlideData(Tree(TextShape(2, "タイトル", slideText))));

        var master = pres.AddNewPart<SlideMasterPart>("rIdMaster1");
        var layout = master.AddNewPart<SlideLayoutPart>("rIdLayout1");
        layout.SlideLayout = new P.SlideLayout(new P.CommonSlideData(Tree()));
        layout.AddPart(master, "rIdMaster1");
        slide.AddPart(layout, "rIdLayout1");
        master.SlideMaster = new P.SlideMaster(
            new P.CommonSlideData(masterText is null ? Tree() : Tree(TextShape(2, "フッター", masterText))),
            new P.ColorMap
            {
                Background1 = A.ColorSchemeIndexValues.Light1, Text1 = A.ColorSchemeIndexValues.Dark1,
                Background2 = A.ColorSchemeIndexValues.Light2, Text2 = A.ColorSchemeIndexValues.Dark2,
                Accent1 = A.ColorSchemeIndexValues.Accent1, Accent2 = A.ColorSchemeIndexValues.Accent2,
                Accent3 = A.ColorSchemeIndexValues.Accent3, Accent4 = A.ColorSchemeIndexValues.Accent4,
                Accent5 = A.ColorSchemeIndexValues.Accent5, Accent6 = A.ColorSchemeIndexValues.Accent6,
                Hyperlink = A.ColorSchemeIndexValues.Hyperlink, FollowedHyperlink = A.ColorSchemeIndexValues.FollowedHyperlink,
            },
            new P.SlideLayoutIdList(new P.SlideLayoutId { Id = 2147483649U, RelationshipId = "rIdLayout1" }));

        if (notesText is not null)
        {
            slide.AddNewPart<NotesSlidePart>("rIdNotes1").NotesSlide = new P.NotesSlide(new P.CommonSlideData(Tree(TextShape(2, "ノート", notesText))));
        }

        if (commentText is not null)
        {
            pres.AddNewPart<CommentAuthorsPart>("rIdAuthors").CommentAuthorList = new P.CommentAuthorList(
                new P.CommentAuthor { Id = 1U, Name = AuthorName, Initials = "YT", LastIndex = 1U, ColorIndex = 0U });
            slide.AddNewPart<SlideCommentsPart>("rIdComments1").CommentList = new P.CommentList(
                new P.Comment(new P.Position { X = 0, Y = 0 }, new P.Text(commentText)) { AuthorId = 1U, Index = 1U });
        }
    }

    private static P.ShapeTree Tree(params OpenXmlElement[] shapes) =>
        new(new OpenXmlElement[]
        {
            new P.NonVisualGroupShapeProperties(
                new P.NonVisualDrawingProperties { Id = 1U, Name = "" },
                new P.NonVisualGroupShapeDrawingProperties(),
                new P.ApplicationNonVisualDrawingProperties()),
            new P.GroupShapeProperties(new A.TransformGroup()),
        }.Concat(shapes));

    private static P.Shape TextShape(uint id, string name, string text) =>
        new(
            new P.NonVisualShapeProperties(
                new P.NonVisualDrawingProperties { Id = id, Name = name },
                new P.NonVisualShapeDrawingProperties(),
                new P.ApplicationNonVisualDrawingProperties()),
            new P.ShapeProperties(),
            new P.TextBody(new A.BodyProperties(), new A.ListStyle(), new A.Paragraph(new A.Run(new A.Text(text)))));

    private static MemoryStream Utf8(string s) => new(Encoding.UTF8.GetBytes(s));
}
