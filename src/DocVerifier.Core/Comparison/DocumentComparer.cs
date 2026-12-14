using DocVerifier.Core.Models;

namespace DocVerifier.Core.Comparison;

/// <summary>
/// 正規化済み文書同士を比較し、Level 0〜3 の差分を収集する。
/// </summary>
public sealed class DocumentComparer
{
    public FileComparisonResult Compare(
        NormalizedDocument original,
        NormalizedDocument restored,
        VerifyOptions? options = null,
        string? originalFullPath = null,
        string? restoredFullPath = null)
    {
        options ??= new VerifyOptions();
        var diffs = new List<DiffItem>();

        if (!string.Equals(original.Format, restored.Format, StringComparison.OrdinalIgnoreCase))
        {
            diffs.Add(new DiffItem
            {
                Level = DiffLevel.Level0Integrity,
                Severity = DiffSeverity.Error,
                Category = "FormatMismatch",
                Location = "ファイル形式",
                Message = "元ファイルと復元ファイルの形式が異なります。",
                OriginalValue = original.Format,
                RestoredValue = restored.Format,
            });
        }
        else
        {
            if (original.PackageIntegrity is not null && restored.PackageIntegrity is not null)
            {
                ComparePackageIntegrity(original.PackageIntegrity, restored.PackageIntegrity, options, diffs);
            }

            if (original.Word is not null && restored.Word is not null)
            {
                CompareWord(original.Word, restored.Word, options, diffs);
            }
            else if (original.Excel is not null && restored.Excel is not null)
            {
                CompareExcel(original.Excel, restored.Excel, options, diffs);
            }
            else if (original.PowerPoint is not null && restored.PowerPoint is not null)
            {
                ComparePowerPoint(original.PowerPoint, restored.PowerPoint, options, diffs);
            }
            else if (original.Text is not null && restored.Text is not null)
            {
                CompareText(original.Text, restored.Text, diffs);
            }
            else if (string.Equals(original.Format, "Binary", StringComparison.Ordinal))
            {
                if (!string.Equals(original.FileSha256, restored.FileSha256, StringComparison.Ordinal))
                {
                    diffs.Add(new DiffItem
                    {
                        Level = DiffLevel.Level0Integrity,
                        Severity = DiffSeverity.Error,
                        Category = "BinaryHashMismatch",
                        Location = "バイナリ全体",
                        Message = "未対応形式のファイル内容（SHA-256）が一致しません。",
                        OriginalValue = original.FileSha256,
                        RestoredValue = restored.FileSha256,
                    });
                }
            }
        }

        var verdict = DetermineVerdict(diffs, options);
        return new FileComparisonResult
        {
            RelativePath = original.RelativePath,
            Format = original.Format,
            Verdict = verdict,
            OriginalFullPath = originalFullPath,
            RestoredFullPath = restoredFullPath,
            Diffs = diffs,
            OriginalNormalized = original,
            RestoredNormalized = restored,
        };
    }

    private static FileVerdict DetermineVerdict(List<DiffItem> diffs, VerifyOptions options)
    {
        if (diffs.Count == 0)
        {
            return FileVerdict.ExactMatch;
        }

        if (diffs.Any(d => d.Severity == DiffSeverity.Error))
        {
            return FileVerdict.Mismatch;
        }

        if (options.FailOnWarning && diffs.Any(d => d.Severity == DiffSeverity.Warning))
        {
            return FileVerdict.Mismatch;
        }

        return FileVerdict.MatchedWithExpectedDiffs;
    }

    // --- Level 0: Office Package Integrity ---

    private static void ComparePackageIntegrity(PackageIntegrityModel orig, PackageIntegrityModel rest, VerifyOptions options, List<DiffItem> diffs)
    {
        var origErrors = orig.ValidationErrors.ToHashSet(StringComparer.Ordinal);
        foreach (var err in rest.ValidationErrors)
        {
            if (!origErrors.Contains(err))
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level0Integrity,
                    Severity = DiffSeverity.Error,
                    Category = "NewSchemaValidationError",
                    Location = "Open XML スキーマ検証",
                    Message = "復元ファイルに新たな Open XML スキーマエラーが発生しています。",
                    RestoredValue = err,
                });
            }
        }

        var compat = options.Mode == VerificationMode.KawarimiCompat;
        var sanitized = orig.SanitizedParts.ToHashSet(StringComparer.OrdinalIgnoreCase);

        var allBinaryKeys = orig.BinaryPartHashes.Keys
            .Union(rest.BinaryPartHashes.Keys, StringComparer.OrdinalIgnoreCase)
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase);

        foreach (var key in allBinaryKeys)
        {
            var hasOrig = orig.BinaryPartHashes.TryGetValue(key, out var oHash);
            var hasRest = rest.BinaryPartHashes.TryGetValue(key, out var rHash);
            if (!hasRest && compat && sanitized.Contains(key))
            {
                diffs.Add(SanitizedPartRemoved(key, oHash));
            }
            else if (!hasRest)
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level0Integrity,
                    Severity = DiffSeverity.Error,
                    Category = "MissingBinaryPart",
                    Location = $"パッケージパーツ: {key}",
                    Message = "元ファイルに存在したバイナリパーツ（画像・埋め込み等）が復元ファイルから欠落しています。",
                    OriginalValue = oHash,
                });
            }
            else if (!hasOrig)
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level0Integrity,
                    Severity = DiffSeverity.Error,
                    Category = "ExtraBinaryPart",
                    Location = $"パッケージパーツ: {key}",
                    Message = "元ファイルに存在しないバイナリパーツが復元ファイルに追加されています。",
                    RestoredValue = rHash,
                });
            }
            else if (!string.Equals(oHash, rHash, StringComparison.Ordinal))
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level0Integrity,
                    Severity = DiffSeverity.Error,
                    Category = "BinaryPartModified",
                    Location = $"パッケージパーツ: {key}",
                    Message = "バイナリパーツ（画像・埋め込み等）のハッシュが一致しません。",
                    OriginalValue = oHash,
                    RestoredValue = rHash,
                });
            }
        }

        CompareXmlParts(orig, rest, compat, sanitized, diffs);
    }

    /// <summary>
    /// 全 XML パーツの突き合わせ（最後の砦）。構造化比較が見ていない場所（代替テキスト・変更履歴の削除文字・
    /// カスタムプロパティ・マスター・新形式コメント等）の差分もここで必ず検出する。
    /// compat モードでは KawarimiShiryo の仕様上の変化を打ち消した正規形で比較する。
    /// </summary>
    private static void CompareXmlParts(PackageIntegrityModel orig, PackageIntegrityModel rest, bool compat, HashSet<string> sanitized, List<DiffItem> diffs)
    {
        var allKeys = orig.XmlParts.Keys
            .Union(rest.XmlParts.Keys, StringComparer.OrdinalIgnoreCase)
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase);

        foreach (var key in allKeys)
        {
            orig.XmlParts.TryGetValue(key, out var o);
            rest.XmlParts.TryGetValue(key, out var r);

            var oXml = o is null ? null : compat ? o.CompatXml : o.CanonicalXml;
            var rXml = r is null ? null : compat ? r.CompatXml : r.CanonicalXml;

            // compat の正規形が空 = 「存在しないのと同じ」（参照がすべて削除された .rels、共有文字列テーブル）
            if (compat)
            {
                oXml = string.IsNullOrEmpty(oXml) ? null : oXml;
                rXml = string.IsNullOrEmpty(rXml) ? null : rXml;
            }

            if (oXml is null && rXml is null)
            {
                continue;
            }

            if (rXml is null)
            {
                diffs.Add(compat && sanitized.Contains(key)
                    ? SanitizedPartRemoved(key, null)
                    : new DiffItem
                    {
                        Level = DiffLevel.Level0Integrity,
                        Severity = DiffSeverity.Error,
                        Category = "MissingXmlPart",
                        Location = $"パッケージパーツ: {key}",
                        Message = "元ファイルに存在した XML パーツが復元ファイルから欠落しています。",
                        OriginalValue = Truncate(oXml!),
                    });
            }
            else if (oXml is null)
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level0Integrity,
                    Severity = DiffSeverity.Error,
                    Category = "ExtraXmlPart",
                    Location = $"パッケージパーツ: {key}",
                    Message = "元ファイルにない XML パーツが復元ファイルに追加されています。",
                    RestoredValue = Truncate(rXml),
                });
            }
            else if (!string.Equals(oXml, rXml, StringComparison.Ordinal))
            {
                var (oSnippet, rSnippet) = DifferenceSnippet(oXml, rXml);
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level0Integrity,
                    Severity = DiffSeverity.Error,
                    Category = "XmlPartModified",
                    Location = $"パッケージパーツ: {key}",
                    Message = compat
                        ? "XML パーツの内容が一致しません（KawarimiShiryo の仕様上の差分を除いた上での不一致）。"
                        : "XML パーツの内容が一致しません。",
                    OriginalValue = oSnippet,
                    RestoredValue = rSnippet,
                });
            }
        }
    }

    private static DiffItem SanitizedPartRemoved(string key, string? originalValue) => new()
    {
        Level = DiffLevel.Level0Integrity,
        Severity = DiffSeverity.Expected,
        Category = "SanitizedPartRemoved",
        Location = $"パッケージパーツ: {key}",
        Message = "KawarimiShiryo が書き出し時に削除するパーツ（サムネイル・人物一覧・グラフの埋め込みブック）のため復元されません（想定内差分）。",
        OriginalValue = originalValue,
    };

    private const int SnippetContext = 80;

    /// <summary>最初に食い違う位置の前後を切り出す。</summary>
    internal static (string Original, string Restored) DifferenceSnippet(string a, string b)
    {
        var i = 0;
        var max = Math.Min(a.Length, b.Length);
        while (i < max && a[i] == b[i])
        {
            i++;
        }

        var start = Math.Max(0, i - SnippetContext);
        return (Slice(a, start, i), Slice(b, start, i));

        static string Slice(string s, int start, int diffAt)
        {
            var end = Math.Min(s.Length, diffAt + SnippetContext);
            return (start > 0 ? "…" : string.Empty) + s[start..end] + (end < s.Length ? "…" : string.Empty);
        }
    }

    private static string Truncate(string s) => s.Length <= SnippetContext * 2 ? s : s[..(SnippetContext * 2)] + "…";

    // --- Common Office: Properties & Links ---

    private static void CompareProperties(PackagePropertiesModel orig, PackagePropertiesModel rest, VerifyOptions options, List<DiffItem> diffs)
    {
        Check("Creator", "プロパティ: 作成者", orig.Creator, rest.Creator);
        Check("LastModifiedBy", "プロパティ: 最終更新者", orig.LastModifiedBy, rest.LastModifiedBy);
        Check("Title", "プロパティ: タイトル", orig.Title, rest.Title);
        Check("Subject", "プロパティ: 件名", orig.Subject, rest.Subject);
        Check("Description", "プロパティ: 説明", orig.Description, rest.Description);
        Check("Keywords", "プロパティ: キーワード", orig.Keywords, rest.Keywords);
        Check("Category", "プロパティ: 分類", orig.Category, rest.Category);
        Check("Company", "プロパティ: 会社名", orig.Company, rest.Company);
        Check("Manager", "プロパティ: 管理者", orig.Manager, rest.Manager);

        void Check(string fieldKind, string location, string oVal, string rVal)
        {
            if (string.Equals(oVal, rVal, StringComparison.Ordinal))
            {
                return;
            }

            var isExpected = options.Mode == VerificationMode.KawarimiCompat &&
                             ExpectedDiffClassifier.IsForcedMaskMetadata(fieldKind, oVal, rVal);

            diffs.Add(new DiffItem
            {
                Level = DiffLevel.Level1Content,
                Severity = isExpected ? DiffSeverity.Expected : DiffSeverity.Error,
                Category = isExpected ? "ForcedMaskMetadata" : "PropertyMismatch",
                Location = location,
                Message = isExpected
                    ? "強制匿名化プロパティのため復元されません（KawarimiShiryo の仕様上の想定内差分）。"
                    : "ドキュメントプロパティが一致しません。",
                OriginalValue = oVal,
                RestoredValue = rVal,
            });
        }
    }

    private static void CompareLinks(IReadOnlyList<LinkModel> orig, IReadOnlyList<LinkModel> rest, VerifyOptions options, List<DiffItem> diffs)
    {
        var origMap = orig.ToDictionary(l => $"{l.PartUri}|{l.Kind}|{l.RelationshipId}", StringComparer.Ordinal);
        var restMap = rest.ToDictionary(l => $"{l.PartUri}|{l.Kind}|{l.RelationshipId}", StringComparer.Ordinal);

        foreach (var key in origMap.Keys.Union(restMap.Keys, StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal))
        {
            var hasO = origMap.TryGetValue(key, out var o);
            var hasR = restMap.TryGetValue(key, out var r);

            if (!hasR)
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level1Content,
                    Severity = DiffSeverity.Error,
                    Category = "MissingLink",
                    Location = $"リンク ({o!.PartUri} / {o.RelationshipId})",
                    Message = "元ファイルに存在したリンクが復元ファイルから欠落しています。",
                    OriginalValue = o.DecodedTarget,
                });
            }
            else if (!hasO)
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level1Content,
                    Severity = DiffSeverity.Error,
                    Category = "ExtraLink",
                    Location = $"リンク ({r!.PartUri} / {r.RelationshipId})",
                    Message = "元ファイルに存在しないリンクが復元ファイルに追加されています。",
                    RestoredValue = r.DecodedTarget,
                });
            }
            else if (!string.Equals(o!.DecodedTarget, r!.DecodedTarget, StringComparison.Ordinal))
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level1Content,
                    Severity = DiffSeverity.Error,
                    Category = "LinkTargetMismatch",
                    Location = $"リンク ({o.PartUri} / {o.RelationshipId})",
                    Message = "リンク先 URI が一致しません。",
                    OriginalValue = o.DecodedTarget,
                    RestoredValue = r.DecodedTarget,
                });
            }
            else if (!string.Equals(o.RawTarget, r.RawTarget, StringComparison.Ordinal))
            {
                var isExpected = options.Mode == VerificationMode.KawarimiCompat;
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level2StructureAndStyle,
                    Severity = isExpected ? DiffSeverity.Expected : DiffSeverity.Warning,
                    Category = "LinkUriEncodingDiff",
                    Location = $"リンク ({o.PartUri} / {o.RelationshipId})",
                    Message = "リンクのデコード後は一致していますが、パーセントエンコード表現が異なります。",
                    OriginalValue = o.RawTarget,
                    RestoredValue = r.RawTarget,
                });
            }
        }
    }

    // --- Word ---

    private static void CompareWord(WordDocumentModel orig, WordDocumentModel rest, VerifyOptions options, List<DiffItem> diffs)
    {
        CompareProperties(orig.Properties, rest.Properties, options, diffs);
        CompareLinks(orig.Links, rest.Links, options, diffs);

        CompareWordBlocks("本文", orig.BodyBlocks, rest.BodyBlocks, diffs);
        CompareWordParts("ヘッダー", orig.Headers, rest.Headers, diffs);
        CompareWordParts("フッター", orig.Footers, rest.Footers, diffs);
        CompareWordBlocks("脚注", orig.Footnotes, rest.Footnotes, diffs);
        CompareWordBlocks("文末脚注", orig.Endnotes, rest.Endnotes, diffs);
        CompareWordComments(orig.Comments, rest.Comments, options, diffs);
    }

    private static void CompareWordParts(string label, IReadOnlyList<WordPartBlocksModel> orig, IReadOnlyList<WordPartBlocksModel> rest, List<DiffItem> diffs)
    {
        var origMap = orig.ToDictionary(p => p.PartUri, StringComparer.OrdinalIgnoreCase);
        var restMap = rest.ToDictionary(p => p.PartUri, StringComparer.OrdinalIgnoreCase);

        foreach (var uri in origMap.Keys.Union(restMap.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            var hasO = origMap.TryGetValue(uri, out var o);
            var hasR = restMap.TryGetValue(uri, out var r);

            if (!hasR)
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level1Content,
                    Severity = DiffSeverity.Error,
                    Category = "MissingPart",
                    Location = $"{label} ({uri})",
                    Message = $"元ファイルに存在した{label}パーツが復元ファイルから欠落しています。",
                });
            }
            else if (!hasO)
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level1Content,
                    Severity = DiffSeverity.Error,
                    Category = "ExtraPart",
                    Location = $"{label} ({uri})",
                    Message = $"元ファイルにない{label}パーツが復元ファイルに追加されています。",
                });
            }
            else
            {
                CompareWordBlocks($"{label}({uri})", o!.Blocks, r!.Blocks, diffs);
            }
        }
    }

    private static void CompareWordBlocks(string scope, IReadOnlyList<WordBlockModel> orig, IReadOnlyList<WordBlockModel> rest, List<DiffItem> diffs)
    {
        if (orig.Count != rest.Count)
        {
            diffs.Add(new DiffItem
            {
                Level = DiffLevel.Level2StructureAndStyle,
                Severity = DiffSeverity.Error,
                Category = "BlockCountMismatch",
                Location = scope,
                Message = "段落・表などのブロック数が一致しません。",
                OriginalValue = orig.Count.ToString(),
                RestoredValue = rest.Count.ToString(),
            });
        }

        var count = Math.Min(orig.Count, rest.Count);
        for (var i = 0; i < count; i++)
        {
            var o = orig[i];
            var r = rest[i];

            if (!string.Equals(o.Kind, r.Kind, StringComparison.Ordinal))
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level2StructureAndStyle,
                    Severity = DiffSeverity.Error,
                    Category = "BlockKindMismatch",
                    Location = o.Location,
                    Message = "ブロックの種類（段落/表など）が一致しません。",
                    OriginalValue = o.Kind,
                    RestoredValue = r.Kind,
                });
                continue;
            }

            if (o.Paragraph is not null && r.Paragraph is not null)
            {
                CompareWordParagraph(o.Location, o.Paragraph, r.Paragraph, diffs);
            }
            else if (o.Table is not null && r.Table is not null)
            {
                CompareWordTable(o.Location, o.Table, r.Table, diffs);
            }
        }
    }

    private static void CompareWordParagraph(string location, WordParagraphModel orig, WordParagraphModel rest, List<DiffItem> diffs)
    {
        if (!string.Equals(orig.Text, rest.Text, StringComparison.Ordinal))
        {
            diffs.Add(new DiffItem
            {
                Level = DiffLevel.Level1Content,
                Severity = DiffSeverity.Error,
                Category = "ParagraphTextMismatch",
                Location = location,
                Message = "段落テキストが一致しません。",
                OriginalValue = orig.Text,
                RestoredValue = rest.Text,
            });
        }
        else if (!RunsEqual(orig.Runs, rest.Runs))
        {
            diffs.Add(new DiffItem
            {
                Level = DiffLevel.Level2StructureAndStyle,
                Severity = DiffSeverity.Warning,
                Category = "RunFormatDiff",
                Location = location,
                Message = "段落テキストは一致していますが、Run の分割または部分書式が変化しています。",
                OriginalValue = FormatRuns(orig.Runs),
                RestoredValue = FormatRuns(rest.Runs),
            });
        }

        if (!string.Equals(orig.StyleId, rest.StyleId, StringComparison.Ordinal))
        {
            diffs.Add(new DiffItem
            {
                Level = DiffLevel.Level2StructureAndStyle,
                Severity = DiffSeverity.Warning,
                Category = "ParagraphStyleMismatch",
                Location = location,
                Message = "段落スタイル ID が一致しません。",
                OriginalValue = orig.StyleId,
                RestoredValue = rest.StyleId,
            });
        }

        if (!orig.FieldCodes.SequenceEqual(rest.FieldCodes, StringComparer.Ordinal))
        {
            diffs.Add(new DiffItem
            {
                Level = DiffLevel.Level1Content,
                Severity = DiffSeverity.Error,
                Category = "FieldCodeMismatch",
                Location = $"{location} フィールド",
                Message = "フィールドコードが一致しません。",
                OriginalValue = string.Join(" | ", orig.FieldCodes),
                RestoredValue = string.Join(" | ", rest.FieldCodes),
            });
        }
    }

    private static void CompareWordTable(string location, WordTableModel orig, WordTableModel rest, List<DiffItem> diffs)
    {
        if (orig.RowCount != rest.RowCount || orig.MaxColumnCount != rest.MaxColumnCount)
        {
            diffs.Add(new DiffItem
            {
                Level = DiffLevel.Level2StructureAndStyle,
                Severity = DiffSeverity.Error,
                Category = "TableDimensionsMismatch",
                Location = location,
                Message = "表の行数または列数が一致しません。",
                OriginalValue = $"{orig.RowCount}行 x {orig.MaxColumnCount}列",
                RestoredValue = $"{rest.RowCount}行 x {rest.MaxColumnCount}列",
            });
        }

        var rowCount = Math.Min(orig.Rows.Count, rest.Rows.Count);
        for (var r = 0; r < rowCount; r++)
        {
            var colCount = Math.Min(orig.Rows[r].Count, rest.Rows[r].Count);
            for (var c = 0; c < colCount; c++)
            {
                var oCell = orig.Rows[r][c];
                var rCell = rest.Rows[r][c];
                var cellLoc = $"{location} {r + 1}行{c + 1}列";

                if (oCell.Count != rCell.Count)
                {
                    diffs.Add(new DiffItem
                    {
                        Level = DiffLevel.Level1Content,
                        Severity = DiffSeverity.Error,
                        Category = "TableCellParagraphCountMismatch",
                        Location = cellLoc,
                        Message = "表セル内の段落数が一致しません。",
                        OriginalValue = string.Join("\n", oCell.Select(p => p.Text)),
                        RestoredValue = string.Join("\n", rCell.Select(p => p.Text)),
                    });
                    continue;
                }

                for (var p = 0; p < oCell.Count; p++)
                {
                    var pLoc = oCell.Count == 1 ? cellLoc : $"{cellLoc} 段落{p + 1}";
                    CompareWordParagraph(pLoc, oCell[p], rCell[p], diffs);
                }
            }
        }
    }

    private static void CompareWordComments(IReadOnlyList<WordCommentModel> orig, IReadOnlyList<WordCommentModel> rest, VerifyOptions options, List<DiffItem> diffs)
    {
        if (orig.Count != rest.Count)
        {
            diffs.Add(new DiffItem
            {
                Level = DiffLevel.Level1Content,
                Severity = DiffSeverity.Error,
                Category = "CommentCountMismatch",
                Location = "コメント",
                Message = "コメント件数が一致しません。",
                OriginalValue = orig.Count.ToString(),
                RestoredValue = rest.Count.ToString(),
            });
        }

        var count = Math.Min(orig.Count, rest.Count);
        for (var i = 0; i < count; i++)
        {
            var o = orig[i];
            var r = rest[i];
            var loc = $"コメント {i + 1} (id={o.Id})";

            CheckCommentMeta("CommentAuthor", $"{loc} 作成者", o.Author, r.Author, options, diffs);
            CheckCommentMeta("CommentInitials", $"{loc} 頭文字", o.Initials, r.Initials, options, diffs);

            var oText = string.Join("\n", o.Paragraphs.Select(p => p.Text));
            var rText = string.Join("\n", r.Paragraphs.Select(p => p.Text));
            if (!string.Equals(oText, rText, StringComparison.Ordinal))
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level1Content,
                    Severity = DiffSeverity.Error,
                    Category = "CommentTextMismatch",
                    Location = loc,
                    Message = "コメント本文が一致しません。",
                    OriginalValue = oText,
                    RestoredValue = rText,
                });
            }
        }
    }

    private static void CheckCommentMeta(string fieldKind, string location, string orig, string rest, VerifyOptions options, List<DiffItem> diffs)
    {
        if (string.Equals(orig, rest, StringComparison.Ordinal))
        {
            return;
        }

        var isExpected = options.Mode == VerificationMode.KawarimiCompat &&
                         ExpectedDiffClassifier.IsForcedMaskMetadata(fieldKind, orig, rest);

        diffs.Add(new DiffItem
        {
            Level = DiffLevel.Level1Content,
            Severity = isExpected ? DiffSeverity.Expected : DiffSeverity.Error,
            Category = isExpected ? "ForcedMaskMetadata" : "CommentMetadataMismatch",
            Location = location,
            Message = isExpected
                ? "コメント作成者メタデータは強制匿名化のため復元されません（想定内差分）。"
                : "コメント作成者メタデータが一致しません。",
            OriginalValue = orig,
            RestoredValue = rest,
        });
    }

    // --- Excel ---

    private static void CompareExcel(ExcelDocumentModel orig, ExcelDocumentModel rest, VerifyOptions options, List<DiffItem> diffs)
    {
        CompareProperties(orig.Properties, rest.Properties, options, diffs);
        CompareLinks(orig.Links, rest.Links, options, diffs);
        CompareExcelDefinedNames(orig.DefinedNames, rest.DefinedNames, options, diffs);

        if (orig.Sheets.Count != rest.Sheets.Count)
        {
            diffs.Add(new DiffItem
            {
                Level = DiffLevel.Level1Content,
                Severity = DiffSeverity.Error,
                Category = "SheetCountMismatch",
                Location = "ワークブック",
                Message = "シート数が一致しません。",
                OriginalValue = string.Join(", ", orig.Sheets.Select(s => s.Name)),
                RestoredValue = string.Join(", ", rest.Sheets.Select(s => s.Name)),
            });
        }

        var sheetCount = Math.Min(orig.Sheets.Count, rest.Sheets.Count);
        for (var i = 0; i < sheetCount; i++)
        {
            CompareExcelSheet(orig.Sheets[i], rest.Sheets[i], options, diffs);
        }
    }

    private static void CompareExcelDefinedNames(
        IReadOnlyList<ExcelDefinedNameModel> orig,
        IReadOnlyList<ExcelDefinedNameModel> rest,
        VerifyOptions options,
        List<DiffItem> diffs)
    {
        var oMap = orig.ToDictionary(d => $"{d.Name}#{d.LocalSheetId}", StringComparer.Ordinal);
        var rMap = rest.ToDictionary(d => $"{d.Name}#{d.LocalSheetId}", StringComparer.Ordinal);

        foreach (var key in oMap.Keys.Union(rMap.Keys, StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal))
        {
            var hasO = oMap.TryGetValue(key, out var o);
            var hasR = rMap.TryGetValue(key, out var r);

            if (!hasR)
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level1Content,
                    Severity = DiffSeverity.Error,
                    Category = "MissingDefinedName",
                    Location = $"名前定義: {o!.Name}",
                    Message = "元ファイルに存在した名前定義が復元ファイルにありません。",
                    OriginalValue = o.Formula,
                });
            }
            else if (!hasO)
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level1Content,
                    Severity = DiffSeverity.Error,
                    Category = "ExtraDefinedName",
                    Location = $"名前定義: {r!.Name}",
                    Message = "元ファイルにない名前定義が復元ファイルに追加されています。",
                    RestoredValue = r.Formula,
                });
            }
            else if (!string.Equals(o!.Formula, r!.Formula, StringComparison.Ordinal))
            {
                var isQuoteOnly = options.Mode == VerificationMode.KawarimiCompat &&
                                  ExpectedDiffClassifier.IsExcelFormulaSheetQuoteOnly(o.Formula, r.Formula);
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level1Content,
                    Severity = isQuoteOnly ? DiffSeverity.Expected : DiffSeverity.Error,
                    Category = isQuoteOnly ? "ExcelFormulaSheetQuote" : "DefinedNameMismatch",
                    Location = $"名前定義: {o.Name}",
                    Message = isQuoteOnly
                        ? "シート名参照のクォート形式のみが変化しています（想定内差分）。"
                        : "名前定義の数式が一致しません。",
                    OriginalValue = o.Formula,
                    RestoredValue = r.Formula,
                });
            }
        }
    }

    private static void CompareExcelSheet(ExcelSheetModel orig, ExcelSheetModel rest, VerifyOptions options, List<DiffItem> diffs)
    {
        var sheetLabel = orig.Name;

        if (!string.Equals(orig.Name, rest.Name, StringComparison.Ordinal))
        {
            diffs.Add(new DiffItem
            {
                Level = DiffLevel.Level1Content,
                Severity = DiffSeverity.Error,
                Category = "SheetNameMismatch",
                Location = $"シート #{orig.Index}",
                Message = "シート名が一致しません。",
                OriginalValue = orig.Name,
                RestoredValue = rest.Name,
            });
        }

        if (!string.Equals(orig.State, rest.State, StringComparison.OrdinalIgnoreCase))
        {
            diffs.Add(new DiffItem
            {
                Level = DiffLevel.Level2StructureAndStyle,
                Severity = DiffSeverity.Error,
                Category = "SheetStateMismatch",
                Location = $"シート {sheetLabel}",
                Message = "シートの表示/非表示状態が一致しません。",
                OriginalValue = orig.State,
                RestoredValue = rest.State,
            });
        }

        var allRefs = orig.Cells.Keys
            .Union(rest.Cells.Keys, StringComparer.Ordinal)
            .OrderBy(k => k, Extractors.ExcelExtractor.CellReferenceComparer.Instance);

        foreach (var cellRef in allRefs)
        {
            var loc = $"{sheetLabel}!{cellRef}";
            var hasO = orig.Cells.TryGetValue(cellRef, out var o);
            var hasR = rest.Cells.TryGetValue(cellRef, out var r);

            if (!hasR)
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level1Content,
                    Severity = DiffSeverity.Error,
                    Category = "MissingCell",
                    Location = loc,
                    Message = "元ファイルに存在したセル値が復元ファイルから欠落しています。",
                    OriginalValue = FormatCell(o!),
                });
                continue;
            }

            if (!hasO)
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level1Content,
                    Severity = DiffSeverity.Error,
                    Category = "ExtraCell",
                    Location = loc,
                    Message = "元ファイルに存在しないセル値が復元ファイルに追加されています。",
                    RestoredValue = FormatCell(r!),
                });
                continue;
            }

            if (!string.Equals(o!.LogicalType, r!.LogicalType, StringComparison.Ordinal))
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level1Content,
                    Severity = DiffSeverity.Error,
                    Category = "CellTypeMismatch",
                    Location = loc,
                    Message = "セルのデータ型が一致しません。",
                    OriginalValue = $"{o.LogicalType}: {o.Value}",
                    RestoredValue = $"{r.LogicalType}: {r.Value}",
                });
            }
            else if (!string.Equals(o.Value, r.Value, StringComparison.Ordinal))
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level1Content,
                    Severity = DiffSeverity.Error,
                    Category = "CellValueMismatch",
                    Location = loc,
                    Message = "セルの値が一致しません。",
                    OriginalValue = o.Value,
                    RestoredValue = r.Value,
                });
            }
            else if (!string.Equals(o.RawStorage, r.RawStorage, StringComparison.Ordinal))
            {
                var isExpectedInline = options.Mode == VerificationMode.KawarimiCompat &&
                                       ExpectedDiffClassifier.IsExcelInlineStringConversion(o, r);
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level2StructureAndStyle,
                    Severity = isExpectedInline ? DiffSeverity.Expected : DiffSeverity.Warning,
                    Category = isExpectedInline ? "ExcelInlineStringConversion" : "CellStorageDiff",
                    Location = loc,
                    Message = isExpectedInline
                        ? "セル値は一致していますが、SharedString から InlineString に切り替わっています（KawarimiShiryo の仕様上の想定内差分）。"
                        : "セル値は一致していますが、XML 内の格納形式が異なります。",
                    OriginalValue = o.RawStorage,
                    RestoredValue = r.RawStorage,
                });
            }

            if (!string.Equals(o.Formula, r.Formula, StringComparison.Ordinal))
            {
                var isQuoteOnly = options.Mode == VerificationMode.KawarimiCompat &&
                                  o.Formula is not null && r.Formula is not null &&
                                  ExpectedDiffClassifier.IsExcelFormulaSheetQuoteOnly(o.Formula, r.Formula);
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level1Content,
                    Severity = isQuoteOnly ? DiffSeverity.Expected : DiffSeverity.Error,
                    Category = isQuoteOnly ? "ExcelFormulaSheetQuote" : "CellFormulaMismatch",
                    Location = $"{loc} (数式)",
                    Message = isQuoteOnly
                        ? "数式内のシート名参照クォート形式のみが変化しています（想定内差分）。"
                        : "セルの数式が一致しません。",
                    OriginalValue = o.Formula ?? "(なし)",
                    RestoredValue = r.Formula ?? "(なし)",
                });
            }

            if (o.StyleIndex != r.StyleIndex)
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level2StructureAndStyle,
                    Severity = DiffSeverity.Warning,
                    Category = "CellStyleMismatch",
                    Location = loc,
                    Message = "セルのスタイルインデックスが変化しています。",
                    OriginalValue = o.StyleIndex?.ToString() ?? "(なし)",
                    RestoredValue = r.StyleIndex?.ToString() ?? "(なし)",
                });
            }

            if (string.Equals(o.Value, r.Value, StringComparison.Ordinal) &&
                (o.RichTextRuns is not null || r.RichTextRuns is not null) &&
                !RunsEqual(o.RichTextRuns ?? [], r.RichTextRuns ?? []))
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level2StructureAndStyle,
                    Severity = DiffSeverity.Warning,
                    Category = "RichTextRunDiff",
                    Location = loc,
                    Message = "セル文字列は一致していますが、リッチテキストの Run 分割/書式が変化しています。",
                    OriginalValue = FormatRuns(o.RichTextRuns ?? []),
                    RestoredValue = FormatRuns(r.RichTextRuns ?? []),
                });
            }
        }

        if (!orig.MergedCells.SequenceEqual(rest.MergedCells, StringComparer.Ordinal))
        {
            diffs.Add(new DiffItem
            {
                Level = DiffLevel.Level2StructureAndStyle,
                Severity = DiffSeverity.Error,
                Category = "MergedCellsMismatch",
                Location = $"{sheetLabel} 結合セル",
                Message = "結合セルの構成が一致しません。",
                OriginalValue = string.Join(", ", orig.MergedCells),
                RestoredValue = string.Join(", ", rest.MergedCells),
            });
        }

        CompareExcelTables(sheetLabel, orig.Tables, rest.Tables, diffs);
        CompareStringDictionary($"{sheetLabel} ヘッダー・フッター", "HeaderFooterMismatch", orig.HeadersFooters, rest.HeadersFooters, diffs);
        CompareExcelComments(sheetLabel, orig.Comments, rest.Comments, options, diffs);
        CompareStringList($"{sheetLabel} 図形", "DrawingTextMismatch", orig.DrawingTexts, rest.DrawingTexts, diffs);
    }

    private static void CompareExcelTables(string sheetLabel, IReadOnlyList<ExcelTableModel> orig, IReadOnlyList<ExcelTableModel> rest, List<DiffItem> diffs)
    {
        if (orig.Count != rest.Count)
        {
            diffs.Add(new DiffItem
            {
                Level = DiffLevel.Level2StructureAndStyle,
                Severity = DiffSeverity.Error,
                Category = "ExcelTableCountMismatch",
                Location = $"{sheetLabel} テーブル",
                Message = "Excel テーブルの個数が一致しません。",
                OriginalValue = orig.Count.ToString(),
                RestoredValue = rest.Count.ToString(),
            });
        }

        var count = Math.Min(orig.Count, rest.Count);
        for (var i = 0; i < count; i++)
        {
            var o = orig[i];
            var r = rest[i];
            var loc = $"{sheetLabel} テーブル {o.DisplayName}";

            if (!string.Equals(o.Reference, r.Reference, StringComparison.Ordinal) ||
                !o.Columns.SequenceEqual(r.Columns, StringComparer.Ordinal))
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level1Content,
                    Severity = DiffSeverity.Error,
                    Category = "ExcelTableMismatch",
                    Location = loc,
                    Message = "Excel テーブルの範囲または列名が一致しません。",
                    OriginalValue = $"{o.Reference} [{string.Join(", ", o.Columns)}]",
                    RestoredValue = $"{r.Reference} [{string.Join(", ", r.Columns)}]",
                });
            }
        }
    }

    private static void CompareExcelComments(
        string sheetLabel,
        IReadOnlyList<ExcelCommentModel> orig,
        IReadOnlyList<ExcelCommentModel> rest,
        VerifyOptions options,
        List<DiffItem> diffs)
    {
        var oMap = orig.ToDictionary(c => c.CellRef, StringComparer.Ordinal);
        var rMap = rest.ToDictionary(c => c.CellRef, StringComparer.Ordinal);

        foreach (var cellRef in oMap.Keys.Union(rMap.Keys, StringComparer.Ordinal).OrderBy(k => k, Extractors.ExcelExtractor.CellReferenceComparer.Instance))
        {
            var loc = $"{sheetLabel}!{cellRef} コメント";
            var hasO = oMap.TryGetValue(cellRef, out var o);
            var hasR = rMap.TryGetValue(cellRef, out var r);

            if (!hasR)
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level1Content,
                    Severity = DiffSeverity.Error,
                    Category = "MissingComment",
                    Location = loc,
                    Message = "コメントが復元ファイルから欠落しています。",
                    OriginalValue = o!.Text,
                });
            }
            else if (!hasO)
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level1Content,
                    Severity = DiffSeverity.Error,
                    Category = "ExtraComment",
                    Location = loc,
                    Message = "元ファイルにないコメントが復元ファイルに追加されています。",
                    RestoredValue = r!.Text,
                });
            }
            else
            {
                CheckCommentMeta("CommentAuthor", $"{loc} 作成者", o!.Author, r!.Author, options, diffs);
                if (!string.Equals(o.Text, r.Text, StringComparison.Ordinal))
                {
                    diffs.Add(new DiffItem
                    {
                        Level = DiffLevel.Level1Content,
                        Severity = DiffSeverity.Error,
                        Category = "CommentTextMismatch",
                        Location = loc,
                        Message = "コメント本文が一致しません。",
                        OriginalValue = o.Text,
                        RestoredValue = r.Text,
                    });
                }
            }
        }
    }

    // --- PowerPoint ---

    private static void ComparePowerPoint(PowerPointDocumentModel orig, PowerPointDocumentModel rest, VerifyOptions options, List<DiffItem> diffs)
    {
        CompareProperties(orig.Properties, rest.Properties, options, diffs);
        CompareLinks(orig.Links, rest.Links, options, diffs);

        var authorCount = Math.Max(orig.CommentAuthors.Count, rest.CommentAuthors.Count);
        for (var i = 0; i < authorCount; i++)
        {
            if (i >= rest.CommentAuthors.Count)
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level1Content,
                    Severity = DiffSeverity.Error,
                    Category = "MissingCommentAuthor",
                    Location = $"コメント作成者 #{i + 1}",
                    Message = "コメント作成者情報が欠落しています。",
                    OriginalValue = orig.CommentAuthors[i].Name,
                });
                continue;
            }

            if (i >= orig.CommentAuthors.Count)
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level1Content,
                    Severity = DiffSeverity.Error,
                    Category = "ExtraCommentAuthor",
                    Location = $"コメント作成者 #{i + 1}",
                    Message = "元ファイルにないコメント作成者情報が追加されています。",
                    RestoredValue = rest.CommentAuthors[i].Name,
                });
                continue;
            }

            var oa = orig.CommentAuthors[i];
            var ra = rest.CommentAuthors[i];
            CheckCommentMeta("CommentAuthor", $"コメント作成者 #{i + 1} 名前", oa.Name, ra.Name, options, diffs);
            CheckCommentMeta("CommentInitials", $"コメント作成者 #{i + 1} 頭文字", oa.Initials, ra.Initials, options, diffs);
        }

        if (orig.Slides.Count != rest.Slides.Count)
        {
            diffs.Add(new DiffItem
            {
                Level = DiffLevel.Level1Content,
                Severity = DiffSeverity.Error,
                Category = "SlideCountMismatch",
                Location = "プレゼンテーション",
                Message = "スライド枚数が一致しません。",
                OriginalValue = orig.Slides.Count.ToString(),
                RestoredValue = rest.Slides.Count.ToString(),
            });
        }

        var slideCount = Math.Min(orig.Slides.Count, rest.Slides.Count);
        for (var i = 0; i < slideCount; i++)
        {
            ComparePowerPointSlide(orig.Slides[i], rest.Slides[i], diffs);
        }
    }

    private static void ComparePowerPointSlide(PowerPointSlideModel orig, PowerPointSlideModel rest, List<DiffItem> diffs)
    {
        var prefix = $"スライド {orig.SlideNumber}";

        if (orig.IsHidden != rest.IsHidden)
        {
            diffs.Add(new DiffItem
            {
                Level = DiffLevel.Level2StructureAndStyle,
                Severity = DiffSeverity.Error,
                Category = "SlideHiddenStateMismatch",
                Location = prefix,
                Message = "スライドの非表示設定が一致しません。",
                OriginalValue = orig.IsHidden ? "非表示" : "表示",
                RestoredValue = rest.IsHidden ? "非表示" : "表示",
            });
        }

        if (orig.Shapes.Count != rest.Shapes.Count)
        {
            diffs.Add(new DiffItem
            {
                Level = DiffLevel.Level2StructureAndStyle,
                Severity = DiffSeverity.Error,
                Category = "ShapeCountMismatch",
                Location = $"{prefix} 図形",
                Message = "テキストを持つ図形の数が一致しません。",
                OriginalValue = orig.Shapes.Count.ToString(),
                RestoredValue = rest.Shapes.Count.ToString(),
            });
        }

        var shapeCount = Math.Min(orig.Shapes.Count, rest.Shapes.Count);
        for (var s = 0; s < shapeCount; s++)
        {
            var os = orig.Shapes[s];
            var rs = rest.Shapes[s];
            ComparePptParagraphList($"{prefix} 図形({os.ShapeName})", os.Paragraphs, rs.Paragraphs, diffs);
        }

        if (orig.Tables.Count != rest.Tables.Count)
        {
            diffs.Add(new DiffItem
            {
                Level = DiffLevel.Level2StructureAndStyle,
                Severity = DiffSeverity.Error,
                Category = "TableCountMismatch",
                Location = $"{prefix} 表",
                Message = "表の個数が一致しません。",
                OriginalValue = orig.Tables.Count.ToString(),
                RestoredValue = rest.Tables.Count.ToString(),
            });
        }

        var tableCount = Math.Min(orig.Tables.Count, rest.Tables.Count);
        for (var t = 0; t < tableCount; t++)
        {
            var ot = orig.Tables[t];
            var rt = rest.Tables[t];
            var tLoc = $"{prefix} 表 {t + 1}";

            if (ot.RowCount != rt.RowCount || ot.MaxColumnCount != rt.MaxColumnCount)
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level2StructureAndStyle,
                    Severity = DiffSeverity.Error,
                    Category = "TableDimensionsMismatch",
                    Location = tLoc,
                    Message = "表の行列数が一致しません。",
                    OriginalValue = $"{ot.RowCount}行 x {ot.MaxColumnCount}列",
                    RestoredValue = $"{rt.RowCount}行 x {rt.MaxColumnCount}列",
                });
            }

            var rows = Math.Min(ot.Rows.Count, rt.Rows.Count);
            for (var r = 0; r < rows; r++)
            {
                var cols = Math.Min(ot.Rows[r].Count, rt.Rows[r].Count);
                for (var c = 0; c < cols; c++)
                {
                    ComparePptParagraphList($"{tLoc} {r + 1}行{c + 1}列", ot.Rows[r][c], rt.Rows[r][c], diffs);
                }
            }
        }

        ComparePptParagraphList($"{prefix} ノート", orig.Notes, rest.Notes, diffs);
        CompareStringList($"{prefix} コメント", "CommentTextMismatch",
            orig.Comments.Select(c => c.Text).ToList(),
            rest.Comments.Select(c => c.Text).ToList(),
            diffs);
    }

    private static void ComparePptParagraphList(
        string location,
        IReadOnlyList<PowerPointParagraphModel> orig,
        IReadOnlyList<PowerPointParagraphModel> rest,
        List<DiffItem> diffs)
    {
        if (orig.Count != rest.Count)
        {
            diffs.Add(new DiffItem
            {
                Level = DiffLevel.Level1Content,
                Severity = DiffSeverity.Error,
                Category = "ParagraphCountMismatch",
                Location = location,
                Message = "段落数が一致しません。",
                OriginalValue = string.Join("\n", orig.Select(p => p.Text)),
                RestoredValue = string.Join("\n", rest.Select(p => p.Text)),
            });
            return;
        }

        for (var i = 0; i < orig.Count; i++)
        {
            var pLoc = orig.Count == 1 ? location : $"{location} 段落{i + 1}";
            if (!string.Equals(orig[i].Text, rest[i].Text, StringComparison.Ordinal))
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level1Content,
                    Severity = DiffSeverity.Error,
                    Category = "SlideTextMismatch",
                    Location = pLoc,
                    Message = "テキストが一致しません。",
                    OriginalValue = orig[i].Text,
                    RestoredValue = rest[i].Text,
                });
            }
            else if (!RunsEqual(orig[i].Runs, rest[i].Runs))
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level2StructureAndStyle,
                    Severity = DiffSeverity.Warning,
                    Category = "RunFormatDiff",
                    Location = pLoc,
                    Message = "テキストは一致していますが、Run の分割または部分書式が変化しています。",
                    OriginalValue = FormatRuns(orig[i].Runs),
                    RestoredValue = FormatRuns(rest[i].Runs),
                });
            }
        }
    }

    // --- Text / CSV ---

    private static void CompareText(TextDocumentModel orig, TextDocumentModel rest, List<DiffItem> diffs)
    {
        if (!string.Equals(orig.EncodingName, rest.EncodingName, StringComparison.Ordinal))
        {
            diffs.Add(new DiffItem
            {
                Level = DiffLevel.Level0Integrity,
                Severity = DiffSeverity.Error,
                Category = "EncodingMismatch",
                Location = "文字コード",
                Message = "文字コードまたは BOM の有無が一致しません。",
                OriginalValue = orig.EncodingName,
                RestoredValue = rest.EncodingName,
            });
        }

        if (!string.Equals(orig.LineEnding, rest.LineEnding, StringComparison.Ordinal))
        {
            diffs.Add(new DiffItem
            {
                Level = DiffLevel.Level0Integrity,
                Severity = DiffSeverity.Error,
                Category = "LineEndingMismatch",
                Location = "改行コード",
                Message = "改行コードが一致しません。",
                OriginalValue = orig.LineEnding,
                RestoredValue = rest.LineEnding,
            });
        }

        if (orig.Csv is not null && rest.Csv is not null)
        {
            CompareCsv(orig.Csv, rest.Csv, diffs);
            return;
        }

        if (orig.Lines.Count != rest.Lines.Count)
        {
            diffs.Add(new DiffItem
            {
                Level = DiffLevel.Level1Content,
                Severity = DiffSeverity.Error,
                Category = "LineCountMismatch",
                Location = "ファイル全体",
                Message = "行数が一致しません。",
                OriginalValue = $"{orig.Lines.Count} 行",
                RestoredValue = $"{rest.Lines.Count} 行",
            });
        }

        var lineCount = Math.Min(orig.Lines.Count, rest.Lines.Count);
        for (var i = 0; i < lineCount; i++)
        {
            if (!string.Equals(orig.Lines[i], rest.Lines[i], StringComparison.Ordinal))
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level1Content,
                    Severity = DiffSeverity.Error,
                    Category = "LineTextMismatch",
                    Location = $"{i + 1}行目",
                    Message = "行の内容が一致しません。",
                    OriginalValue = orig.Lines[i],
                    RestoredValue = rest.Lines[i],
                });
            }
        }
    }

    private static void CompareCsv(CsvDocumentModel orig, CsvDocumentModel rest, List<DiffItem> diffs)
    {
        if (!string.Equals(orig.Delimiter, rest.Delimiter, StringComparison.Ordinal))
        {
            diffs.Add(new DiffItem
            {
                Level = DiffLevel.Level0Integrity,
                Severity = DiffSeverity.Error,
                Category = "CsvDelimiterMismatch",
                Location = "CSV 区切り文字",
                Message = "区切り文字が一致しません。",
                OriginalValue = orig.Delimiter,
                RestoredValue = rest.Delimiter,
            });
        }

        if (orig.UnescapedRows.Count != rest.UnescapedRows.Count)
        {
            diffs.Add(new DiffItem
            {
                Level = DiffLevel.Level1Content,
                Severity = DiffSeverity.Error,
                Category = "CsvRowCountMismatch",
                Location = "CSV 全体",
                Message = "行数が一致しません。",
                OriginalValue = $"{orig.UnescapedRows.Count} 行",
                RestoredValue = $"{rest.UnescapedRows.Count} 行",
            });
        }

        var rowCount = Math.Min(orig.UnescapedRows.Count, rest.UnescapedRows.Count);
        for (var r = 0; r < rowCount; r++)
        {
            var oRow = orig.UnescapedRows[r];
            var rRow = rest.UnescapedRows[r];
            if (oRow.Count != rRow.Count)
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level1Content,
                    Severity = DiffSeverity.Error,
                    Category = "CsvColumnCountMismatch",
                    Location = $"{r + 1}行目",
                    Message = "列数が一致しません。",
                    OriginalValue = $"{oRow.Count} 列",
                    RestoredValue = $"{rRow.Count} 列",
                });
            }

            var colCount = Math.Min(oRow.Count, rRow.Count);
            for (var c = 0; c < colCount; c++)
            {
                if (!string.Equals(oRow[c], rRow[c], StringComparison.Ordinal))
                {
                    diffs.Add(new DiffItem
                    {
                        Level = DiffLevel.Level1Content,
                        Severity = DiffSeverity.Error,
                        Category = "CsvCellMismatch",
                        Location = $"{r + 1}行{c + 1}列",
                        Message = "CSV セルの値が一致しません。",
                        OriginalValue = oRow[c],
                        RestoredValue = rRow[c],
                    });
                }
                else if (r < orig.RawRows.Count && r < rest.RawRows.Count &&
                         c < orig.RawRows[r].Count && c < rest.RawRows[r].Count &&
                         !string.Equals(orig.RawRows[r][c], rest.RawRows[r][c], StringComparison.Ordinal))
                {
                    diffs.Add(new DiffItem
                    {
                        Level = DiffLevel.Level2StructureAndStyle,
                        Severity = DiffSeverity.Warning,
                        Category = "CsvQuotingDiff",
                        Location = $"{r + 1}行{c + 1}列",
                        Message = "セル値は一致していますが、クォート表現が異なります。",
                        OriginalValue = orig.RawRows[r][c],
                        RestoredValue = rest.RawRows[r][c],
                    });
                }
            }
        }
    }

    // --- Helpers ---

    private static void CompareStringDictionary(
        string locationPrefix,
        string category,
        IReadOnlyDictionary<string, string> orig,
        IReadOnlyDictionary<string, string> rest,
        List<DiffItem> diffs)
    {
        foreach (var key in orig.Keys.Union(rest.Keys, StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal))
        {
            orig.TryGetValue(key, out var o);
            rest.TryGetValue(key, out var r);
            if (!string.Equals(o ?? string.Empty, r ?? string.Empty, StringComparison.Ordinal))
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level1Content,
                    Severity = DiffSeverity.Error,
                    Category = category,
                    Location = $"{locationPrefix} ({key})",
                    Message = "内容が一致しません。",
                    OriginalValue = o ?? "(なし)",
                    RestoredValue = r ?? "(なし)",
                });
            }
        }
    }

    private static void CompareStringList(
        string locationPrefix,
        string category,
        IReadOnlyList<string> orig,
        IReadOnlyList<string> rest,
        List<DiffItem> diffs)
    {
        if (orig.Count != rest.Count)
        {
            diffs.Add(new DiffItem
            {
                Level = DiffLevel.Level1Content,
                Severity = DiffSeverity.Error,
                Category = $"{category}Count",
                Location = locationPrefix,
                Message = "要素数が一致しません。",
                OriginalValue = orig.Count.ToString(),
                RestoredValue = rest.Count.ToString(),
            });
        }

        var count = Math.Min(orig.Count, rest.Count);
        for (var i = 0; i < count; i++)
        {
            if (!string.Equals(orig[i], rest[i], StringComparison.Ordinal))
            {
                diffs.Add(new DiffItem
                {
                    Level = DiffLevel.Level1Content,
                    Severity = DiffSeverity.Error,
                    Category = category,
                    Location = $"{locationPrefix} #{i + 1}",
                    Message = "内容が一致しません。",
                    OriginalValue = orig[i],
                    RestoredValue = rest[i],
                });
            }
        }
    }

    private static bool RunsEqual(IReadOnlyList<StyledRunModel> a, IReadOnlyList<StyledRunModel> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        for (var i = 0; i < a.Count; i++)
        {
            if (a[i] != b[i])
            {
                return false;
            }
        }

        return true;
    }

    private static string FormatRuns(IReadOnlyList<StyledRunModel> runs) =>
        string.Join(" | ", runs.Select(r => string.IsNullOrEmpty(r.FormatSignature) ? $"\"{r.Text}\"" : $"\"{r.Text}\"[{r.FormatSignature}]"));

    private static string FormatCell(ExcelCellModel cell) =>
        cell.Formula is null ? $"{cell.Value} ({cell.LogicalType})" : $"{cell.Value} [={cell.Formula}]";
}
