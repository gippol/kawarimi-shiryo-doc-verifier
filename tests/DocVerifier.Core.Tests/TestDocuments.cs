using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using A = DocumentFormat.OpenXml.Drawing;
using P = DocumentFormat.OpenXml.Presentation;
using S = DocumentFormat.OpenXml.Spreadsheet;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace DocVerifier.Core.Tests;

internal static class TestDocuments
{
    public static byte[] CreateWord(
        string[] paragraphs,
        string creator = "山田太郎",
        string? headerText = null,
        (string Author, string Initials, string Text)? comment = null,
        string[][]? tableRows = null,
        bool splitFirstParagraphRuns = false,
        byte[]? embeddedImageBytes = null)
    {
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            doc.PackageProperties.Creator = creator;
            doc.PackageProperties.LastModifiedBy = creator;
            doc.PackageProperties.Title = "テスト文書";

            var mainPart = doc.AddMainDocumentPart();
            doc.ChangeIdOfPart(mainPart, "rIdMain");
            var body = new W.Body();

            for (var i = 0; i < paragraphs.Length; i++)
            {
                var p = new W.Paragraph();
                if (i == 0 && splitFirstParagraphRuns && paragraphs[i].Length >= 2)
                {
                    var mid = paragraphs[i].Length / 2;
                    p.AppendChild(new W.Run(new W.RunProperties(new W.Bold()), new W.Text(paragraphs[i][..mid]) { Space = SpaceProcessingModeValues.Preserve }));
                    p.AppendChild(new W.Run(new W.Text(paragraphs[i][mid..]) { Space = SpaceProcessingModeValues.Preserve }));
                }
                else
                {
                    p.AppendChild(new W.Run(new W.Text(paragraphs[i]) { Space = SpaceProcessingModeValues.Preserve }));
                }

                body.AppendChild(p);
            }

            if (tableRows is not null)
            {
                var table = new W.Table();
                foreach (var rowData in tableRows)
                {
                    var tr = new W.TableRow();
                    foreach (var cellText in rowData)
                    {
                        var tc = new W.TableCell(new W.Paragraph(new W.Run(new W.Text(cellText))));
                        tr.AppendChild(tc);
                    }

                    table.AppendChild(tr);
                }

                body.AppendChild(table);
            }

            mainPart.Document = new W.Document(body);

            if (headerText is not null)
            {
                var headerPart = mainPart.AddNewPart<HeaderPart>("rIdHeader1");
                headerPart.Header = new W.Header(new W.Paragraph(new W.Run(new W.Text(headerText))));
            }

            if (comment is { } c)
            {
                var commentsPart = mainPart.AddNewPart<WordprocessingCommentsPart>("rIdComments");
                commentsPart.Comments = new W.Comments(
                    new W.Comment
                    {
                        Id = "1",
                        Author = c.Author,
                        Initials = c.Initials,
                        InnerXml = new W.Paragraph(new W.Run(new W.Text(c.Text))).OuterXml,
                    });
            }

            if (embeddedImageBytes is not null)
            {
                var imgPart = mainPart.AddImagePart(ImagePartType.Png, "rIdImage1");
                using var s = imgPart.GetStream(FileMode.Create, FileAccess.Write);
                s.Write(embeddedImageBytes);
            }

            mainPart.Document.Save();
        }

        return ms.ToArray();
    }

    public static byte[] CreateExcel(
        string sheetName,
        IReadOnlyDictionary<string, string> stringCells,
        bool useInlineStrings = false,
        IReadOnlyDictionary<string, (string Formula, string CachedValue)>? formulas = null,
        string creator = "山田太郎",
        string? sheetState = null,
        string[]? mergedRanges = null)
    {
        using var ms = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook))
        {
            doc.PackageProperties.Creator = creator;

            var wbPart = doc.AddWorkbookPart();
            doc.ChangeIdOfPart(wbPart, "rIdMain");
            wbPart.Workbook = new S.Workbook();

            var wsPart = wbPart.AddNewPart<WorksheetPart>("rIdSheet1");
            var sheetData = new S.SheetData();
            wsPart.Worksheet = new S.Worksheet(sheetData);

            SharedStringTablePart? sstPart = null;
            var sstMap = new Dictionary<string, int>(StringComparer.Ordinal);
            if (stringCells.Count > 0)
            {
                sstPart = wbPart.AddNewPart<SharedStringTablePart>("rIdSst");
                sstPart.SharedStringTable = new S.SharedStringTable();
            }

            // KawarimiShiryo の出力と同じく、InlineString 化しても共有文字列テーブル自体は残し、中身だけを空にする
            if (useInlineStrings && sstPart is not null)
            {
                foreach (var _ in stringCells.Values.Distinct(StringComparer.Ordinal))
                {
                    sstPart.SharedStringTable!.AppendChild(new S.SharedStringItem(new S.Text(string.Empty)));
                }
            }

            var allCells = new Dictionary<string, S.Cell>(StringComparer.Ordinal);

            foreach (var (cellRef, val) in stringCells)
            {
                S.Cell cell;
                if (useInlineStrings)
                {
                    cell = new S.Cell
                    {
                        CellReference = cellRef,
                        DataType = S.CellValues.InlineString,
                        InlineString = new S.InlineString(new S.Text(val) { Space = SpaceProcessingModeValues.Preserve }),
                    };
                }
                else
                {
                    if (!sstMap.TryGetValue(val, out var idx))
                    {
                        idx = sstMap.Count;
                        sstMap[val] = idx;
                        sstPart!.SharedStringTable!.AppendChild(
                            new S.SharedStringItem(new S.Text(val) { Space = SpaceProcessingModeValues.Preserve }));
                    }

                    cell = new S.Cell
                    {
                        CellReference = cellRef,
                        DataType = S.CellValues.SharedString,
                        CellValue = new S.CellValue(idx.ToString()),
                    };
                }

                allCells[cellRef] = cell;
            }

            if (formulas is not null)
            {
                foreach (var (cellRef, (formula, cached)) in formulas)
                {
                    allCells[cellRef] = new S.Cell
                    {
                        CellReference = cellRef,
                        DataType = S.CellValues.String,
                        CellFormula = new S.CellFormula(formula),
                        CellValue = new S.CellValue(cached),
                    };
                }
            }

            // 行番号順にまとめて追加
            var rows = allCells
                .GroupBy(kv => ParseRow(kv.Key))
                .OrderBy(g => g.Key);

            foreach (var group in rows)
            {
                var row = new S.Row { RowIndex = (uint)group.Key };
                foreach (var kv in group.OrderBy(k => k.Key, Extractors.ExcelExtractor.CellReferenceComparer.Instance))
                {
                    row.AppendChild(kv.Value);
                }

                sheetData.AppendChild(row);
            }

            if (mergedRanges is { Length: > 0 })
            {
                var mergeCells = new S.MergeCells();
                foreach (var range in mergedRanges)
                {
                    mergeCells.AppendChild(new S.MergeCell { Reference = range });
                }

                wsPart.Worksheet.AppendChild(mergeCells);
            }

            var sheets = wbPart.Workbook.AppendChild(new S.Sheets());
            var sheet = new S.Sheet
            {
                Id = wbPart.GetIdOfPart(wsPart),
                SheetId = 1,
                Name = sheetName,
            };

            if (sheetState == "hidden")
            {
                sheet.State = S.SheetStateValues.Hidden;
            }

            sheets.AppendChild(sheet);
            wbPart.Workbook.Save();
        }

        return ms.ToArray();
    }

    public static byte[] CreatePowerPoint(
        string slideTitle,
        string slideBody,
        string? noteText = null,
        bool hidden = false,
        string creator = "山田太郎",
        (string Author, string Initials, string CommentText)? comment = null)
    {
        using var ms = new MemoryStream();
        using (var doc = PresentationDocument.Create(ms, PresentationDocumentType.Presentation))
        {
            doc.PackageProperties.Creator = creator;

            var presPart = doc.AddPresentationPart();
            doc.ChangeIdOfPart(presPart, "rIdMain");
            presPart.Presentation = new P.Presentation();

            var slidePart = presPart.AddNewPart<SlidePart>("rIdSlide1");
            var shapeTree = new P.ShapeTree(
                new P.NonVisualGroupShapeProperties(
                    new P.NonVisualDrawingProperties { Id = 1, Name = "" },
                    new P.NonVisualGroupShapeDrawingProperties(),
                    new P.ApplicationNonVisualDrawingProperties()),
                new P.GroupShapeProperties(),
                MakeTextShape(2, "Title", slideTitle),
                MakeTextShape(3, "Body", slideBody));

            slidePart.Slide = new P.Slide(new P.CommonSlideData(shapeTree));
            if (hidden)
            {
                slidePart.Slide.Show = false;
            }

            if (noteText is not null)
            {
                var notesPart = slidePart.AddNewPart<NotesSlidePart>("rIdNotes1");
                notesPart.NotesSlide = new P.NotesSlide(
                    new P.CommonSlideData(
                        new P.ShapeTree(
                            new P.NonVisualGroupShapeProperties(
                                new P.NonVisualDrawingProperties { Id = 1, Name = "" },
                                new P.NonVisualGroupShapeDrawingProperties(),
                                new P.ApplicationNonVisualDrawingProperties()),
                            new P.GroupShapeProperties(),
                            MakeTextShape(2, "Notes", noteText))));
            }

            if (comment is { } c)
            {
                var authorsPart = presPart.AddNewPart<CommentAuthorsPart>("rIdCommentAuthors");
                authorsPart.CommentAuthorList = new P.CommentAuthorList(
                    new P.CommentAuthor { Id = 1, Name = c.Author, Initials = c.Initials, LastIndex = 1, ColorIndex = 0 });

                var commentsPart = slidePart.AddNewPart<SlideCommentsPart>("rIdComments1");
                commentsPart.CommentList = new P.CommentList(
                    new P.Comment
                    {
                        AuthorId = 1,
                        Index = 1,
                        Position = new P.Position { X = 0, Y = 0 },
                        Text = new P.Text(c.CommentText),
                    });
            }

            presPart.Presentation.SlideIdList = new P.SlideIdList(
                new P.SlideId { Id = 256, RelationshipId = presPart.GetIdOfPart(slidePart) });
            presPart.Presentation.Save();
        }

        return ms.ToArray();
    }

    private static P.Shape MakeTextShape(uint id, string name, string text) =>
        new(
            new P.NonVisualShapeProperties(
                new P.NonVisualDrawingProperties { Id = id, Name = name },
                new P.NonVisualShapeDrawingProperties(),
                new P.ApplicationNonVisualDrawingProperties()),
            new P.ShapeProperties(),
            new P.TextBody(
                new A.BodyProperties(),
                new A.ListStyle(),
                new A.Paragraph(new A.Run(new A.Text(text)))));

    private static int ParseRow(string cellRef)
    {
        var i = 0;
        while (i < cellRef.Length && char.IsAsciiLetter(cellRef[i])) i++;
        return int.Parse(cellRef[i..]);
    }
}
