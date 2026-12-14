using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using DocVerifier.Core.Comparison;
using DocVerifier.Core.Models;

namespace DocVerifier.Core.Extractors;

/// <summary>
/// XML パーツを、比較用の正規形（Canonical / Compat）に変換する。
/// Compat の各規則は KawarimiShiryo の書き出し処理（匿名化・InlineString 化・パーツ削除）と 1 対 1 に対応させ、
/// それ以外の変化はすべて差分として残す。
/// </summary>
internal sealed class XmlPartNormalizer
{
    public const string MaskedValue = "[masked]";

    private static readonly XNamespace Rels = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Types = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XNamespace Cp = "http://schemas.openxmlformats.org/package/2006/metadata/core-properties";
    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace ExtProps = "http://schemas.openxmlformats.org/officeDocument/2006/extended-properties";
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace X = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace X18Tc = "http://schemas.microsoft.com/office/spreadsheetml/2018/threadedcomments";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace P188 = "http://schemas.microsoft.com/office/powerpoint/2018/8/main";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";

    private readonly HashSet<string> _sanitizedParts;
    private readonly HashSet<string> _remainingExtensions;
    private readonly IReadOnlyList<XElement> _sharedStrings;

    /// <param name="sanitizedParts">KawarimiShiryo が書き出し時に削除するパーツ名（先頭の / なし）。</param>
    /// <param name="allPartNames">パッケージ内の全エントリ名。</param>
    /// <param name="sharedStringsXml">Excel の共有文字列テーブル（無ければ null）。</param>
    public XmlPartNormalizer(IEnumerable<string> sanitizedParts, IEnumerable<string> allPartNames, string? sharedStringsXml)
    {
        _sanitizedParts = new HashSet<string>(sanitizedParts, StringComparer.OrdinalIgnoreCase);
        _remainingExtensions = new HashSet<string>(
            allPartNames
                .Where(n => !_sanitizedParts.Contains(n))
                .Select(n => Path.GetExtension(n).TrimStart('.'))
                .Where(e => e.Length > 0),
            StringComparer.OrdinalIgnoreCase);
        _sharedStrings = ParseSharedStrings(sharedStringsXml);
    }

    public XmlPartSnapshot Normalize(string partName, string rawXml)
    {
        XDocument doc;
        try
        {
            doc = XDocument.Parse(rawXml, LoadOptions.None);
        }
        catch (XmlException)
        {
            var hash = Sha256(rawXml);
            return new XmlPartSnapshot { CanonicalSha256 = hash, CompatSha256 = hash, CanonicalXml = rawXml, CompatXml = rawXml };
        }

        if (doc.Root is null)
        {
            return new XmlPartSnapshot { CanonicalSha256 = Sha256(string.Empty), CompatSha256 = Sha256(string.Empty), CanonicalXml = string.Empty, CompatXml = string.Empty };
        }

        var canonicalRoot = Canonicalize(doc.Root);
        var canonical = canonicalRoot.ToString(SaveOptions.DisableFormatting);

        var compatRoot = new XElement(canonicalRoot);
        var compat = ApplyCompatRules(partName, compatRoot) ? compatRoot.ToString(SaveOptions.DisableFormatting) : string.Empty;

        return new XmlPartSnapshot
        {
            CanonicalSha256 = Sha256(canonical),
            CompatSha256 = Sha256(compat),
            CanonicalXml = canonical,
            CompatXml = compat,
        };
    }

    // --- Canonical: 内容が同じなら必ず同じ文字列になる形 ---

    private static XElement Canonicalize(XElement element)
    {
        var attrs = element.Attributes()
            .Where(a => !a.IsNamespaceDeclaration)
            .OrderBy(a => a.Name.NamespaceName, StringComparer.Ordinal)
            .ThenBy(a => a.Name.LocalName, StringComparer.Ordinal)
            .Select(a => new XAttribute(a.Name, a.Value));

        IEnumerable<XNode> children = element.Nodes()
            .Where(n => n is XElement or XText)
            .Select(n => n is XElement child ? (XNode)Canonicalize(child) : new XText(((XText)n).Value));

        // OPC 上、リレーションシップとコンテンツタイプの並び順には意味がない
        if (element.Name == Rels + "Relationships")
        {
            children = children.OfType<XElement>()
                .Select(NormalizeCorePropertiesRelationship)
                .OrderBy(e => (string?)e.Attribute("Id"), StringComparer.Ordinal);
        }
        else if (element.Name == Types + "Types")
        {
            children = children.OfType<XElement>()
                .Select(e =>
                {
                    if (((string?)e.Attribute("PartName"))?.EndsWith(".psmdcp", StringComparison.OrdinalIgnoreCase) == true)
                    {
                        e.SetAttributeValue("PartName", "(core-properties)");
                    }

                    return e;
                })
                .OrderBy(e => e.Name.LocalName, StringComparer.Ordinal)
                .ThenBy(e => (string?)e.Attribute("Extension") ?? (string?)e.Attribute("PartName"), StringComparer.OrdinalIgnoreCase);
        }

        return new XElement(element.Name, attrs, children);
    }

    /// <summary>
    /// Core Properties へのリレーションシップは、System.IO.Packaging 形式（*.psmdcp）だと ID・パスが保存ごとに変わりうる。
    /// 中身は PackageProperties として構造化比較しているので、参照先は固定値にそろえる。
    /// </summary>
    private static XElement NormalizeCorePropertiesRelationship(XElement rel)
    {
        if (((string?)rel.Attribute("Type"))?.EndsWith("/metadata/core-properties", StringComparison.Ordinal) == true)
        {
            rel.SetAttributeValue("Id", "(core-properties)");
            rel.SetAttributeValue("Target", "(core-properties)");
        }

        return rel;
    }

    // --- Compat: KawarimiShiryo の仕様上の差分を打ち消す ---

    /// <returns>false のとき、このパーツは「存在しないのと同じ」。</returns>
    private bool ApplyCompatRules(string partName, XElement root)
    {
        if (root.Name == Rels + "Relationships")
        {
            return NormalizeRelationships(partName, root);
        }

        if (root.Name == Types + "Types")
        {
            NormalizeContentTypes(root);
            return true;
        }

        // 共有文字列の中身はセル側（InlineString に展開済み）で比較する。
        // KawarimiShiryo は参照されなくなった項目を空にするため、テーブル自体は比較しない
        if (root.Name == X + "sst")
        {
            return false;
        }

        foreach (var element in root.DescendantsAndSelf().ToList())
        {
            NormalizeElement(element);
        }

        return true;
    }

    private void NormalizeElement(XElement e)
    {
        // OfficeCommon.SetText が前後の空白を持つ値に xml:space="preserve" を付ける
        e.Attribute(XNamespace.Xml + "space")?.Remove();

        // --- 強制匿名化（OfficeCommon.WalkMetadata / RemovePersonalData、各 Handler の ForcedMaskValue） ---
        if (e.Name == Dc + "creator" || e.Name == Cp + "lastModifiedBy" ||
            e.Name == ExtProps + "Company" || e.Name == ExtProps + "Manager")
        {
            e.Value = MaskedValue;
        }

        if (e.Attribute(W + "author") is { } wAuthor)
        {
            wAuthor.Value = MaskedValue;
        }

        if (e.Name == W + "comment" && e.Attribute(W + "initials") is { } wInitials)
        {
            wInitials.Value = MaskedValue;
        }

        if (e.Name == X + "author" && e.Parent?.Name == X + "authors")
        {
            e.Value = MaskedValue;
        }

        if (e.Name == X18Tc + "person")
        {
            MaskAttributes(e, "displayName", "userId", "providerId");
        }

        if (e.Name == P + "cmAuthor")
        {
            MaskAttributes(e, "name", "initials");
        }

        if (e.Name == P188 + "author")
        {
            MaskAttributes(e, "name", "initials", "userId", "providerId");
        }

        // --- Excel: 書き換えたセルは SharedString → InlineString（ふりがなは除去）---
        if (e.Name == X + "c" && (string?)e.Attribute("t") == "s")
        {
            ConvertSharedStringCellToInline(e);
        }

        if (e.Name == X + "is")
        {
            e.Elements(X + "rPh").Remove();
            e.Elements(X + "phoneticPr").Remove();
        }

        // --- 数式のシート名参照は KawarimiShiryo が常にクォートする ---
        if (e.Name == X + "f" || e.Name == X + "definedName" || e.Name == C + "f")
        {
            if (!e.HasElements)
            {
                e.Value = ExpectedDiffClassifier.NormalizeSheetQuotes(e.Value);
            }
        }

        // --- グラフの元データ（埋め込みブック）への参照は書き出し時に削除される ---
        if (e.Name == C + "externalData")
        {
            e.Remove();
        }
    }

    private static void MaskAttributes(XElement e, params string[] names)
    {
        foreach (var name in names)
        {
            if (e.Attribute(name) is { } a)
            {
                a.Value = MaskedValue;
            }
        }
    }

    private void ConvertSharedStringCellToInline(XElement cell)
    {
        var v = cell.Element(X + "v");
        if (v is null || !int.TryParse(v.Value, out var index) || index < 0 || index >= _sharedStrings.Count)
        {
            return;
        }

        var inline = new XElement(X + "is", _sharedStrings[index].Elements().Select(child => new XElement(child)));
        v.Remove();
        cell.SetAttributeValue("t", "inlineStr");

        // CT_Cell の子要素順: f, v, is, extLst（v は削除済みなので f の後ろ、extLst の前）
        if (cell.Element(X + "extLst") is { } extLst)
        {
            extLst.AddBeforeSelf(inline);
        }
        else
        {
            cell.Add(inline);
        }

        // 追加した is の xml:space・ふりがなは後続の NormalizeElement で処理される（DescendantsAndSelf の ToList 後なので手動で）
        foreach (var d in inline.DescendantsAndSelf())
        {
            d.Attribute(XNamespace.Xml + "space")?.Remove();
        }

        inline.Elements(X + "rPh").Remove();
        inline.Elements(X + "phoneticPr").Remove();
    }

    private bool NormalizeRelationships(string relsPartName, XElement root)
    {
        var sourceDir = RelsSourceDirectory(relsPartName);

        foreach (var rel in root.Elements(Rels + "Relationship").ToList())
        {
            var target = (string?)rel.Attribute("Target") ?? string.Empty;
            var isExternal = string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase);

            if (isExternal)
            {
                // KawarimiShiryo はリンク先を削除→再追加するため、% エンコードの表現が変わりうる
                rel.SetAttributeValue("Target", DecodeUri(target));
                continue;
            }

            if (_sanitizedParts.Contains(ResolvePartName(sourceDir, target)))
            {
                rel.Remove();
            }
        }

        return root.HasElements;
    }

    private void NormalizeContentTypes(XElement root)
    {
        foreach (var child in root.Elements().ToList())
        {
            if (child.Name == Types + "Override" &&
                (string?)child.Attribute("PartName") is { } partName &&
                _sanitizedParts.Contains(partName.TrimStart('/')))
            {
                child.Remove();
            }
            else if (child.Name == Types + "Default" &&
                     (string?)child.Attribute("Extension") is { } ext &&
                     !_remainingExtensions.Contains(ext))
            {
                // 削除されたパーツ（サムネイル等）だけが使っていた拡張子の既定値は、保存時に消えることがある
                child.Remove();
            }
        }
    }

    private static string RelsSourceDirectory(string relsPartName)
    {
        // "word/_rels/document.xml.rels" → "word/"、"_rels/.rels" → ""
        var idx = relsPartName.LastIndexOf("_rels/", StringComparison.OrdinalIgnoreCase);
        return idx < 0 ? string.Empty : relsPartName[..idx];
    }

    internal static string ResolvePartName(string sourceDir, string target)
    {
        var combined = target.StartsWith('/') ? target.TrimStart('/') : sourceDir + target;
        var stack = new List<string>();
        foreach (var segment in combined.Split('/'))
        {
            if (segment is "" or ".")
            {
                continue;
            }

            if (segment == "..")
            {
                if (stack.Count > 0)
                {
                    stack.RemoveAt(stack.Count - 1);
                }

                continue;
            }

            stack.Add(segment);
        }

        return DecodeUri(string.Join('/', stack));
    }

    private static IReadOnlyList<XElement> ParseSharedStrings(string? xml)
    {
        if (string.IsNullOrEmpty(xml))
        {
            return [];
        }

        try
        {
            var root = XDocument.Parse(xml, LoadOptions.None).Root;
            return root is null ? [] : root.Elements(X + "si").Select(Canonicalize).ToList();
        }
        catch (XmlException)
        {
            return [];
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

    private static string Sha256(string s) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();
}
