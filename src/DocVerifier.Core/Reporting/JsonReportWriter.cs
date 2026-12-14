using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using DocVerifier.Core.Models;

namespace DocVerifier.Core.Reporting;

public static class JsonReportWriter
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string SerializeReport(VerificationReport report)
    {
        var dto = new
        {
            report.GeneratedAt,
            report.OriginalTarget,
            report.RestoredTarget,
            report.Mode,
            report.FailOnWarning,
            report.Passed,
            Summary = new
            {
                report.TotalFiles,
                report.ExactMatchCount,
                report.MatchedWithExpectedCount,
                report.MismatchCount,
                report.MissingCount,
                report.NotExportedCount,
                report.ExtraCount,
                report.ErrorFileCount,
                report.TotalErrors,
                report.TotalWarnings,
                report.TotalExpectedDiffs,
            },
            Files = report.Files.Select(f => new
            {
                f.RelativePath,
                f.Format,
                f.Verdict,
                f.ErrorCount,
                f.WarningCount,
                f.ExpectedDiffCount,
                f.ErrorMessage,
                f.Diffs,
            }),
        };

        return JsonSerializer.Serialize(dto, SerializerOptions);
    }

    public static void WriteReport(VerificationReport report, string outputPath)
    {
        var full = Path.GetFullPath(outputPath);
        if (Path.GetDirectoryName(full) is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(full, SerializeReport(report), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    public static string SerializeNormalized(NormalizedDocument document) =>
        JsonSerializer.Serialize(document, SerializerOptions);

    /// <summary>各ファイルの元・復元後の正規化 JSON スナップショットを指定フォルダに書き出す。</summary>
    public static void DumpNormalizedSnapshots(VerificationReport report, string outputDirectory)
    {
        var root = Path.GetFullPath(outputDirectory);
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        foreach (var file in report.Files)
        {
            var rel = file.RelativePath.Replace('/', Path.DirectorySeparatorChar);
            if (file.OriginalNormalized is not null)
            {
                var origPath = Path.Combine(root, "original", rel + ".json");
                Directory.CreateDirectory(Path.GetDirectoryName(origPath)!);
                File.WriteAllText(origPath, SerializeNormalized(file.OriginalNormalized), utf8);
            }

            if (file.RestoredNormalized is not null)
            {
                var restPath = Path.Combine(root, "restored", rel + ".json");
                Directory.CreateDirectory(Path.GetDirectoryName(restPath)!);
                File.WriteAllText(restPath, SerializeNormalized(file.RestoredNormalized), utf8);
            }
        }
    }
}
