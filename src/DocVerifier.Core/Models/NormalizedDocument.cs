namespace DocVerifier.Core.Models;

/// <summary>すべての文書形式に共通する正規化スナップショット。</summary>
public sealed class NormalizedDocument
{
    public required string Format { get; init; }

    public required string RelativePath { get; init; }

    public required string FileSha256 { get; init; }

    public required long FileSizeBytes { get; init; }

    public PackageIntegrityModel? PackageIntegrity { get; init; }

    public WordDocumentModel? Word { get; init; }

    public ExcelDocumentModel? Excel { get; init; }

    public PowerPointDocumentModel? PowerPoint { get; init; }

    public TextDocumentModel? Text { get; init; }
}

/// <summary>Office ZIP パッケージの整合性情報（Level 0 及び未抽出 XML 補完チェック）。</summary>
public sealed class PackageIntegrityModel
{
    /// <summary>OpenXmlValidator で検出されたスキーマエラー一覧（場所＋メッセージの正規化表現）。</summary>
    public required IReadOnlyList<string> ValidationErrors { get; init; }

    /// <summary>画像・埋め込みオブジェクト・VBA 等の非 XML バイナリパーツの SHA-256 マップ。</summary>
    public required IReadOnlyDictionary<string, string> BinaryPartHashes { get; init; }

    /// <summary>グラフ・SmartArt・モダンコメントなど、専用モデル未抽出の XML パーツの正規化内容。</summary>
    public required IReadOnlyDictionary<string, SupplementalXmlPart> SupplementalXmlParts { get; init; }
}

public sealed record SupplementalXmlPart(string NormalizedSha256, string ExtractedText);

public sealed class PackagePropertiesModel
{
    public string Creator { get; init; } = string.Empty;
    public string LastModifiedBy { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Subject { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Keywords { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Company { get; init; } = string.Empty;
    public string Manager { get; init; } = string.Empty;
}

public sealed record LinkModel(string PartUri, string RelationshipId, string Kind, string DecodedTarget, string RawTarget);

public sealed record StyledRunModel(string Text, string FormatSignature);

// --- Word ---

public sealed class WordDocumentModel
{
    public required PackagePropertiesModel Properties { get; init; }

    public required IReadOnlyList<WordBlockModel> BodyBlocks { get; init; }

    public required IReadOnlyList<WordPartBlocksModel> Headers { get; init; }

    public required IReadOnlyList<WordPartBlocksModel> Footers { get; init; }

    public required IReadOnlyList<WordBlockModel> Footnotes { get; init; }

    public required IReadOnlyList<WordBlockModel> Endnotes { get; init; }

    public required IReadOnlyList<WordCommentModel> Comments { get; init; }

    public required IReadOnlyList<LinkModel> Links { get; init; }
}

public sealed class WordPartBlocksModel
{
    public required string PartUri { get; init; }

    public required IReadOnlyList<WordBlockModel> Blocks { get; init; }
}

public sealed class WordBlockModel
{
    public required string Kind { get; init; } // "Paragraph" | "Table" | "TextBoxParagraph"

    public required string Location { get; init; }

    public WordParagraphModel? Paragraph { get; init; }

    public WordTableModel? Table { get; init; }
}

public sealed class WordParagraphModel
{
    public string StyleId { get; init; } = string.Empty;

    public required string Text { get; init; }

    public required IReadOnlyList<string> FieldCodes { get; init; }

    public required IReadOnlyList<StyledRunModel> Runs { get; init; }
}

public sealed class WordTableModel
{
    public required int RowCount { get; init; }

    public required int MaxColumnCount { get; init; }

    public required IReadOnlyList<IReadOnlyList<IReadOnlyList<WordParagraphModel>>> Rows { get; init; }
}

public sealed class WordCommentModel
{
    public required string Id { get; init; }

    public required string Author { get; init; }

    public required string Initials { get; init; }

    public required IReadOnlyList<WordParagraphModel> Paragraphs { get; init; }
}

// --- Excel ---

public sealed class ExcelDocumentModel
{
    public required PackagePropertiesModel Properties { get; init; }

    public required IReadOnlyList<ExcelDefinedNameModel> DefinedNames { get; init; }

    public required IReadOnlyList<ExcelSheetModel> Sheets { get; init; }

    public required IReadOnlyList<LinkModel> Links { get; init; }
}

public sealed record ExcelDefinedNameModel(string Name, string Formula, uint? LocalSheetId);

public sealed class ExcelSheetModel
{
    public required int Index { get; init; }

    public required string Name { get; init; }

    public required string State { get; init; } // "visible" | "hidden" | "veryHidden"

    public required IReadOnlyDictionary<string, ExcelCellModel> Cells { get; init; }

    public required IReadOnlyList<string> MergedCells { get; init; }

    public required IReadOnlyList<ExcelTableModel> Tables { get; init; }

    public required IReadOnlyDictionary<string, string> HeadersFooters { get; init; }

    public required IReadOnlyList<ExcelCommentModel> Comments { get; init; }

    public required IReadOnlyList<string> DrawingTexts { get; init; }
}

public sealed class ExcelCellModel
{
    /// <summary>正規化済みの論理型（SharedString と InlineString はどちらも "String"）。</summary>
    public required string LogicalType { get; init; }

    /// <summary>内部格納形式（SharedString / InlineString / Number / Boolean / Error / FormulaString 等）。</summary>
    public required string RawStorage { get; init; }

    public required string Value { get; init; }

    public string? Formula { get; init; }

    public uint? StyleIndex { get; init; }

    public IReadOnlyList<StyledRunModel>? RichTextRuns { get; init; }
}

public sealed record ExcelTableModel(string Name, string DisplayName, string Reference, uint HeaderRowCount, IReadOnlyList<string> Columns);

public sealed record ExcelCommentModel(string CellRef, string Author, string Text);

// --- PowerPoint ---

public sealed class PowerPointDocumentModel
{
    public required PackagePropertiesModel Properties { get; init; }

    public required IReadOnlyList<PowerPointSlideModel> Slides { get; init; }

    public required IReadOnlyList<PowerPointCommentAuthorModel> CommentAuthors { get; init; }

    public required IReadOnlyList<LinkModel> Links { get; init; }
}

public sealed class PowerPointSlideModel
{
    public required int SlideNumber { get; init; }

    public required bool IsHidden { get; init; }

    public required IReadOnlyList<PowerPointShapeTextModel> Shapes { get; init; }

    public required IReadOnlyList<PowerPointTableModel> Tables { get; init; }

    public required IReadOnlyList<PowerPointParagraphModel> Notes { get; init; }

    public required IReadOnlyList<PowerPointCommentModel> Comments { get; init; }
}

public sealed class PowerPointShapeTextModel
{
    public required string ShapeName { get; init; }

    public required IReadOnlyList<PowerPointParagraphModel> Paragraphs { get; init; }
}

public sealed class PowerPointParagraphModel
{
    public required string Text { get; init; }

    public required IReadOnlyList<StyledRunModel> Runs { get; init; }
}

public sealed class PowerPointTableModel
{
    public required int RowCount { get; init; }

    public required int MaxColumnCount { get; init; }

    public required IReadOnlyList<IReadOnlyList<IReadOnlyList<PowerPointParagraphModel>>> Rows { get; init; }
}

public sealed record PowerPointCommentModel(string AuthorId, string Text);

public sealed record PowerPointCommentAuthorModel(string Id, string Name, string Initials);

// --- Text / CSV ---

public sealed class TextDocumentModel
{
    public required string EncodingName { get; init; }

    public required bool HasBom { get; init; }

    public required string LineEnding { get; init; } // "CRLF" | "LF" | "CR" | "Mixed" | "None"

    public required IReadOnlyList<string> Lines { get; init; }

    public CsvDocumentModel? Csv { get; init; }
}

public sealed class CsvDocumentModel
{
    public required string Delimiter { get; init; }

    public required IReadOnlyList<IReadOnlyList<string>> RawRows { get; init; }

    public required IReadOnlyList<IReadOnlyList<string>> UnescapedRows { get; init; }
}
