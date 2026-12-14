namespace DocVerifier.Core.Models;

public enum VerificationMode
{
    /// <summary>KawarimiShiryo の仕様上元に戻らない差分（強制匿名化メタデータ・Excel InlineString 化等）を想定内差分として分類する。</summary>
    KawarimiCompat,

    /// <summary>すべての差分を厳格に不一致（Error）または警告（Warning）として扱う。</summary>
    Strict,
}

public sealed class VerifyOptions
{
    public VerificationMode Mode { get; init; } = VerificationMode.KawarimiCompat;

    public bool FailOnWarning { get; init; }

    /// <summary>フォルダ比較時に除外する glob 風パターン（相対パスに対して判定）。</summary>
    public IReadOnlyList<string> IgnorePatterns { get; init; } = [];

    /// <summary>
    /// KawarimiShiryo が出力しなかったファイル（書き出しの記録 report-*.json から読む）。
    /// compat モードでは、ここにあるファイルが復元側に無いことを想定内（<see cref="FileVerdict.NotExportedByKawarimi"/>）として扱う。
    /// </summary>
    public IReadOnlyList<KawarimiSkippedFile> KawarimiSkipped { get; init; } = [];
}

/// <summary>KawarimiShiryo が出力しなかったファイル。RelativePath は KawarimiShiryo の入力フォルダからの相対パス（区切りは /）。</summary>
public sealed record KawarimiSkippedFile(string RelativePath, string Reason, string ReasonText, string Detail);

public enum DiffLevel
{
    Level0Integrity,
    Level1Content,
    Level2StructureAndStyle,
}

public enum DiffSeverity
{
    Error,
    Warning,
    Expected,
}

public enum FileVerdict
{
    ExactMatch,
    MatchedWithExpectedDiffs,
    Mismatch,
    MissingInRestored,
    ExtraInRestored,
    Error,

    /// <summary>KawarimiShiryo が出力しなかったため、復元側に無くて当然のファイル（compat モードのみ）。</summary>
    NotExportedByKawarimi,
}

public sealed class DiffItem
{
    public required DiffLevel Level { get; init; }

    public required DiffSeverity Severity { get; init; }

    /// <summary>差分の種類（例: ForcedMaskMetadata, CellValueMismatch, RunFormatDiff 等）。</summary>
    public required string Category { get; init; }

    /// <summary>文書内の位置（例: "本文 段落 3", "Sheet1!B2", "プロパティ: 作成者"）。</summary>
    public required string Location { get; init; }

    public required string Message { get; init; }

    public string? OriginalValue { get; init; }

    public string? RestoredValue { get; init; }
}

public sealed class FileComparisonResult
{
    public required string RelativePath { get; init; }

    public required string Format { get; init; }

    public required FileVerdict Verdict { get; init; }

    public string? OriginalFullPath { get; init; }

    public string? RestoredFullPath { get; init; }

    public string? ErrorMessage { get; init; }

    public required IReadOnlyList<DiffItem> Diffs { get; init; }

    public NormalizedDocument? OriginalNormalized { get; init; }

    public NormalizedDocument? RestoredNormalized { get; init; }

    public int ErrorCount => Diffs.Count(d => d.Severity == DiffSeverity.Error);

    public int WarningCount => Diffs.Count(d => d.Severity == DiffSeverity.Warning);

    public int ExpectedDiffCount => Diffs.Count(d => d.Severity == DiffSeverity.Expected);
}

public sealed class VerificationReport
{
    public required DateTimeOffset GeneratedAt { get; init; }

    public required string OriginalTarget { get; init; }

    public required string RestoredTarget { get; init; }

    public required VerificationMode Mode { get; init; }

    public required bool FailOnWarning { get; init; }

    public required IReadOnlyList<FileComparisonResult> Files { get; init; }

    public int TotalFiles => Files.Count;

    public int ExactMatchCount => Files.Count(f => f.Verdict == FileVerdict.ExactMatch);

    public int MatchedWithExpectedCount => Files.Count(f => f.Verdict == FileVerdict.MatchedWithExpectedDiffs);

    public int MismatchCount => Files.Count(f => f.Verdict == FileVerdict.Mismatch);

    public int MissingCount => Files.Count(f => f.Verdict == FileVerdict.MissingInRestored);

    public int ExtraCount => Files.Count(f => f.Verdict == FileVerdict.ExtraInRestored);

    public int ErrorFileCount => Files.Count(f => f.Verdict == FileVerdict.Error);

    public int NotExportedCount => Files.Count(f => f.Verdict == FileVerdict.NotExportedByKawarimi);

    public int TotalErrors => Files.Sum(f => f.ErrorCount);

    public int TotalWarnings => Files.Sum(f => f.WarningCount);

    public int TotalExpectedDiffs => Files.Sum(f => f.ExpectedDiffCount);

    public bool Passed =>
        MismatchCount == 0 &&
        MissingCount == 0 &&
        ExtraCount == 0 &&
        ErrorFileCount == 0 &&
        (!FailOnWarning || TotalWarnings == 0);
}
