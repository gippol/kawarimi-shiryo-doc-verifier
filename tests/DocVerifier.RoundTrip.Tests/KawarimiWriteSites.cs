using System.Reflection;
using System.Text.RegularExpressions;

namespace DocVerifier.RoundTrip.Tests;

/// <summary>書き換え場所（Location）の種類。KawarimiShiryo のソースの 1 か所に対応する。</summary>
/// <param name="Template">ソース上の文字列（例: "{prefix} 段落 {paragraphNo}"、"ヘッダー"）。</param>
/// <param name="IsPrefix">true なら Location の先頭一致（WalkContainer 等の呼び出しに渡す接頭辞）、false なら全体一致。</param>
/// <param name="SourceFile">ソースファイル名（例: WordHandler.cs）。</param>
/// <param name="Classes">そのファイルで宣言されているクラス（どのハンドラーの出力と照合するかに使う）。</param>
internal sealed record LocationSite(string Template, bool IsPrefix, string SourceFile, IReadOnlySet<string> Classes)
{
    private readonly Regex _regex = BuildRegex(Template, IsPrefix);

    public string Key => $"{SourceFile}: {Template}{(IsPrefix ? " …" : string.Empty)}";

    public bool Matches(string location) => _regex.IsMatch(location);

    /// <summary>このファイルのソースが、指定のハンドラーの出力に関わるか（OfficeCommon は Office 全体で共通）。</summary>
    public bool AppliesTo(string handlerTypeName, bool isOfficeHandler) =>
        SourceFile == "OfficeCommon.cs" ? isOfficeHandler : Classes.Contains(handlerTypeName);

    private static Regex BuildRegex(string template, bool isPrefix)
    {
        var parts = KawarimiWriteSites.Hole().Split(template).Select(Regex.Escape);
        return new Regex("^" + string.Join(".*?", parts) + (isPrefix ? string.Empty : "$"), RegexOptions.CultureInvariant);
    }
}

/// <summary>
/// KawarimiShiryo のソース（src/KawarimiShiryo.Core/Extraction）から、書き換え場所と仕様上の書き換えを読み取る。
/// KawarimiShiryo に書き換え先が増えたら、往復テストのケースか DocVerifier の正規化規則の追加が必要になるので、
/// それをテストの失敗として知らせるためのもの。
/// </summary>
internal static partial class KawarimiWriteSites
{
    public static string KawarimiRoot =>
        typeof(KawarimiWriteSites).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == "KawarimiShiryoRoot").Value!;

    public static string ExtractionDirectory => Path.Combine(KawarimiRoot, "src", "KawarimiShiryo.Core", "Extraction");

    public static IReadOnlyList<LocationSite> LocationSites()
    {
        var sites = new Dictionary<string, LocationSite>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(ExtractionDirectory, "*.cs"))
        {
            var name = Path.GetFileName(file);
            var source = File.ReadAllText(file);
            var classes = ClassDecl().Matches(source).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);

            void Add(string template, bool isPrefix)
            {
                var site = new LocationSite(template, isPrefix, name, classes);
                sites.TryAdd(site.Key, site);
            }

            foreach (var line in source.Split('\n'))
            {
                // Location = $"…" / location = … ? $"…" : … / var location = $"…"
                if (LocationAssignment().IsMatch(line))
                {
                    foreach (Match m in StringLiteral().Matches(line[LocationAssignment().Match(line).Index..]))
                    {
                        Add(Unquote(m.Value), isPrefix: false);
                    }
                }

                // WalkContainer(body, "本文", …) / WalkDrawingText(slide, $"スライド {slideNo}", …)
                if (WalkCall().Match(line) is { Success: true } walk)
                {
                    Add(Unquote(walk.Groups[1].Value), isPrefix: true);
                }

                // Property("作成者", …) → Location は "プロパティ: 作成者"
                if (PropertyCall().Match(line) is { Success: true } prop)
                {
                    Add($"プロパティ: {prop.Groups[1].Value}", isPrefix: false);
                }

                // WalkGraphics の switch: ChartPart chart => ("グラフ", …)
                if (SwitchLabel().Match(line) is { Success: true } label)
                {
                    Add(label.Groups[1].Value, isPrefix: true);
                }
            }
        }

        // 変数そのもの（{name}）を受け取る汎用テンプレートは、個別の呼び出し側（Property("…")）で数える
        sites.Remove($"OfficeCommon.cs: プロパティ: {{name}}");
        return sites.Values.OrderBy(s => s.Key, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// 仕様上元に戻らない書き換えの一覧（強制匿名化の値・書き出し時の削除/匿名化・書き出し時だけの処理）。
    /// </summary>
    public static IReadOnlySet<string> SpecTransformations()
    {
        var result = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(ExtractionDirectory, "*.cs"))
        {
            var name = Path.GetFileName(file);
            var source = File.ReadAllText(file);

            foreach (Match m in ForcedMask().Matches(source))
            {
                // OfficeCommon の Property(…, forced) は引数をそのまま渡すだけなので、呼び出し側の値で数える
                if (m.Groups[1].Value.Trim() != "forced")
                {
                    result.Add($"{name}: ForcedMaskValue = {m.Groups[1].Value.Trim()}");
                }
            }

            foreach (var line in source.Split('\n'))
            {
                if (PropertyCall().Match(line) is { Success: true } prop &&
                    ForcedPropertyArgument().Match(line) is { Success: true } forced)
                {
                    result.Add($"{name}: Property(\"{prop.Groups[1].Value}\") ForcedMaskValue = {forced.Groups[1].Value.Trim()}");
                }
            }

            var localMethods = MethodDecl().Matches(source).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);

            // 構造を変える書き込み（要素の削除・パーツの削除・セルの格納形式の変更）と、それを含むメソッド
            var lines = source.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (StructuralWrite().Match(lines[i]) is { Success: true })
                {
                    result.Add($"{name}: {EnclosingMethod(lines, i)}: {lines[i].Trim()}");
                }
            }

            foreach (var block in WriteOnlyBlocks(source))
            {
                foreach (Match call in MethodCall().Matches(block))
                {
                    result.Add($"{name}: if (write) {call.Groups[1].Value}()");
                }
            }

            if (MethodBody(source, "RemovePersonalData") is { } body)
            {
                foreach (Match m in CaseOrChildParts().Matches(body))
                {
                    result.Add($"{name}: RemovePersonalData {m.Groups[1].Value}{m.Groups[2].Value}");
                }

                foreach (Match m in MethodCall().Matches(body).Where(m => localMethods.Contains(m.Groups[1].Value)))
                {
                    result.Add($"{name}: RemovePersonalData {m.Groups[1].Value}()");
                }

                foreach (Match m in AttributeRewrite().Matches(body))
                {
                    result.Add($"{name}: RemovePersonalData {m.Groups[1].Value} = {m.Groups[2].Value.Trim()}");
                }
            }
        }

        return result;
    }

    private static string EnclosingMethod(string[] lines, int index)
    {
        for (var i = index; i >= 0; i--)
        {
            if (MethodDecl().Match(lines[i]) is { Success: true } m)
            {
                return m.Groups[1].Value;
            }
        }

        return "(不明)";
    }

    private static IEnumerable<string> WriteOnlyBlocks(string source)
    {
        foreach (Match m in WriteIf().Matches(source))
        {
            var start = source.IndexOf('{', m.Index + m.Length - 1);
            if (BlockEnd(source, start) is { } end)
            {
                yield return source[(start + 1)..end];
            }
        }
    }

    private static string? MethodBody(string source, string methodName)
    {
        var decl = Regex.Match(source, $@"\b{methodName}\s*\([^)]*\)\s*\{{");
        if (!decl.Success)
        {
            return null;
        }

        var start = decl.Index + decl.Length - 1;
        return BlockEnd(source, start) is { } end ? source[(start + 1)..end] : null;
    }

    private static int? BlockEnd(string source, int openBrace)
    {
        var depth = 0;
        for (var i = openBrace; i < source.Length; i++)
        {
            if (source[i] == '{') depth++;
            else if (source[i] == '}' && --depth == 0) return i;
        }

        return null;
    }

    private static string Unquote(string literal) =>
        literal.TrimStart('$', '@').Trim('"').Replace("\\\\", "\\");

    [GeneratedRegex(@"\{[^{}]*\}")]
    internal static partial Regex Hole();

    [GeneratedRegex(@"\bclass\s+(\w+)")]
    private static partial Regex ClassDecl();

    [GeneratedRegex(@"(?:\bLocation|\blocation)\s*=\s*(?!=)")]
    private static partial Regex LocationAssignment();

    [GeneratedRegex(@"\$?""(?:[^""\\]|\\.)*""")]
    private static partial Regex StringLiteral();

    [GeneratedRegex(@"\b(?:WalkContainer|WalkDrawingText)\([^,]+,\s*(\$?""(?:[^""\\]|\\.)*"")")]
    private static partial Regex WalkCall();

    [GeneratedRegex(@"\bProperty\(""([^""]+)""")]
    private static partial Regex PropertyCall();

    [GeneratedRegex(@"=>\s*\(""([^""]+)"",")]
    private static partial Regex SwitchLabel();

    [GeneratedRegex(@"ForcedMaskValue\s*=\s*([^,\r\n}]+)")]
    private static partial Regex ForcedMask();

    [GeneratedRegex(@"\bif\s*\(\s*write\s*\)\s*\{")]
    private static partial Regex WriteIf();

    [GeneratedRegex(@"\b([A-Z]\w+)\s*\(")]
    private static partial Regex MethodCall();

    [GeneratedRegex(@",\s*((?:""[^""]*""|string\.Empty|AnonymousName|OfficeCommon\.AnonymousName))\);\s*$")]
    private static partial Regex ForcedPropertyArgument();

    [GeneratedRegex(@"^\s*(?:(?:private|public|internal|protected)\s+)+(?:static\s+)?(?:[\w<>\[\]?,.]+\s+)+(\w+)\s*(?:<[^>]*>)?\(", RegexOptions.Multiline)]
    private static partial Regex MethodDecl();

    [GeneratedRegex(@"\.Remove\(\)|\.RemoveAllChildren\(|\bDeletePart\(|\.DataType\s*=")]
    private static partial Regex StructuralWrite();

    [GeneratedRegex(@"\bcase\s+(\w+)|\bChildParts<(\w+)>")]
    private static partial Regex CaseOrChildParts();

    [GeneratedRegex(@"\b(\w+\.(?:DisplayName|UserId|ProviderId|Name|Initials))\s*=\s*([^;]+);")]
    private static partial Regex AttributeRewrite();
}
