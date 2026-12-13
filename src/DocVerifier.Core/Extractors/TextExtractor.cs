using System.Text;
using DocVerifier.Core.Models;

namespace DocVerifier.Core.Extractors;

public sealed class TextExtractor : IDocumentExtractor
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly Encoding Cp932;

    static TextExtractor()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Cp932 = Encoding.GetEncoding(932, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    }

    private static readonly HashSet<string> CsvExtensions = new(StringComparer.OrdinalIgnoreCase) { ".csv", ".tsv" };

    public string FormatName => "Text";

    public IReadOnlyCollection<string> Extensions { get; } =
    [
        ".txt", ".md", ".log", ".json", ".xml", ".yaml", ".yml", ".ini", ".cfg", ".conf", ".config",
        ".toml", ".properties", ".env", ".sql", ".html", ".htm", ".ps1", ".bat", ".cmd", ".sh",
        ".cs", ".py", ".js", ".ts", ".java", ".go", ".rb", ".php", ".c", ".cpp", ".h",
        ".csv", ".tsv",
    ];

    public NormalizedDocument Extract(string relativePath, byte[] bytes)
    {
        var (text, encodingName, hasBom) = Decode(bytes);
        var (lines, lineEnding) = SplitLinesAndDetectEnding(text);

        var ext = Path.GetExtension(relativePath);
        CsvDocumentModel? csv = null;
        var format = FormatName;
        if (CsvExtensions.Contains(ext))
        {
            format = "CSV";
            csv = ParseCsv(text, ext.Equals(".tsv", StringComparison.OrdinalIgnoreCase));
        }

        return new NormalizedDocument
        {
            Format = format,
            RelativePath = relativePath,
            FileSha256 = ExtractorRegistry.ComputeSha256(bytes),
            FileSizeBytes = bytes.LongLength,
            Text = new TextDocumentModel
            {
                EncodingName = encodingName,
                HasBom = hasBom,
                LineEnding = lineEnding,
                Lines = lines,
                Csv = csv,
            },
        };
    }

    private static (string Text, string EncodingName, bool HasBom) Decode(byte[] bytes)
    {
        if (bytes.AsSpan().IndexOf((byte)0) >= 0)
        {
            throw new InvalidDataException("バイナリデータ（NUL バイト）を含むためテキストとして読めません。");
        }

        var hasBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        try
        {
            var decoded = StrictUtf8.GetString(bytes, hasBom ? 3 : 0, bytes.Length - (hasBom ? 3 : 0));
            return (decoded, hasBom ? "UTF-8 (BOM)" : "UTF-8", hasBom);
        }
        catch (DecoderFallbackException)
        {
        }

        try
        {
            var decoded = Cp932.GetString(bytes);
            return (decoded, "Shift_JIS (CP932)", false);
        }
        catch (DecoderFallbackException ex)
        {
            throw new InvalidDataException("UTF-8 / Shift_JIS のどちらでもデコードできません。", ex);
        }
    }

    private static (IReadOnlyList<string> Lines, string LineEnding) SplitLinesAndDetectEnding(string text)
    {
        var lines = new List<string>();
        var hasCrlf = false;
        var hasLf = false;
        var hasCr = false;

        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r')
            {
                lines.Add(text[start..i]);
                if (i + 1 < text.Length && text[i + 1] == '\n')
                {
                    hasCrlf = true;
                    i++;
                }
                else
                {
                    hasCr = true;
                }

                start = i + 1;
            }
            else if (text[i] == '\n')
            {
                lines.Add(text[start..i]);
                hasLf = true;
                start = i + 1;
            }
        }

        lines.Add(text[start..]);

        var kinds = (hasCrlf ? 1 : 0) + (hasLf ? 1 : 0) + (hasCr ? 1 : 0);
        var ending = kinds switch
        {
            0 => "None",
            > 1 => "Mixed",
            _ when hasCrlf => "CRLF",
            _ when hasLf => "LF",
            _ => "CR",
        };

        return (lines, ending);
    }

    private static CsvDocumentModel ParseCsv(string text, bool forceTab)
    {
        var firstLineEnd = text.IndexOfAny(['\r', '\n']);
        var firstLine = firstLineEnd >= 0 ? text[..firstLineEnd] : text;
        var delimiter = forceTab || (firstLine.Contains('\t') && !firstLine.Contains(',')) ? '\t' : ',';

        var rawRows = new List<IReadOnlyList<string>>();
        var unescapedRows = new List<IReadOnlyList<string>>();

        var currentRawRow = new List<string>();
        var currentUnescapedRow = new List<string>();
        var rawField = new StringBuilder();
        var unescapedField = new StringBuilder();
        var inQuotes = false;

        void CommitField()
        {
            currentRawRow.Add(rawField.ToString());
            currentUnescapedRow.Add(unescapedField.ToString());
            rawField.Clear();
            unescapedField.Clear();
        }

        void CommitRow()
        {
            CommitField();
            rawRows.Add(currentRawRow.ToList());
            unescapedRows.Add(currentUnescapedRow.ToList());
            currentRawRow.Clear();
            currentUnescapedRow.Clear();
        }

        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (inQuotes)
            {
                rawField.Append(ch);
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        rawField.Append('"');
                        unescapedField.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    unescapedField.Append(ch);
                }

                continue;
            }

            if (ch == '"' && rawField.Length == 0)
            {
                inQuotes = true;
                rawField.Append(ch);
            }
            else if (ch == delimiter)
            {
                CommitField();
            }
            else if (ch == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                CommitRow();
            }
            else if (ch == '\n')
            {
                CommitRow();
            }
            else
            {
                rawField.Append(ch);
                unescapedField.Append(ch);
            }
        }

        if (rawField.Length > 0 || currentRawRow.Count > 0)
        {
            CommitRow();
        }

        return new CsvDocumentModel
        {
            Delimiter = delimiter == '\t' ? "TAB" : ",",
            RawRows = rawRows,
            UnescapedRows = unescapedRows,
        };
    }
}
