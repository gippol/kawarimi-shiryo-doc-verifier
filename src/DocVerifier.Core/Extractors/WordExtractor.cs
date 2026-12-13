using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocVerifier.Core.Models;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace DocVerifier.Core.Extractors;

public sealed class WordExtractor : IDocumentExtractor
{
    public string FormatName => "Word";

    public IReadOnlyCollection<string> Extensions { get; } = [".docx", ".docm"];

    public NormalizedDocument Extract(string relativePath, byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using var doc = WordprocessingDocument.Open(stream, false);

        var integrity = PackageInspector.Inspect(doc, bytes);
        var props = PackageInspector.ExtractProperties(doc, doc.ExtendedFilePropertiesPart);
        var links = PackageInspector.ExtractLinks(doc);

        var main = doc.MainDocumentPart;
        var bodyBlocks = main?.Document?.Body is { } body
            ? ExtractBlocks(body, "本文")
            : [];

        var headers = main is null
            ? []
            : main.HeaderParts
                .OrderBy(p => p.Uri.OriginalString, StringComparer.Ordinal)
                .Select(p => new WordPartBlocksModel
                {
                    PartUri = p.Uri.OriginalString.TrimStart('/'),
                    Blocks = p.Header is { } h ? ExtractBlocks(h, $"ヘッダー({p.Uri.OriginalString.TrimStart('/')})") : [],
                })
                .ToList();

        var footers = main is null
            ? []
            : main.FooterParts
                .OrderBy(p => p.Uri.OriginalString, StringComparer.Ordinal)
                .Select(p => new WordPartBlocksModel
                {
                    PartUri = p.Uri.OriginalString.TrimStart('/'),
                    Blocks = p.Footer is { } f ? ExtractBlocks(f, $"フッター({p.Uri.OriginalString.TrimStart('/')})") : [],
                })
                .ToList();

        var footnotes = main?.FootnotesPart?.Footnotes is { } fn
            ? ExtractNoteBlocks(fn.Elements<W.Footnote>(), "脚注")
            : [];

        var endnotes = main?.EndnotesPart?.Endnotes is { } en
            ? ExtractNoteBlocks(en.Elements<W.Endnote>(), "文末脚注")
            : [];

        var comments = ExtractComments(main?.WordprocessingCommentsPart?.Comments);

        return new NormalizedDocument
        {
            Format = FormatName,
            RelativePath = relativePath,
            FileSha256 = ExtractorRegistry.ComputeSha256(bytes),
            FileSizeBytes = bytes.LongLength,
            PackageIntegrity = integrity,
            Word = new WordDocumentModel
            {
                Properties = props,
                BodyBlocks = bodyBlocks,
                Headers = headers,
                Footers = footers,
                Footnotes = footnotes,
                Endnotes = endnotes,
                Comments = comments,
                Links = links,
            },
        };
    }

    private static IReadOnlyList<WordBlockModel> ExtractBlocks(OpenXmlElement container, string prefix)
    {
        var blocks = new List<WordBlockModel>();
        var pIndex = 0;
        var tIndex = 0;
        var tbIndex = 0;

        foreach (var child in container.ChildElements)
        {
            switch (child)
            {
                case W.Paragraph p:
                    pIndex++;
                    blocks.Add(new WordBlockModel
                    {
                        Kind = "Paragraph",
                        Location = $"{prefix} 段落 {pIndex}",
                        Paragraph = ExtractParagraph(p),
                    });

                    // 図形・テキストボックス内の段落も構造を分けて抽出する
                    foreach (var tbParagraph in ExtractNestedTextBoxParagraphs(p))
                    {
                        tbIndex++;
                        blocks.Add(new WordBlockModel
                        {
                            Kind = "TextBoxParagraph",
                            Location = $"{prefix} テキストボックス段落 {tbIndex}",
                            Paragraph = ExtractParagraph(tbParagraph),
                        });
                    }

                    break;

                case W.Table table:
                    tIndex++;
                    blocks.Add(new WordBlockModel
                    {
                        Kind = "Table",
                        Location = $"{prefix} 表 {tIndex}",
                        Table = ExtractTable(table),
                    });
                    break;

                case W.SdtBlock sdt when sdt.SdtContentBlock is { } sdtContent:
                    blocks.AddRange(ExtractBlocks(sdtContent, $"{prefix} コントロール"));
                    break;
            }
        }

        return blocks;
    }

    private static IReadOnlyList<WordBlockModel> ExtractNoteBlocks(IEnumerable<OpenXmlElement> notes, string prefix)
    {
        var blocks = new List<WordBlockModel>();
        var noteNo = 0;
        foreach (var note in notes)
        {
            var idAttr = note.GetAttributes().FirstOrDefault(a => a.LocalName == "id").Value;
            if (idAttr is "-1" or "0")
            {
                // separator / continuationSeparator は除外
                continue;
            }

            noteNo++;
            blocks.AddRange(ExtractBlocks(note, $"{prefix} {noteNo}"));
        }

        return blocks;
    }

    private static IEnumerable<W.Paragraph> ExtractNestedTextBoxParagraphs(W.Paragraph outer) =>
        outer.Descendants<W.TextBoxContent>()
            .SelectMany(tb => tb.Elements<W.Paragraph>());

    private static WordParagraphModel ExtractParagraph(W.Paragraph paragraph)
    {
        var directRuns = paragraph.Descendants<W.Run>()
            .Where(r => ClosestParagraph(r) == paragraph)
            .ToList();

        var runs = new List<StyledRunModel>();
        foreach (var run in directRuns)
        {
            var runText = string.Concat(run.Descendants<W.Text>().Select(t => t.Text));
            if (runText.Length == 0)
            {
                continue;
            }

            runs.Add(new StyledRunModel(runText, BuildRunFormatSignature(run.RunProperties)));
        }

        // Run 外に直接ある Text 要素にもフォールバック
        var allDirectText = string.Concat(
            paragraph.Descendants<W.Text>()
                .Where(t => ClosestParagraph(t) == paragraph)
                .Select(t => t.Text));

        var fieldCodes = paragraph.Descendants<W.FieldCode>()
            .Where(fc => ClosestParagraph(fc) == paragraph)
            .Select(fc => fc.Text)
            .Where(t => !string.IsNullOrEmpty(t))
            .ToList();

        var styleId = paragraph.ParagraphProperties?.ParagraphStyleId?.Val?.Value ?? string.Empty;

        return new WordParagraphModel
        {
            StyleId = styleId,
            Text = allDirectText,
            FieldCodes = fieldCodes,
            Runs = runs,
        };
    }

    private static WordTableModel ExtractTable(W.Table table)
    {
        var rows = new List<IReadOnlyList<IReadOnlyList<WordParagraphModel>>>();
        var maxCols = 0;

        foreach (var row in table.Elements<W.TableRow>())
        {
            var cells = new List<IReadOnlyList<WordParagraphModel>>();
            foreach (var cell in row.Elements<W.TableCell>())
            {
                var cellParagraphs = cell.Elements<W.Paragraph>()
                    .Select(ExtractParagraph)
                    .ToList();
                cells.Add(cellParagraphs);
            }

            if (cells.Count > maxCols)
            {
                maxCols = cells.Count;
            }

            rows.Add(cells);
        }

        return new WordTableModel
        {
            RowCount = rows.Count,
            MaxColumnCount = maxCols,
            Rows = rows,
        };
    }

    private static IReadOnlyList<WordCommentModel> ExtractComments(W.Comments? comments)
    {
        if (comments is null)
        {
            return [];
        }

        return comments.Elements<W.Comment>()
            .Select(c => new WordCommentModel
            {
                Id = c.Id?.Value ?? string.Empty,
                Author = c.Author?.Value ?? string.Empty,
                Initials = c.Initials?.Value ?? string.Empty,
                Paragraphs = c.Elements<W.Paragraph>().Select(ExtractParagraph).ToList(),
            })
            .ToList();
    }

    private static W.Paragraph? ClosestParagraph(OpenXmlElement element) =>
        element.Ancestors<W.Paragraph>().FirstOrDefault();

    private static string BuildRunFormatSignature(W.RunProperties? rp)
    {
        if (rp is null)
        {
            return string.Empty;
        }

        var parts = new List<string>();
        if (rp.Bold is { } b && (b.Val is null || b.Val.Value)) parts.Add("B");
        if (rp.Italic is { } i && (i.Val is null || i.Val.Value)) parts.Add("I");
        if (rp.Underline is { Val: { HasValue: true } uVal } && uVal.Value != W.UnderlineValues.None) parts.Add($"U={uVal.Value}");
        if (rp.Strike is { } s && (s.Val is null || s.Val.Value)) parts.Add("S");
        if (rp.Color?.Val?.Value is { Length: > 0 } color) parts.Add($"C={color}");
        if (rp.FontSize?.Val?.Value is { Length: > 0 } size) parts.Add($"SZ={size}");
        if (rp.RunFonts?.Ascii?.Value is { Length: > 0 } font) parts.Add($"F={font}");
        if (rp.RunFonts?.EastAsia?.Value is { Length: > 0 } eaFont) parts.Add($"EA={eaFont}");
        return string.Join(";", parts);
    }
}
