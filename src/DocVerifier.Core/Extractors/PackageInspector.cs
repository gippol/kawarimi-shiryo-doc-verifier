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
/// Office Open XML パッケージの共通検査（Level 0: スキーマ・バイナリパーツ・未抽出 XML 補完チェック、プロパティ・リンク抽出）。
/// </summary>
internal static class PackageInspector
{
    /// <summary>
    /// 構造化抽出器が直接扱う XML パーツおよびパッケージ管理用 XML は補完 XML チェックから除外する。
    /// グラフ（charts/）・SmartArt（diagrams/）・モダンコメント（threadedComments/）など未抽出領域はチェック対象に残す。
    /// </summary>
    private static readonly string[] ExcludedSupplementalPrefixes =
    [
        "[Content_Types].xml",
        "_rels/",
        "docProps/",
        "customXml/",
        "word/document.xml",
        "word/header",
        "word/footer",
        "word/footnotes.xml",
        "word/endnotes.xml",
        "word/comments.xml",
        "word/styles.xml",
        "word/settings.xml",
        "word/webSettings.xml",
        "word/fontTable.xml",
        "word/numbering.xml",
        "word/theme/",
        "xl/workbook.xml",
        "xl/sharedStrings.xml",
        "xl/styles.xml",
        "xl/calcChain.xml",
        "xl/worksheets/",
        "xl/tables/",
        "xl/comments",
        "xl/drawings/",
        "xl/theme/",
        "ppt/presentation.xml",
        "ppt/slides/",
        "ppt/notesSlides/",
        "ppt/comments/",
        "ppt/commentAuthors.xml",
        "ppt/slideLayouts/",
        "ppt/slideMasters/",
        "ppt/notesMasters/",
        "ppt/theme/",
        "ppt/presProps.xml",
        "ppt/viewProps.xml",
        "ppt/tableStyles.xml",
    ];

    public static PackageIntegrityModel Inspect(OpenXmlPackage package, byte[] rawBytes)
    {
        var validationErrors = ValidateSchema(package);
        var binaryHashes = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var supplementalXml = new SortedDictionary<string, SupplementalXmlPart>(StringComparer.OrdinalIgnoreCase);

        using var zip = new ZipArchive(new MemoryStream(rawBytes, writable: false), ZipArchiveMode.Read);
        foreach (var entry in zip.Entries)
        {
            if (entry.Length == 0 && entry.FullName.EndsWith('/'))
            {
                continue;
            }

            var name = entry.FullName.Replace('\\', '/');

            // OPC Core Properties (*.psmdcp) は PackageProperties として構造化比較済みのため除外する
            if (name.EndsWith(".psmdcp", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("package/services/metadata/core-properties/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var isXml = name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                        name.EndsWith(".rels", StringComparison.OrdinalIgnoreCase);

            if (!isXml)
            {
                using var stream = entry.Open();
                using var ms = new MemoryStream();
                stream.CopyTo(ms);
                binaryHashes[name] = ExtractorRegistry.ComputeSha256(ms.ToArray());
                continue;
            }

            if (name.EndsWith(".rels", StringComparison.OrdinalIgnoreCase) ||
                ExcludedSupplementalPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            using var xmlStream = entry.Open();
            using var reader = new StreamReader(xmlStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var rawXml = reader.ReadToEnd();
            supplementalXml[name] = NormalizeSupplementalXml(rawXml);
        }

        return new PackageIntegrityModel
        {
            ValidationErrors = validationErrors,
            BinaryPartHashes = binaryHashes,
            SupplementalXmlParts = supplementalXml,
        };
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

    private static SupplementalXmlPart NormalizeSupplementalXml(string rawXml)
    {
        try
        {
            var doc = XDocument.Parse(rawXml, LoadOptions.None);
            if (doc.Root is not null)
            {
                var canonical = CanonicalizeElement(doc.Root).ToString(SaveOptions.DisableFormatting);
                var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
                var text = string.Join("\n",
                    doc.Root.Descendants()
                        .Where(e => !e.HasElements && !string.IsNullOrWhiteSpace(e.Value))
                        .Select(e => e.Value));
                return new SupplementalXmlPart(hash, text);
            }
        }
        catch (XmlException)
        {
        }

        var fallbackHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawXml))).ToLowerInvariant();
        return new SupplementalXmlPart(fallbackHash, string.Empty);
    }

    private static XElement CanonicalizeElement(XElement element)
    {
        var sortedAttrs = element.Attributes()
            .OrderBy(a => a.Name.NamespaceName, StringComparer.Ordinal)
            .ThenBy(a => a.Name.LocalName, StringComparer.Ordinal);

        var children = element.Nodes().Select(n => n switch
        {
            XElement child => CanonicalizeElement(child),
            XText text => new XText(text.Value),
            _ => n,
        });

        return new XElement(element.Name, sortedAttrs, children);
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
