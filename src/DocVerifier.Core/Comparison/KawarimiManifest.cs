using System.Text.Json;
using DocVerifier.Core.Models;

namespace DocVerifier.Core.Comparison;

/// <summary>
/// KawarimiShiryo の書き出しの記録（プロジェクトのログフォルダの report-*.json）を読む。
/// 使うのは「出力しなかったファイル」の一覧だけ。
/// </summary>
public static class KawarimiManifest
{
    public const string Format = "kawarimi-export-manifest";

    public const int SupportedVersion = 1;

    public static IReadOnlyList<KawarimiSkippedFile> LoadSkipped(string path)
    {
        var full = Path.GetFullPath(path);
        if (!File.Exists(full))
        {
            throw new FileNotFoundException($"KawarimiShiryo の書き出しの記録が見つかりません: {full}", full);
        }

        try
        {
            return ParseSkipped(File.ReadAllText(full));
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"KawarimiShiryo の書き出しの記録として読めません: {full}（{ex.Message}）", ex);
        }
    }

    public static IReadOnlyList<KawarimiSkippedFile> ParseSkipped(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        if (!root.TryGetProperty("format", out var format) || format.GetString() != Format)
        {
            throw new InvalidDataException(
                $"KawarimiShiryo の書き出しの記録（format = \"{Format}\"）ではありません。report-*.txt ではなく report-*.json を指定してください。");
        }

        if (!root.TryGetProperty("version", out var version) || version.GetInt32() != SupportedVersion)
        {
            throw new InvalidDataException($"対応していない記録の版です（対応: {SupportedVersion}）。");
        }

        if (!root.TryGetProperty("skipped", out var skipped) || skipped.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return skipped.EnumerateArray()
            .Select(s => new KawarimiSkippedFile(
                Str(s, "relativePath").Replace('\\', '/'),
                Str(s, "reason"),
                Str(s, "reasonText"),
                Str(s, "detail")))
            .Where(s => s.RelativePath.Length > 0)
            .ToList();

        static string Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;
    }
}
