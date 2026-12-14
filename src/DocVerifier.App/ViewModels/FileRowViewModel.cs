using System.Windows.Media;
using DocVerifier.Core.Models;

namespace DocVerifier.App.ViewModels;

public sealed class FileRowViewModel
{
    public FileRowViewModel(FileComparisonResult result)
    {
        Result = result;
        Diffs = result.Diffs.Select(d => new DiffRowViewModel(d)).ToList();
    }

    public FileComparisonResult Result { get; }

    public string RelativePath => Result.RelativePath;

    public string Format => Result.Format;

    public FileVerdict Verdict => Result.Verdict;

    public int ErrorCount => Result.ErrorCount;

    public int WarningCount => Result.WarningCount;

    public int ExpectedDiffCount => Result.ExpectedDiffCount;

    public bool HasAnyDiff => Result.Diffs.Count > 0;

    public bool IsFailure => Result.Verdict is FileVerdict.Mismatch or FileVerdict.MissingInRestored or FileVerdict.ExtraInRestored or FileVerdict.Error;

    public IReadOnlyList<DiffRowViewModel> Diffs { get; }

    public string VerdictLabel => Result.Verdict switch
    {
        FileVerdict.ExactMatch => "完全一致",
        FileVerdict.MatchedWithExpectedDiffs => "想定内差分のみ",
        FileVerdict.Mismatch => "不一致",
        FileVerdict.MissingInRestored => "欠損",
        FileVerdict.ExtraInRestored => "余剰",
        FileVerdict.Error => "エラー",
        FileVerdict.NotExportedByKawarimi => "出力対象外",
        _ => Result.Verdict.ToString(),
    };

    public Brush VerdictBackground => Result.Verdict switch
    {
        FileVerdict.ExactMatch => Freeze(0xDA, 0xFB, 0xE1),
        FileVerdict.MatchedWithExpectedDiffs or FileVerdict.NotExportedByKawarimi => Freeze(0xDD, 0xF4, 0xFF),
        _ => Freeze(0xFF, 0xEB, 0xE9),
    };

    public Brush VerdictForeground => Result.Verdict switch
    {
        FileVerdict.ExactMatch => Freeze(0x11, 0x63, 0x29),
        FileVerdict.MatchedWithExpectedDiffs or FileVerdict.NotExportedByKawarimi => Freeze(0x05, 0x50, 0xAE),
        _ => Freeze(0x82, 0x07, 0x1E),
    };

    private static SolidColorBrush Freeze(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
