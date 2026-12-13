using System.Windows.Media;
using DocVerifier.Core.Models;

namespace DocVerifier.App.ViewModels;

public sealed record HighlightPiece(string Text, bool IsChanged);

public sealed class DiffRowViewModel
{
    public DiffRowViewModel(DiffItem item)
    {
        Item = item;
        (OriginalPieces, RestoredPieces) = BuildPieces(item.OriginalValue, item.RestoredValue);
    }

    public DiffItem Item { get; }

    public DiffSeverity Severity => Item.Severity;

    public DiffLevel Level => Item.Level;

    public string SeverityLabel => Item.Severity switch
    {
        DiffSeverity.Error => "Error",
        DiffSeverity.Warning => "Warning",
        DiffSeverity.Expected => "Expected",
        _ => Item.Severity.ToString(),
    };

    public Brush SeverityBackground => Item.Severity switch
    {
        DiffSeverity.Error => CreateBrush(0xFF, 0xEB, 0xE9),
        DiffSeverity.Warning => CreateBrush(0xFF, 0xF8, 0xC5),
        DiffSeverity.Expected => CreateBrush(0xDD, 0xF4, 0xFF),
        _ => Brushes.Transparent,
    };

    public Brush SeverityForeground => Item.Severity switch
    {
        DiffSeverity.Error => CreateBrush(0x82, 0x07, 0x1E),
        DiffSeverity.Warning => CreateBrush(0x63, 0x3C, 0x01),
        DiffSeverity.Expected => CreateBrush(0x05, 0x50, 0xAE),
        _ => Brushes.Black,
    };

    public string LevelLabel => Item.Level switch
    {
        DiffLevel.Level0Integrity => "L0: 整合性",
        DiffLevel.Level1Content => "L1: 内容",
        DiffLevel.Level2StructureAndStyle => "L2: 構造/書式",
        _ => Item.Level.ToString(),
    };

    public string Category => Item.Category;

    public string Location => Item.Location;

    public string Message => Item.Message;

    public string OriginalPreview => Clip(Item.OriginalValue);

    public string RestoredPreview => Clip(Item.RestoredValue);

    public IReadOnlyList<HighlightPiece> OriginalPieces { get; }

    public IReadOnlyList<HighlightPiece> RestoredPieces { get; }

    private static (IReadOnlyList<HighlightPiece> Original, IReadOnlyList<HighlightPiece> Restored) BuildPieces(string? orig, string? rest)
    {
        if (orig is null && rest is null)
        {
            return ([new HighlightPiece("(なし)", false)], [new HighlightPiece("(なし)", false)]);
        }

        if (orig is null)
        {
            return ([new HighlightPiece("(なし)", false)], [new HighlightPiece(rest!, true)]);
        }

        if (rest is null)
        {
            return ([new HighlightPiece(orig, true)], [new HighlightPiece("(なし)", false)]);
        }

        var prefix = 0;
        var min = Math.Min(orig.Length, rest.Length);
        while (prefix < min && orig[prefix] == rest[prefix])
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < min - prefix && orig[orig.Length - 1 - suffix] == rest[rest.Length - 1 - suffix])
        {
            suffix++;
        }

        return (Split(orig, prefix, suffix), Split(rest, prefix, suffix));

        static IReadOnlyList<HighlightPiece> Split(string s, int pre, int suf)
        {
            if (s.Length == 0)
            {
                return [new HighlightPiece("(空文字)", false)];
            }

            var list = new List<HighlightPiece>(3);
            if (pre > 0) list.Add(new HighlightPiece(s[..pre], false));
            var midLen = s.Length - pre - suf;
            if (midLen > 0) list.Add(new HighlightPiece(s.Substring(pre, midLen), true));
            if (suf > 0) list.Add(new HighlightPiece(s[^suf..], false));
            return list;
        }
    }

    private static string Clip(string? value)
    {
        if (value is null) return "(なし)";
        var single = value.Replace("\r\n", "⏎ ").Replace("\n", "⏎ ").Replace("\r", "⏎ ");
        return single.Length > 80 ? single[..80] + "…" : single;
    }

    private static SolidColorBrush CreateBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
