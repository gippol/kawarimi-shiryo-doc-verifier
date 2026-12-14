using System.Text.RegularExpressions;
using DocVerifier.Core.Models;

namespace DocVerifier.Core.Comparison;

/// <summary>
/// KawarimiShiryo の仕様上、匿名化→復元を行っても元に戻らない「想定内差分」を判定する（Level 3）。
/// </summary>
public static partial class ExpectedDiffClassifier
{
    public const string AnonymousName = "Anonymous";
    public const string AnonymousInitials = "AN";
    public const string AnonymousCompany = "Company";

    public static bool IsForcedMaskMetadata(string fieldKind, string original, string restored)
    {
        if (string.IsNullOrEmpty(original))
        {
            return false;
        }

        return fieldKind switch
        {
            "Creator" or "LastModifiedBy" or "CommentAuthor" => string.Equals(restored, AnonymousName, StringComparison.Ordinal),
            "CommentInitials" => string.Equals(restored, AnonymousInitials, StringComparison.Ordinal),
            "Company" => string.Equals(restored, AnonymousCompany, StringComparison.Ordinal),
            "Manager" => restored.Length == 0,
            _ => false,
        };
    }

    /// <summary>Excel の数式において、シート名参照のシングルクォート有無のみが変化したかを判定する。</summary>
    public static bool IsExcelFormulaSheetQuoteOnly(string original, string restored)
    {
        if (string.Equals(original, restored, StringComparison.Ordinal))
        {
            return false;
        }

        return string.Equals(NormalizeSheetQuotes(original), NormalizeSheetQuotes(restored), StringComparison.Ordinal);
    }

    public static bool IsExcelInlineStringConversion(ExcelCellModel original, ExcelCellModel restored) =>
        string.Equals(original.RawStorage, "SharedString", StringComparison.Ordinal) &&
        string.Equals(restored.RawStorage, "InlineString", StringComparison.Ordinal) &&
        string.Equals(original.LogicalType, restored.LogicalType, StringComparison.Ordinal) &&
        string.Equals(original.Value, restored.Value, StringComparison.Ordinal);

    internal static string NormalizeSheetQuotes(string formula) =>
        QuotedSheetRefRegex().Replace(formula, m => m.Groups[1].Value.Replace("''", "'") + "!");

    [GeneratedRegex(@"'((?:[^']|'')+)'!", RegexOptions.CultureInvariant)]
    private static partial Regex QuotedSheetRefRegex();
}
