using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using DocVerifier.Core.Models;

namespace DocVerifier.Core.Extractors;

/// <summary>
/// Office Open XML パッケージの共通検査（Level 0: スキーマ・バイナリパーツ・全 XML パーツの突き合わせ、プロパティ・リンク抽出）。
/// </summary>
internal static class PackageInspector
{
    public static PackageIntegrityModel Inspect(OpenXmlPackage package, byte[] rawBytes)
    {
        var validationErrors = ValidateSchema(package);
        var binaryHashes = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var xmlParts = new SortedDictionary<string, XmlPartSnapshot>(StringComparer.OrdinalIgnoreCase);
        var sanitized = FindSanitizedParts(package);

        using var zip = new ZipArchive(new MemoryStream(rawBytes, writable: false), ZipArchiveMode.Read);
        var entries = zip.Entries
            .Where(e => !(e.Length == 0 && e.FullName.EndsWith('/')))
            .Select(e => (Entry: e, Name: e.FullName.Replace('\\', '/')))
            // System.IO.Packaging 形式の Core Properties（*.psmdcp）は保存のたびに名前が変わりうる。
            // 中身（作成者・タイトル等）は PackageProperties として構造化比較している
            .Where(x => !x.Name.EndsWith(".psmdcp", StringComparison.OrdinalIgnoreCase) &&
                        !x.Name.StartsWith("package/services/metadata/core-properties/", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var sharedStringsName = package is SpreadsheetDocument ss
            ? ss.WorkbookPart?.SharedStringTablePart?.Uri.OriginalString.TrimStart('/')
            : null;
        var sharedStringsXml = sharedStringsName is null
            ? null
            : entries.Where(x => string.Equals(x.Name, sharedStringsName, StringComparison.OrdinalIgnoreCase))
                .Select(x => ReadText(x.Entry))
                .FirstOrDefault();

        var normalizer = new XmlPartNormalizer(sanitized, entries.Select(x => x.Name), sharedStringsXml);

        foreach (var (entry, name) in entries)
        {
            if (IsXmlPartName(name))
            {
                xmlParts[name] = normalizer.Normalize(name, ReadText(entry));
            }
            else
            {
                using var stream = entry.Open();
                using var ms = new MemoryStream();
                stream.CopyTo(ms);
                binaryHashes[name] = ExtractorRegistry.ComputeSha256(ms.ToArray());
            }
        }

        return new PackageIntegrityModel
        {
            ValidationErrors = validationErrors,
            BinaryPartHashes = binaryHashes,
            XmlParts = xmlParts,
            SanitizedParts = sanitized,
        };
    }

    private static bool IsXmlPartName(string name) =>
        name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(".rels", StringComparison.OrdinalIgnoreCase);

    private static string ReadText(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// KawarimiShiryo の OfficeCommon.RemovePersonalData が書き出し時に削除するパーツ。
    /// サムネイル、Word の人物一覧（people.xml）、グラフの元データとして埋め込まれたブック・オブジェクト。
    /// </summary>
    private static IReadOnlyList<string> FindSanitizedParts(OpenXmlPackage package)
    {
        var result = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var thumbnail in package.Parts.Select(p => p.OpenXmlPart).OfType<ThumbnailPart>())
        {
            result.Add(thumbnail.Uri.OriginalString.TrimStart('/'));
        }

        foreach (var part in package.GetAllParts())
        {
            switch (part)
            {
                case MainDocumentPart { WordprocessingPeoplePart: { } people }:
                    result.Add(people.Uri.OriginalString.TrimStart('/'));
                    break;
                case ChartPart chart:
                    foreach (var embedded in chart.Parts.Select(p => p.OpenXmlPart).Where(p => p is EmbeddedPackagePart or EmbeddedObjectPart))
                    {
                        result.Add(embedded.Uri.OriginalString.TrimStart('/'));
                    }

                    break;
            }
        }

        return result.ToList();
    }

    public static PackagePropertiesModel ExtractProperties(OpenXmlPackage package, ExtendedFilePropertiesPart? extended)
    {
        var core = package.PackageProperties;
        var ext = extended?.Properties;

        return new PackagePropertiesModel
        {
            Creator = core.Creator ?? string.Empty,
            LastModifiedBy = core.LastModifiedBy ?? string.Empty,
            Title = core.Title ?? string.Empty,
            Subject = core.Subject ?? string.Empty,
            Description = core.Description ?? string.Empty,
            Keywords = core.Keywords ?? string.Empty,
            Category = core.Category ?? string.Empty,
            Company = ext?.Company?.Text ?? string.Empty,
            Manager = ext?.Manager?.Text ?? string.Empty,
        };
    }

    public static IReadOnlyList<LinkModel> ExtractLinks(OpenXmlPackage package)
    {
        var links = new List<LinkModel>();
        foreach (var part in package.GetAllParts().OrderBy(p => p.Uri.OriginalString, StringComparer.Ordinal))
        {
            var partUri = part.Uri.OriginalString.TrimStart('/');
            foreach (var rel in part.HyperlinkRelationships.OrderBy(r => r.Id, StringComparer.Ordinal))
            {
                var raw = rel.Uri.OriginalString;
                links.Add(new LinkModel(partUri, rel.Id, "Hyperlink", DecodeUri(raw), raw));
            }

            foreach (var rel in part.ExternalRelationships.OrderBy(r => r.Id, StringComparer.Ordinal))
            {
                var raw = rel.Uri.OriginalString;
                links.Add(new LinkModel(partUri, rel.Id, "External", DecodeUri(raw), raw));
            }
        }

        return links;
    }

    private static IReadOnlyList<string> ValidateSchema(OpenXmlPackage package)
    {
        try
        {
            var validator = new OpenXmlValidator(FileFormatVersions.Microsoft365);
            return validator.Validate(package)
                .Select(e => $"{e.Part?.Uri.OriginalString ?? "(package)"} | {e.Path?.XPath ?? string.Empty} | {e.Id}: {e.Description}")
                .Distinct(StringComparer.Ordinal)
                .OrderBy(s => s, StringComparer.Ordinal)
                .ToList();
        }
        catch (Exception ex)
        {
            return [$"ValidatorException: {ex.GetType().Name}: {ex.Message}"];
        }
    }

    private static string DecodeUri(string raw)
    {
        try
        {
            return Uri.UnescapeDataString(raw);
        }
        catch (UriFormatException)
        {
            return raw;
        }
    }
}
