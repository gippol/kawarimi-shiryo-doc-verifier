using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using A = DocumentFormat.OpenXml.Drawing;
using Cust = DocumentFormat.OpenXml.CustomProperties;
using Ext = DocumentFormat.OpenXml.ExtendedProperties;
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
                comments.Comments = new W.Comments(new W.Comment(Para($"{Secret}に確認")) { Id = "1", Author = AuthorName, Initials = AuthorInitials });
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

            ["Word フッター"] = ("doc.docx", p => Docx(p, (d, body) =>
            {
                d.MainDocumentPart!.AddNewPart<FooterPart>("rIdFooter1").Footer = new W.Footer(Para($"© {Secret}"));
                body.Append(Para("本文"), new W.SectionProperties(new W.FooterReference { Type = W.HeaderFooterValues.Default, Id = "rIdFooter1" }));
            })),
            ["Word 文末脚注"] = ("doc.docx", p => Docx(p, (d, body) =>
            {
                d.MainDocumentPart!.AddNewPart<EndnotesPart>("rIdEndnotes").Endnotes = new W.Endnotes(new W.Endnote(Para($"出典: {Secret}")) { Id = 1 });
                body.Append(new W.Paragraph(new W.Run(new W.Text("本文")), new W.Run(new W.EndnoteReference { Id = 1 })));
            })),
            ["Office プロパティ一式"] = ("doc.docx", p => Docx(p, (d, body) =>
            {
                body.Append(Para("本文"));
                d.PackageProperties.Subject = $"{Secret} 件名";
                d.PackageProperties.Description = $"{Secret} 説明";
                d.PackageProperties.Keywords = $"{Secret};提案";
                d.PackageProperties.Category = $"{Secret} 分類";
                d.AddExtendedFilePropertiesPart().Properties = new Ext.Properties(
                    new Ext.Template($"{Secret}テンプレート.dotx"),
                    new Ext.Manager($"{Secret} 部長"),
                    new Ext.Company(Secret),
                    new Ext.HyperlinkBase($@"\\{Secret}\share"));
            })),

            // --- Excel ---
            ["Excel 共有文字列セル"] = ("book.xlsx", p => Xlsx(p, "一覧", ["顧客", Secret], useSharedStrings: true)),
            ["Excel インライン文字列セル"] = ("book.xlsx", p => Xlsx(p, "一覧", ["顧客", Secret], useSharedStrings: false)),
            ["Excel シート名と数式"] = ("book.xlsx", p => Xlsx(p, $"{Secret}", ["顧客", "値"], useSharedStrings: true, (wb, ws) =>
            {
                var row = ws.Worksheet!.GetFirstChild<S.SheetData>()!.Elements<S.Row>().First();
                row.Append(new S.Cell { CellReference = "C1", CellFormula = new S.CellFormula($"{Secret}!A1"), CellValue = new S.CellValue("顧客"), DataType = S.CellValues.String });
                wb.Workbook!.Append(new S.DefinedNames(new S.DefinedName($"{Secret}!$A$1:$B$1") { Name = "範囲" }));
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

            ["Excel 図形と代替テキスト"] = ("book.xlsx", p => Xlsx(p, "一覧", ["顧客", "値"], useSharedStrings: true, (_, ws) =>
            {
                ws.AddNewPart<DrawingsPart>("rIdDrawing1").FeedData(Utf8(
                    "<xdr:wsDr xmlns:xdr=\"http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\">" +
                    "<xdr:twoCellAnchor><xdr:from><xdr:col>0</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>3</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from>" +
                    "<xdr:to><xdr:col>3</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>6</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to>" +
                    $"<xdr:sp macro=\"\" textlink=\"\"><xdr:nvSpPr><xdr:cNvPr id=\"2\" name=\"TextBox 1\" descr=\"{Secret}の注記\"/><xdr:cNvSpPr txBox=\"1\"/></xdr:nvSpPr>" +
                    $"<xdr:spPr/><xdr:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:t>{Secret} 担当</a:t></a:r></a:p></xdr:txBody></xdr:sp>" +
                    "<xdr:clientData/></xdr:twoCellAnchor></xdr:wsDr>"));
                ws.Worksheet!.Append(new S.Drawing { Id = "rIdDrawing1" });
            })),
            ["Excel スレッド形式コメント"] = ("book.xlsx", p => Xlsx(p, "一覧", ["顧客", "値"], useSharedStrings: true, (wb, ws) =>
            {
                wb.AddNewPart<WorkbookPersonPart>("rIdPersons").FeedData(Utf8(
                    "<personList xmlns=\"http://schemas.microsoft.com/office/spreadsheetml/2018/threadedcomments\">" +
                    $"<person displayName=\"{AuthorName}\" id=\"{{11111111-1111-1111-1111-111111111111}}\" userId=\"{AuthorName}\" providerId=\"AD\"/></personList>"));
                ws.AddNewPart<WorksheetThreadedCommentsPart>("rIdThreaded1").FeedData(Utf8(
                    "<ThreadedComments xmlns=\"http://schemas.microsoft.com/office/spreadsheetml/2018/threadedcomments\">" +
                    "<threadedComment ref=\"A1\" dT=\"2024-01-01T00:00:00.00\" personId=\"{11111111-1111-1111-1111-111111111111}\" id=\"{22222222-2222-2222-2222-222222222222}\">" +
                    $"<text>{Secret}に確認</text></threadedComment></ThreadedComments>"));
            })),
            ["Excel グラフ"] = ("book.xlsx", p => Xlsx(p, "一覧", ["顧客", "値"], useSharedStrings: true, (_, ws) =>
            {
                var drawing = ws.AddNewPart<DrawingsPart>("rIdDrawing1");
                var chart = drawing.AddNewPart<ChartPart>("rIdChart1");
                chart.AddNewPart<EmbeddedPackagePart>("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "rIdEmbed1")
                    .FeedData(new MemoryStream([0x50, 0x4B, 0x05, 0x06, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]));
                chart.AddNewPart<ChartDrawingPart>("rIdUserShapes").FeedData(Utf8(
                    "<c:userShapes xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\" xmlns:cdr=\"http://schemas.openxmlformats.org/drawingml/2006/chartDrawing\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\">" +
                    "<cdr:relSizeAnchor><cdr:from><cdr:x>0.1</cdr:x><cdr:y>0.1</cdr:y></cdr:from><cdr:to><cdr:x>0.3</cdr:x><cdr:y>0.2</cdr:y></cdr:to>" +
                    "<cdr:sp macro=\"\" textlink=\"\"><cdr:nvSpPr><cdr:cNvPr id=\"2\" name=\"TextBox 1\"/><cdr:cNvSpPr txBox=\"1\"/></cdr:nvSpPr><cdr:spPr/>" +
                    $"<cdr:txBody><a:bodyPr/><a:p><a:r><a:t>{Secret}調べ</a:t></a:r></a:p></cdr:txBody></cdr:sp></cdr:relSizeAnchor></c:userShapes>"));
                chart.FeedData(Utf8(
                    "<c:chartSpace xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
                    $"<c:chart><c:title><c:tx><c:rich><a:bodyPr/><a:p><a:r><a:t>{Secret} 売上</a:t></a:r></a:p></c:rich></c:tx><c:overlay val=\"0\"/></c:title>" +
                    "<c:plotArea><c:layout/><c:barChart><c:barDir val=\"col\"/><c:grouping val=\"clustered\"/><c:ser><c:idx val=\"0\"/><c:order val=\"0\"/>" +
                    $"<c:cat><c:strRef><c:f>一覧!$A$1</c:f><c:strCache><c:ptCount val=\"1\"/><c:pt idx=\"0\"><c:v>{Secret}</c:v></c:pt></c:strCache></c:strRef></c:cat>" +
                    "<c:val><c:numRef><c:f>一覧!$A$2</c:f><c:numCache><c:ptCount val=\"1\"/><c:pt idx=\"0\"><c:v>1</c:v></c:pt></c:numCache></c:numRef></c:val></c:ser>" +
                    "<c:axId val=\"1\"/><c:axId val=\"2\"/></c:barChart></c:plotArea></c:chart>" +
                    "<c:externalData r:id=\"rIdEmbed1\"><c:autoUpdate val=\"0\"/></c:externalData><c:userShapes r:id=\"rIdUserShapes\"/></c:chartSpace>"));
                drawing.FeedData(Utf8(
                    "<xdr:wsDr xmlns:xdr=\"http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
                    "<xdr:twoCellAnchor><xdr:from><xdr:col>0</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>3</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from>" +
                    "<xdr:to><xdr:col>6</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>15</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to>" +
                    "<xdr:graphicFrame macro=\"\"><xdr:nvGraphicFramePr><xdr:cNvPr id=\"2\" name=\"Chart 1\"/><xdr:cNvGraphicFramePr/></xdr:nvGraphicFramePr>" +
                    "<xdr:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/></xdr:xfrm>" +
                    "<a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/chart\"><c:chart r:id=\"rIdChart1\"/></a:graphicData></a:graphic>" +
                    "</xdr:graphicFrame><xdr:clientData/></xdr:twoCellAnchor></xdr:wsDr>"));
                ws.Worksheet!.Append(new S.Drawing { Id = "rIdDrawing1" });
            })),

            // --- PowerPoint ---
            ["PowerPoint スライド本文"] = ("deck.pptx", p => Pptx(p, slideText: $"{Secret}御中")),
            ["PowerPoint ノート"] = ("deck.pptx", p => Pptx(p, slideText: "表紙", notesText: $"{Secret}向けに説明")),
            ["PowerPoint スライドマスター"] = ("deck.pptx", p => Pptx(p, slideText: "表紙", masterText: $"© {Secret}")),
            ["PowerPoint コメント"] = ("deck.pptx", p => Pptx(p, slideText: "表紙", commentText: $"{Secret}に確認")),
            ["PowerPoint レイアウト"] = ("deck.pptx", p => Pptx(p, slideText: "表紙", layoutText: $"{Secret} 社外秘")),
            ["PowerPoint 表"] = ("deck.pptx", p => Pptx(p, slideText: "表紙", extra: (_, slide) =>
                slide.Slide!.CommonSlideData!.ShapeTree!.Append(new P.GraphicFrame(
                    new P.NonVisualGraphicFrameProperties(
                        new P.NonVisualDrawingProperties { Id = 3U, Name = "表 1" },
                        new P.NonVisualGraphicFrameDrawingProperties(),
                        new P.ApplicationNonVisualDrawingProperties()),
                    new P.Transform(new A.Offset { X = 0, Y = 0 }, new A.Extents { Cx = 100, Cy = 100 }),
                    new A.Graphic(new A.GraphicData(new A.Table(
                        new A.TableGrid(new A.GridColumn { Width = 100 }, new A.GridColumn { Width = 100 }),
                        new A.TableRow(Cell("会社"), Cell("担当")) { Height = 100 },
                        new A.TableRow(Cell(Secret), Cell("山田")) { Height = 100 }))
                    { Uri = "http://schemas.openxmlformats.org/drawingml/2006/table" }))))),
            ["PowerPoint ノートと配布資料のマスター"] = ("deck.pptx", p => Pptx(p, slideText: "表紙", extra: (pres, _) =>
            {
                pres.AddNewPart<NotesMasterPart>("rIdNotesMaster1").NotesMaster = new P.NotesMaster(
                    new P.CommonSlideData(Tree(TextShape(2, "ヘッダー", $"{Secret} ノート"))), MasterColorMap<P.ColorMap>());
                pres.AddNewPart<HandoutMasterPart>("rIdHandoutMaster1").HandoutMaster = new P.HandoutMaster(
                    new P.CommonSlideData(Tree(TextShape(2, "ヘッダー", $"{Secret} 配布資料"))), MasterColorMap<P.ColorMap>());
            })),
            ["PowerPoint 新形式コメント"] = ("deck.pptx", p => Pptx(p, slideText: "表紙", extra: (pres, slide) =>
            {
                pres.AddNewPart<PowerPointAuthorsPart>("rIdAuthors188").FeedData(Utf8(
                    "<p188:authorLst xmlns:p188=\"http://schemas.microsoft.com/office/powerpoint/2018/8/main\">" +
                    $"<p188:author id=\"{{33333333-3333-3333-3333-333333333333}}\" name=\"{AuthorName}\" initials=\"{AuthorInitials}\" userId=\"{AuthorName}\" providerId=\"AD\"/></p188:authorLst>"));
                slide.AddNewPart<PowerPointCommentPart>("rIdModernComments1").FeedData(Utf8(
                    "<p188:cmLst xmlns:p188=\"http://schemas.microsoft.com/office/powerpoint/2018/8/main\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\">" +
                    "<p188:cm id=\"{44444444-4444-4444-4444-444444444444}\" authorId=\"{33333333-3333-3333-3333-333333333333}\" created=\"2024-01-01T00:00:00.000\">" +
                    $"<p188:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:t>{Secret}に確認</a:t></a:r></a:p></p188:txBody></p188:cm></p188:cmLst>"));
            })),
            ["PowerPoint SmartArt"] = ("deck.pptx", p => Pptx(p, slideText: "表紙", extra: (_, slide) =>
                slide.AddNewPart<DiagramDataPart>("rIdDiagramData1").FeedData(Utf8(
                    "<dgm:dataModel xmlns:dgm=\"http://schemas.openxmlformats.org/drawingml/2006/diagram\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\">" +
                    "<dgm:ptLst><dgm:pt modelId=\"{55555555-5555-5555-5555-555555555555}\" type=\"doc\"><dgm:prSet/><dgm:spPr/>" +
                    $"<dgm:t><a:bodyPr/><a:lstStyle/><a:p><a:r><a:t>{Secret}</a:t></a:r></a:p></dgm:t></dgm:pt></dgm:ptLst><dgm:cxnLst/></dgm:dataModel>")))),

            // --- テキスト・CSV ---
            ["テキスト 行"] = ("memo.txt", p => File.WriteAllText(p, $"宛先: {Secret}\r\n以上\r\n", new UTF8Encoding(false))),
            ["テキスト 秘密鍵ブロック"] = ("key.txt", p => File.WriteAllText(p,
                $"-----BEGIN PRIVATE KEY-----\n{Secret}\n-----END PRIVATE KEY-----\n", new UTF8Encoding(false))),
            ["CSV セル"] = ("list.csv", p => File.WriteAllText(p, $"会社,金額\r\n{Secret},100\r\n", new UTF8Encoding(false))),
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

    private static void Pptx(
        string path,
        string slideText,
        string? notesText = null,
        string? masterText = null,
        string? commentText = null,
        string? layoutText = null,
        Action<PresentationPart, SlidePart>? extra = null)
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
        layout.SlideLayout = new P.SlideLayout(new P.CommonSlideData(layoutText is null ? Tree() : Tree(TextShape(2, "レイアウトの文字", layoutText))));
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
                new P.CommentAuthor { Id = 1U, Name = AuthorName, Initials = AuthorInitials, LastIndex = 1U, ColorIndex = 0U });
            slide.AddNewPart<SlideCommentsPart>("rIdComments1").CommentList = new P.CommentList(
                new P.Comment(new P.Position { X = 0, Y = 0 }, new P.Text(commentText)) { AuthorId = 1U, Index = 1U });
        }

        extra?.Invoke(pres, slide);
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

    private static A.TableCell Cell(string text) =>
        new(new A.TextBody(new A.BodyProperties(), new A.ListStyle(), new A.Paragraph(new A.Run(new A.Text(text)))), new A.TableCellProperties());

    private static T MasterColorMap<T>() where T : OpenXmlElement, new()
    {
        var map = new P.ColorMap
        {
            Background1 = A.ColorSchemeIndexValues.Light1, Text1 = A.ColorSchemeIndexValues.Dark1,
            Background2 = A.ColorSchemeIndexValues.Light2, Text2 = A.ColorSchemeIndexValues.Dark2,
            Accent1 = A.ColorSchemeIndexValues.Accent1, Accent2 = A.ColorSchemeIndexValues.Accent2,
            Accent3 = A.ColorSchemeIndexValues.Accent3, Accent4 = A.ColorSchemeIndexValues.Accent4,
            Accent5 = A.ColorSchemeIndexValues.Accent5, Accent6 = A.ColorSchemeIndexValues.Accent6,
            Hyperlink = A.ColorSchemeIndexValues.Hyperlink, FollowedHyperlink = A.ColorSchemeIndexValues.FollowedHyperlink,
        };
        return (T)(OpenXmlElement)map;
    }
}
