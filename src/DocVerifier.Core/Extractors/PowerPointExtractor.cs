using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocVerifier.Core.Models;
using A = DocumentFormat.OpenXml.Drawing;
using P = DocumentFormat.OpenXml.Presentation;

namespace DocVerifier.Core.Extractors;

public sealed class PowerPointExtractor : IDocumentExtractor
{
    public string FormatName => "PowerPoint";

    public IReadOnlyCollection<string> Extensions { get; } = [".pptx", ".pptm"];

    public NormalizedDocument Extract(string relativePath, byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using var doc = PresentationDocument.Open(stream, false);

        var integrity = PackageInspector.Inspect(doc, bytes);
        var props = PackageInspector.ExtractProperties(doc, doc.ExtendedFilePropertiesPart);
        var links = PackageInspector.ExtractLinks(doc);

        var slides = new List<PowerPointSlideModel>();
        var commentAuthors = new List<PowerPointCommentAuthorModel>();

        if (doc.PresentationPart is { } presPart)
        {
            var slideIds = presPart.Presentation?.SlideIdList?.Elements<P.SlideId>().ToList() ?? [];
            var slideNo = 0;
            foreach (var slideId in slideIds)
            {
                slideNo++;
                if (slideId.RelationshipId?.Value is not { } relId ||
                    presPart.GetPartById(relId) is not SlidePart slidePart)
                {
                    continue;
                }

                slides.Add(ExtractSlide(slideNo, slidePart));
            }

            foreach (var author in presPart.CommentAuthorsPart?.CommentAuthorList?.Elements<P.CommentAuthor>() ?? [])
            {
                commentAuthors.Add(new PowerPointCommentAuthorModel(
                    author.Id?.Value.ToString() ?? string.Empty,
                    author.Name?.Value ?? string.Empty,
                    author.Initials?.Value ?? string.Empty));
            }
        }

        return new NormalizedDocument
        {
            Format = FormatName,
            RelativePath = relativePath,
            FileSha256 = ExtractorRegistry.ComputeSha256(bytes),
            FileSizeBytes = bytes.LongLength,
            PackageIntegrity = integrity,
            PowerPoint = new PowerPointDocumentModel
            {
                Properties = props,
                Slides = slides,
                CommentAuthors = commentAuthors,
                Links = links,
            },
        };
    }

    private static PowerPointSlideModel ExtractSlide(int slideNo, SlidePart slidePart)
    {
        var slide = slidePart.Slide;
        var isHidden = slide?.Show?.Value == false;
        var shapes = new List<PowerPointShapeTextModel>();
        var tables = new List<PowerPointTableModel>();

        if (slide?.CommonSlideData?.ShapeTree is { } tree)
        {
            foreach (var shape in tree.Descendants<P.Shape>())
            {
                if (shape.TextBody is not { } textBody)
                {
                    continue;
                }

                var paragraphs = textBody.Elements<A.Paragraph>()
                    .Select(ExtractParagraph)
                    .Where(p => p.Text.Length > 0 || p.Runs.Count > 0)
                    .ToList();

                if (paragraphs.Count > 0)
                {
                    var shapeName = shape.NonVisualShapeProperties?.NonVisualDrawingProperties?.Name?.Value ?? "Shape";
                    shapes.Add(new PowerPointShapeTextModel { ShapeName = shapeName, Paragraphs = paragraphs });
                }
            }

            foreach (var table in tree.Descendants<A.Table>())
            {
                tables.Add(ExtractTable(table));
            }
        }

        var notes = slidePart.NotesSlidePart?.NotesSlide is { } notesSlide
            ? notesSlide.Descendants<A.Paragraph>()
                .Select(ExtractParagraph)
                .Where(p => p.Text.Length > 0)
                .ToList()
            : [];

        var comments = slidePart.SlideCommentsPart?.CommentList?.Elements<P.Comment>()
            .Select(c => new PowerPointCommentModel(c.AuthorId?.Value.ToString() ?? string.Empty, c.Text?.Text ?? string.Empty))
            .ToList() ?? [];

        return new PowerPointSlideModel
        {
            SlideNumber = slideNo,
            IsHidden = isHidden,
            Shapes = shapes,
            Tables = tables,
            Notes = notes,
            Comments = comments,
        };
    }

    private static PowerPointParagraphModel ExtractParagraph(A.Paragraph paragraph)
    {
        var runs = new List<StyledRunModel>();
        foreach (var run in paragraph.Elements<A.Run>())
        {
            var text = run.Text?.Text ?? string.Empty;
            if (text.Length == 0)
            {
                continue;
            }

            runs.Add(new StyledRunModel(text, BuildRunFormatSignature(run.RunProperties)));
        }

        // Field 要素や直接の Text も含めた連結テキスト
        var fullText = string.Concat(paragraph.Descendants<A.Text>().Select(t => t.Text));

        return new PowerPointParagraphModel
        {
            Text = fullText,
            Runs = runs,
        };
    }

    private static PowerPointTableModel ExtractTable(A.Table table)
    {
        var rows = new List<IReadOnlyList<IReadOnlyList<PowerPointParagraphModel>>>();
        var maxCols = 0;

        foreach (var row in table.Elements<A.TableRow>())
        {
            var cells = new List<IReadOnlyList<PowerPointParagraphModel>>();
            foreach (var cell in row.Elements<A.TableCell>())
            {
                var paragraphs = cell.TextBody?.Elements<A.Paragraph>()
                    .Select(ExtractParagraph)
                    .ToList() ?? [];
                cells.Add(paragraphs);
            }

            if (cells.Count > maxCols)
            {
                maxCols = cells.Count;
            }

            rows.Add(cells);
        }

        return new PowerPointTableModel
        {
            RowCount = rows.Count,
            MaxColumnCount = maxCols,
            Rows = rows,
        };
    }

    private static string BuildRunFormatSignature(A.RunProperties? rp)
    {
        if (rp is null)
        {
            return string.Empty;
        }

        var parts = new List<string>();
        if (rp.Bold?.Value == true) parts.Add("B");
        if (rp.Italic?.Value == true) parts.Add("I");
        if (rp.Underline is { HasValue: true } uVal && uVal.Value != A.TextUnderlineValues.None) parts.Add($"U={uVal.Value}");
        if (rp.FontSize?.Value is { } sz) parts.Add($"SZ={sz}");
        if (rp.GetFirstChild<A.SolidFill>()?.RgbColorModelHex?.Val?.Value is { Length: > 0 } color) parts.Add($"C={color}");
        return string.Join(";", parts);
    }
}
