using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocVerifier.Core.Models;
using A = DocumentFormat.OpenXml.Drawing;
using S = DocumentFormat.OpenXml.Spreadsheet;

namespace DocVerifier.Core.Extractors;

public sealed class ExcelExtractor : IDocumentExtractor
{
    public string FormatName => "Excel";

    public IReadOnlyCollection<string> Extensions { get; } = [".xlsx", ".xlsm"];

    public NormalizedDocument Extract(string relativePath, byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using var doc = SpreadsheetDocument.Open(stream, false);

        var integrity = PackageInspector.Inspect(doc, bytes);
        var props = PackageInspector.ExtractProperties(doc, doc.ExtendedFilePropertiesPart);
        var links = PackageInspector.ExtractLinks(doc);

        var wbPart = doc.WorkbookPart;
        var sharedItems = wbPart?.SharedStringTablePart?.SharedStringTable?.Elements<S.SharedStringItem>().ToList() ?? [];

        var definedNames = wbPart?.Workbook?.DefinedNames?.Elements<S.DefinedName>()
            .Select(dn => new ExcelDefinedNameModel(dn.Name?.Value ?? string.Empty, dn.Text ?? string.Empty, dn.LocalSheetId?.Value))
            .OrderBy(d => d.Name, StringComparer.Ordinal)
            .ThenBy(d => d.LocalSheetId)
            .ToList() ?? [];

        var sheets = new List<ExcelSheetModel>();
        if (wbPart?.Workbook?.Sheets is { } sheetElements)
        {
            var index = 0;
            foreach (var sheet in sheetElements.Elements<S.Sheet>())
            {
                index++;
                var name = sheet.Name?.Value ?? $"Sheet{index}";
                var state = sheet.State?.Value.ToString() ?? "visible";
                var relId = sheet.Id?.Value;
                var wsPart = relId is not null && wbPart.GetPartById(relId) is WorksheetPart wp ? wp : null;

                sheets.Add(ExtractSheet(index, name, state, wsPart, sharedItems));
            }
        }

        return new NormalizedDocument
        {
            Format = FormatName,
            RelativePath = relativePath,
            FileSha256 = ExtractorRegistry.ComputeSha256(bytes),
            FileSizeBytes = bytes.LongLength,
            PackageIntegrity = integrity,
            Excel = new ExcelDocumentModel
            {
                Properties = props,
                DefinedNames = definedNames,
                Sheets = sheets,
                Links = links,
            },
        };
    }

    private static ExcelSheetModel ExtractSheet(
        int index,
        string name,
        string state,
        WorksheetPart? wsPart,
        List<S.SharedStringItem> sharedItems)
    {
        var cells = new SortedDictionary<string, ExcelCellModel>(CellReferenceComparer.Instance);
        var mergedCells = new List<string>();
        var headersFooters = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var tables = new List<ExcelTableModel>();
        var comments = new List<ExcelCommentModel>();
        var drawingTexts = new List<string>();

        if (wsPart?.Worksheet is { } worksheet)
        {
            foreach (var cell in worksheet.Descendants<S.Cell>())
            {
                var cellRef = cell.CellReference?.Value;
                if (string.IsNullOrEmpty(cellRef))
                {
                    continue;
                }

                var model = ExtractCell(cell, sharedItems);
                if (model is not null)
                {
                    cells[cellRef] = model;
                }
            }

            foreach (var merge in worksheet.Descendants<S.MergeCell>())
            {
                if (merge.Reference?.Value is { Length: > 0 } mref)
                {
                    mergedCells.Add(mref);
                }
            }

            mergedCells.Sort(StringComparer.Ordinal);

            var hfIndex = 0;
            foreach (var hf in worksheet.Descendants<S.HeaderFooter>())
            {
                hfIndex++;
                var prefix = hfIndex == 1 ? string.Empty : $"#{hfIndex}.";
                AddIfPresent(headersFooters, $"{prefix}OddHeader", hf.OddHeader?.Text);
                AddIfPresent(headersFooters, $"{prefix}OddFooter", hf.OddFooter?.Text);
                AddIfPresent(headersFooters, $"{prefix}EvenHeader", hf.EvenHeader?.Text);
                AddIfPresent(headersFooters, $"{prefix}EvenFooter", hf.EvenFooter?.Text);
                AddIfPresent(headersFooters, $"{prefix}FirstHeader", hf.FirstHeader?.Text);
                AddIfPresent(headersFooters, $"{prefix}FirstFooter", hf.FirstFooter?.Text);
            }
        }

        if (wsPart is not null)
        {
            foreach (var tablePart in wsPart.TableDefinitionParts.OrderBy(p => p.Uri.OriginalString, StringComparer.Ordinal))
            {
                if (tablePart.Table is not { } table)
                {
                    continue;
                }

                var cols = table.TableColumns?.Elements<S.TableColumn>()
                    .Select(c => c.Name?.Value ?? string.Empty)
                    .ToList() ?? [];

                tables.Add(new ExcelTableModel(
                    table.Name?.Value ?? string.Empty,
                    table.DisplayName?.Value ?? string.Empty,
                    table.Reference?.Value ?? string.Empty,
                    table.HeaderRowCount?.Value ?? 1,
                    cols));
            }

            if (wsPart.WorksheetCommentsPart?.Comments is { } commentDoc)
            {
                var authors = commentDoc.Authors?.Elements<S.Author>().Select(a => a.Text ?? string.Empty).ToList() ?? [];
                foreach (var c in commentDoc.CommentList?.Elements<S.Comment>() ?? [])
                {
                    var authorIdx = (int)(c.AuthorId?.Value ?? 0);
                    var author = authorIdx >= 0 && authorIdx < authors.Count ? authors[authorIdx] : string.Empty;
                    var text = ExtractVisibleSpreadsheetText(c.CommentText);
                    comments.Add(new ExcelCommentModel(c.Reference?.Value ?? string.Empty, author, text));
                }

                comments.Sort((a, b) => CellReferenceComparer.Instance.Compare(a.CellRef, b.CellRef));
            }

            if (wsPart.DrawingsPart?.WorksheetDrawing is { } drawing)
            {
                foreach (var p in drawing.Descendants<A.Paragraph>())
                {
                    var text = string.Concat(p.Descendants<A.Text>().Select(t => t.Text));
                    if (text.Length > 0)
                    {
                        drawingTexts.Add(text);
                    }
                }
            }
        }

        return new ExcelSheetModel
        {
            Index = index,
            Name = name,
            State = state,
            Cells = cells,
            MergedCells = mergedCells,
            Tables = tables,
            HeadersFooters = headersFooters,
            Comments = comments,
            DrawingTexts = drawingTexts,
        };
    }

    private static ExcelCellModel? ExtractCell(S.Cell cell, List<S.SharedStringItem> sharedItems)
    {
        var formula = cell.CellFormula?.Text;
        var styleIndex = cell.StyleIndex?.Value;
        var dataType = cell.DataType?.Value;

        string logicalType;
        string rawStorage;
        string value;
        IReadOnlyList<StyledRunModel>? richRuns = null;

        if (dataType == S.CellValues.SharedString)
        {
            logicalType = "String";
            rawStorage = "SharedString";
            if (int.TryParse(cell.CellValue?.Text, out var idx) && idx >= 0 && idx < sharedItems.Count)
            {
                var item = sharedItems[idx];
                value = ExtractVisibleSpreadsheetText(item);
                richRuns = ExtractRichTextRuns(item);
            }
            else
            {
                value = string.Empty;
            }
        }
        else if (dataType == S.CellValues.InlineString)
        {
            logicalType = "String";
            rawStorage = "InlineString";
            value = ExtractVisibleSpreadsheetText(cell.InlineString);
            richRuns = ExtractRichTextRuns(cell.InlineString);
        }
        else if (dataType == S.CellValues.String)
        {
            logicalType = "String";
            rawStorage = "FormulaString";
            value = cell.CellValue?.Text ?? string.Empty;
        }
        else if (dataType == S.CellValues.Boolean)
        {
            logicalType = "Boolean";
            rawStorage = "Boolean";
            value = cell.CellValue?.Text ?? string.Empty;
        }
        else if (dataType == S.CellValues.Error)
        {
            logicalType = "Error";
            rawStorage = "Error";
            value = cell.CellValue?.Text ?? string.Empty;
        }
        else if (dataType == S.CellValues.Date)
        {
            logicalType = "Date";
            rawStorage = "Date";
            value = cell.CellValue?.Text ?? string.Empty;
        }
        else if (cell.CellValue is { Text: { Length: > 0 } rawVal })
        {
            logicalType = "Number";
            rawStorage = "Number";
            value = rawVal;
        }
        else if (!string.IsNullOrEmpty(formula))
        {
            logicalType = "FormulaOnly";
            rawStorage = "FormulaOnly";
            value = string.Empty;
        }
        else
        {
            // 値も数式もない空セルは除外（書式のみの空行をノイズにしない）
            return null;
        }

        return new ExcelCellModel
        {
            LogicalType = logicalType,
            RawStorage = rawStorage,
            Value = value,
            Formula = string.IsNullOrEmpty(formula) ? null : formula,
            StyleIndex = styleIndex,
            RichTextRuns = richRuns is { Count: > 0 } ? richRuns : null,
        };
    }

    private static string ExtractVisibleSpreadsheetText(OpenXmlElement? element) =>
        element is null
            ? string.Empty
            : string.Concat(element.Descendants<S.Text>().Where(t => t.Parent is not S.PhoneticRun).Select(t => t.Text));

    private static IReadOnlyList<StyledRunModel>? ExtractRichTextRuns(OpenXmlElement? container)
    {
        if (container is null)
        {
            return null;
        }

        var runs = container.Elements<S.Run>().ToList();
        if (runs.Count == 0)
        {
            return null;
        }

        return runs.Select(r =>
        {
            var text = r.Text?.Text ?? string.Empty;
            var rp = r.RunProperties;
            var sigParts = new List<string>();
            if (rp is not null)
            {
                if (rp.GetFirstChild<S.Bold>() is { } b && (b.Val is null || b.Val.Value)) sigParts.Add("B");
                if (rp.GetFirstChild<S.Italic>() is { } i && (i.Val is null || i.Val.Value)) sigParts.Add("I");
                if (rp.GetFirstChild<S.Underline>() is not null) sigParts.Add("U");
                if (rp.GetFirstChild<S.Color>()?.Rgb?.Value is { Length: > 0 } rgb) sigParts.Add($"C={rgb}");
                if (rp.GetFirstChild<S.FontSize>()?.Val?.Value is { } sz) sigParts.Add($"SZ={sz}");
                if (rp.GetFirstChild<S.RunFont>()?.Val?.Value is { Length: > 0 } f) sigParts.Add($"F={f}");
            }

            return new StyledRunModel(text, string.Join(";", sigParts));
        }).ToList();
    }

    private static void AddIfPresent(SortedDictionary<string, string> dict, string key, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            dict[key] = value;
        }
    }

    internal sealed class CellReferenceComparer : IComparer<string>
    {
        public static readonly CellReferenceComparer Instance = new();

        public int Compare(string? x, string? y)
        {
            if (string.Equals(x, y, StringComparison.Ordinal)) return 0;
            if (x is null) return -1;
            if (y is null) return 1;

            var px = TryParse(x, out var rx, out var cx);
            var py = TryParse(y, out var ry, out var cy);
            if (px && py)
            {
                var rowCmp = rx.CompareTo(ry);
                return rowCmp != 0 ? rowCmp : cx.CompareTo(cy);
            }

            return StringComparer.Ordinal.Compare(x, y);
        }

        private static bool TryParse(string reference, out int row, out int col)
        {
            row = 0;
            col = 0;
            var i = 0;
            while (i < reference.Length && char.IsAsciiLetter(reference[i]))
            {
                col = col * 26 + (char.ToUpperInvariant(reference[i]) - 'A' + 1);
                i++;
            }

            return i > 0 && int.TryParse(reference.AsSpan(i), out row);
        }
    }
}
