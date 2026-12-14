using System.Text.RegularExpressions;
using DocVerifier.Core.Extractors;
using DocVerifier.Core.Models;

namespace DocVerifier.Core.Comparison;

/// <summary>
/// 単一ファイルまたはフォルダ同士を検証し、<see cref="VerificationReport"/> を生成する。
/// </summary>
public sealed class FolderVerifier(ExtractorRegistry? registry = null, DocumentComparer? comparer = null)
{
    private readonly ExtractorRegistry _registry = registry ?? new ExtractorRegistry();
    private readonly DocumentComparer _comparer = comparer ?? new DocumentComparer();

    public VerificationReport Verify(string originalPath, string restoredPath, VerifyOptions? options = null)
    {
        options ??= new VerifyOptions();
        var origFull = Path.GetFullPath(originalPath);
        var restFull = Path.GetFullPath(restoredPath);

        var origIsDir = Directory.Exists(origFull);
        var origIsFile = File.Exists(origFull);
        var restIsDir = Directory.Exists(restFull);
        var restIsFile = File.Exists(restFull);

        if (!origIsDir && !origIsFile)
        {
            throw new FileNotFoundException($"元のパスが見つかりません: {origFull}", origFull);
        }

        if (!restIsDir && !restIsFile)
        {
            throw new FileNotFoundException($"復元後のパスが見つかりません: {restFull}", restFull);
        }

        if (origIsDir != restIsDir)
        {
            throw new ArgumentException("元と復元後は、両方ともファイルか両方ともフォルダを指定してください。");
        }

        List<FileComparisonResult> results;
        if (origIsFile)
        {
            results = [CompareFilePair(Path.GetFileName(origFull), origFull, restFull, options)];
        }
        else
        {
            results = CompareDirectories(origFull, restFull, options);
        }

        return new VerificationReport
        {
            GeneratedAt = DateTimeOffset.Now,
            OriginalTarget = origFull,
            RestoredTarget = restFull,
            Mode = options.Mode,
            FailOnWarning = options.FailOnWarning,
            Files = results,
        };
    }

    private List<FileComparisonResult> CompareDirectories(string origRoot, string restRoot, VerifyOptions options)
    {
        var ignoreRegexes = options.IgnorePatterns.Select(GlobToRegex).ToList();

        var origFiles = EnumerateRelativeFiles(origRoot, ignoreRegexes);
        var restFiles = EnumerateRelativeFiles(restRoot, ignoreRegexes);

        var allRelPaths = origFiles.Keys
            .Union(restFiles.Keys, StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase);

        var kawarimiSkipped = options.KawarimiSkipped
            .GroupBy(s => s.RelativePath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var results = new List<FileComparisonResult>();
        foreach (var rel in allRelPaths)
        {
            var hasO = origFiles.TryGetValue(rel, out var oFull);
            var hasR = restFiles.TryGetValue(rel, out var rFull);

            if (!hasR)
            {
                results.Add(MissingInRestored(rel, oFull, kawarimiSkipped.GetValueOrDefault(rel), options));
                continue;
            }

            if (!hasO)
            {
                results.Add(new FileComparisonResult
                {
                    RelativePath = rel,
                    Format = _registry.Find(rel)?.FormatName ?? "Binary",
                    Verdict = FileVerdict.ExtraInRestored,
                    RestoredFullPath = rFull,
                    Diffs =
                    [
                        new DiffItem
                        {
                            Level = DiffLevel.Level0Integrity,
                            Severity = DiffSeverity.Error,
                            Category = "ExtraFile",
                            Location = rel,
                            Message = "元フォルダにないファイルが復元フォルダに存在します。",
                        },
                    ],
                });
                continue;
            }

            results.Add(CompareFilePair(rel, oFull!, rFull!, options));
        }

        return results;
    }

    /// <summary>
    /// 復元側に無いファイル。KawarimiShiryo が出力しなかったファイル（書き出しの記録にあるもの）は、
    /// compat では想定内、strict では従来どおり欠損として扱う（理由は両方で示す）。
    /// </summary>
    private FileComparisonResult MissingInRestored(string rel, string? originalFull, KawarimiSkippedFile? skipped, VerifyOptions options)
    {
        var notExported = skipped is not null && options.Mode == VerificationMode.KawarimiCompat;
        var reason = skipped is null ? null : $"KawarimiShiryo が出力しなかったファイルです（{skipped.ReasonText}{(skipped.Detail.Length > 0 ? $": {skipped.Detail}" : string.Empty)}）。";

        return new FileComparisonResult
        {
            RelativePath = rel,
            Format = _registry.Find(rel)?.FormatName ?? "Binary",
            Verdict = notExported ? FileVerdict.NotExportedByKawarimi : FileVerdict.MissingInRestored,
            OriginalFullPath = originalFull,
            Diffs =
            [
                new DiffItem
                {
                    Level = DiffLevel.Level0Integrity,
                    Severity = notExported ? DiffSeverity.Expected : DiffSeverity.Error,
                    Category = notExported ? "NotExportedByKawarimi" : "MissingFile",
                    Location = rel,
                    Message = notExported
                        ? reason!
                        : "元フォルダにあるファイルが復元フォルダに存在しません。" + (reason ?? string.Empty),
                    OriginalValue = skipped?.Reason,
                },
            ],
        };
    }

    private FileComparisonResult CompareFilePair(string relativePath, string origFull, string restFull, VerifyOptions options)
    {
        try
        {
            var origBytes = ReadAllBytesShared(origFull);
            var restBytes = ReadAllBytesShared(restFull);
            var origNorm = _registry.ExtractOrBinary(relativePath, origBytes);
            var restNorm = _registry.ExtractOrBinary(relativePath, restBytes);
            return _comparer.Compare(origNorm, restNorm, options, origFull, restFull);
        }
        catch (Exception ex)
        {
            return new FileComparisonResult
            {
                RelativePath = relativePath,
                Format = _registry.Find(relativePath)?.FormatName ?? "Unknown",
                Verdict = FileVerdict.Error,
                OriginalFullPath = origFull,
                RestoredFullPath = restFull,
                ErrorMessage = $"{ex.GetType().Name}: {ex.Message}",
                Diffs =
                [
                    new DiffItem
                    {
                        Level = DiffLevel.Level0Integrity,
                        Severity = DiffSeverity.Error,
                        Category = "ExtractionError",
                        Location = relativePath,
                        Message = $"ファイルの解析中にエラーが発生しました: {ex.Message}",
                    },
                ],
            };
        }
    }

    private static Dictionary<string, string> EnumerateRelativeFiles(string root, List<Regex> ignoreRegexes)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            var fileName = Path.GetFileName(file);
            // Office 一時ロックファイル (~$...) は既定で除外
            if (fileName.StartsWith("~$", StringComparison.Ordinal))
            {
                continue;
            }

            if (ignoreRegexes.Any(r => r.IsMatch(rel) || r.IsMatch(fileName)))
            {
                continue;
            }

            map[rel] = file;
        }

        return map;
    }

    private static byte[] ReadAllBytesShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var ms = new MemoryStream();
        fs.CopyTo(ms);
        return ms.ToArray();
    }

    private static Regex GlobToRegex(string glob)
    {
        var normalized = glob.Replace('\\', '/');
        var escaped = Regex.Escape(normalized)
            .Replace(@"\*\*", ".*")
            .Replace(@"\*", "[^/]*")
            .Replace(@"\?", ".");
        return new Regex($"^{escaped}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
