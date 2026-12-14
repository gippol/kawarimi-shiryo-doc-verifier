using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using DocVerifier.Core.Comparison;
using DocVerifier.Core.Models;
using DocVerifier.Core.Reporting;
using Microsoft.Win32;

namespace DocVerifier.App.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private string _originalPath = string.Empty;
    private string _restoredPath = string.Empty;
    private bool _isStrictMode;
    private bool _failOnWarning;
    private string _ignorePatternsText = string.Empty;
    private string _kawarimiReportPath = string.Empty;
    private bool _isRunning;
    private string _statusMessage = "元のファイル（またはフォルダ）と復元後のファイル（またはフォルダ）を指定して「検証を実行」を押してください。";
    private VerificationReport? _lastReport;

    private bool _onlyFilesWithDiffs;
    private bool _onlyFailedFiles;
    private FileRowViewModel? _selectedFile;

    private string _severityFilter = "All"; // All | Error | Warning | Expected
    private string _diffSearchText = string.Empty;
    private DiffRowViewModel? _selectedDiff;

    private readonly List<FileRowViewModel> _allFiles = [];

    public MainViewModel()
    {
        RunVerifyCommand = new AsyncRelayCommand(RunVerifyAsync, CanRunVerify);
        SwapPathsCommand = new RelayCommand(SwapPaths, () => !IsRunning && (!string.IsNullOrWhiteSpace(OriginalPath) || !string.IsNullOrWhiteSpace(RestoredPath)));
        OpenHtmlReportCommand = new RelayCommand(OpenHtmlReport, () => HasReport);
        SaveHtmlReportCommand = new RelayCommand(SaveHtmlReport, () => HasReport);
        SaveMarkdownReportCommand = new RelayCommand(SaveMarkdownReport, () => HasReport);
        SaveJsonReportCommand = new RelayCommand(SaveJsonReport, () => HasReport);
        DumpNormalizedCommand = new RelayCommand(DumpNormalized, () => HasReport);
    }

    public AsyncRelayCommand RunVerifyCommand { get; }
    public RelayCommand SwapPathsCommand { get; }
    public RelayCommand OpenHtmlReportCommand { get; }
    public RelayCommand SaveHtmlReportCommand { get; }
    public RelayCommand SaveMarkdownReportCommand { get; }
    public RelayCommand SaveJsonReportCommand { get; }
    public RelayCommand DumpNormalizedCommand { get; }

    public ObservableCollection<FileRowViewModel> FilteredFiles { get; } = [];
    public ObservableCollection<DiffRowViewModel> FilteredDiffs { get; } = [];

    public string OriginalPath
    {
        get => _originalPath;
        set
        {
            if (SetProperty(ref _originalPath, value))
            {
                RunVerifyCommand.RaiseCanExecuteChanged();
                SwapPathsCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string RestoredPath
    {
        get => _restoredPath;
        set
        {
            if (SetProperty(ref _restoredPath, value))
            {
                RunVerifyCommand.RaiseCanExecuteChanged();
                SwapPathsCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsStrictMode
    {
        get => _isStrictMode;
        set => SetProperty(ref _isStrictMode, value);
    }

    public bool FailOnWarning
    {
        get => _failOnWarning;
        set => SetProperty(ref _failOnWarning, value);
    }

    public string IgnorePatternsText
    {
        get => _ignorePatternsText;
        set => SetProperty(ref _ignorePatternsText, value);
    }

    /// <summary>KawarimiShiryo の書き出しの記録（report-*.json）。空なら使わない。</summary>
    public string KawarimiReportPath
    {
        get => _kawarimiReportPath;
        set => SetProperty(ref _kawarimiReportPath, value);
    }

    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (SetProperty(ref _isRunning, value))
            {
                RunVerifyCommand.RaiseCanExecuteChanged();
                SwapPathsCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public bool HasReport => _lastReport is not null;

    public string OverallVerdictText => _lastReport is null
        ? "未実行"
        : _lastReport.Passed ? "PASS（一致）" : "FAIL（不一致あり）";

    public Brush OverallVerdictBackground => _lastReport is null
        ? Freeze(0xEA, 0xEE, 0xF2)
        : _lastReport.Passed ? Freeze(0xDA, 0xFB, 0xE1) : Freeze(0xFF, 0xEB, 0xE9);

    public Brush OverallVerdictForeground => _lastReport is null
        ? Freeze(0x57, 0x60, 0x6A)
        : _lastReport.Passed ? Freeze(0x11, 0x63, 0x29) : Freeze(0x82, 0x07, 0x1E);

    public string SummaryDetailText => _lastReport is null
        ? "元と復元後のファイル・フォルダをドラッグ＆ドロップまたは選択してください。"
        : $"ファイル計 {_lastReport.TotalFiles}（完全一致 {_lastReport.ExactMatchCount} / 想定内差分のみ {_lastReport.MatchedWithExpectedCount} / 不一致 {_lastReport.MismatchCount} / 欠損 {_lastReport.MissingCount} / 余剰 {_lastReport.ExtraCount} / エラー {_lastReport.ErrorFileCount}{(_lastReport.NotExportedCount > 0 ? $" / 出力対象外 {_lastReport.NotExportedCount}" : string.Empty)}）   |   差分: Error {_lastReport.TotalErrors} / Warning {_lastReport.TotalWarnings} / Expected {_lastReport.TotalExpectedDiffs}";

    public bool OnlyFilesWithDiffs
    {
        get => _onlyFilesWithDiffs;
        set
        {
            if (SetProperty(ref _onlyFilesWithDiffs, value))
            {
                ApplyFileFilter();
            }
        }
    }

    public bool OnlyFailedFiles
    {
        get => _onlyFailedFiles;
        set
        {
            if (SetProperty(ref _onlyFailedFiles, value))
            {
                ApplyFileFilter();
            }
        }
    }

    public FileRowViewModel? SelectedFile
    {
        get => _selectedFile;
        set
        {
            if (SetProperty(ref _selectedFile, value))
            {
                OnPropertyChanged(nameof(SelectedFileHeader));
                ApplyDiffFilter();
            }
        }
    }

    public string SelectedFileHeader => SelectedFile is null
        ? "ファイルを選択すると差分詳細が表示されます"
        : $"{SelectedFile.RelativePath}（{SelectedFile.Format} / {SelectedFile.VerdictLabel}）";

    public string SeverityFilter
    {
        get => _severityFilter;
        set
        {
            if (SetProperty(ref _severityFilter, value))
            {
                ApplyDiffFilter();
            }
        }
    }

    public string DiffSearchText
    {
        get => _diffSearchText;
        set
        {
            if (SetProperty(ref _diffSearchText, value))
            {
                ApplyDiffFilter();
            }
        }
    }

    public DiffRowViewModel? SelectedDiff
    {
        get => _selectedDiff;
        set => SetProperty(ref _selectedDiff, value);
    }

    private bool CanRunVerify() =>
        !IsRunning &&
        !string.IsNullOrWhiteSpace(OriginalPath) &&
        !string.IsNullOrWhiteSpace(RestoredPath);

    private void SwapPaths()
    {
        (OriginalPath, RestoredPath) = (RestoredPath, OriginalPath);
    }

    private async Task RunVerifyAsync()
    {
        IsRunning = true;
        StatusMessage = "検証中...";
        try
        {
            var orig = OriginalPath.Trim().Trim('"');
            var rest = RestoredPath.Trim().Trim('"');
            var ignores = IgnorePatternsText
                .Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            var kawarimiReport = KawarimiReportPath.Trim().Trim('"');
            var options = new VerifyOptions
            {
                Mode = IsStrictMode ? VerificationMode.Strict : VerificationMode.KawarimiCompat,
                FailOnWarning = FailOnWarning,
                IgnorePatterns = ignores,
                KawarimiSkipped = kawarimiReport.Length == 0 ? [] : KawarimiManifest.LoadSkipped(kawarimiReport),
            };

            var report = await Task.Run(() => new FolderVerifier().Verify(orig, rest, options));

            _lastReport = report;
            _allFiles.Clear();
            _allFiles.AddRange(report.Files.Select(f => new FileRowViewModel(f)));

            NotifyReportChanged();
            ApplyFileFilter();

            StatusMessage = report.Passed
                ? $"検証完了（{report.GeneratedAt:HH:mm:ss}）: 問題なし（{report.TotalFiles} ファイル）"
                : $"検証完了（{report.GeneratedAt:HH:mm:ss}）: Error {report.TotalErrors} 件、対象 {report.TotalFiles} ファイル";
        }
        catch (Exception ex)
        {
            StatusMessage = $"エラー: {ex.Message}";
        }
        finally
        {
            IsRunning = false;
        }
    }

    private void ApplyFileFilter()
    {
        var previousPath = SelectedFile?.RelativePath;
        FilteredFiles.Clear();

        foreach (var file in _allFiles)
        {
            if (OnlyFailedFiles && !file.IsFailure)
            {
                continue;
            }

            if (OnlyFilesWithDiffs && !file.HasAnyDiff)
            {
                continue;
            }

            FilteredFiles.Add(file);
        }

        SelectedFile = FilteredFiles.FirstOrDefault(f => string.Equals(f.RelativePath, previousPath, StringComparison.OrdinalIgnoreCase))
            ?? FilteredFiles.FirstOrDefault(f => f.IsFailure)
            ?? FilteredFiles.FirstOrDefault();
    }

    private void ApplyDiffFilter()
    {
        FilteredDiffs.Clear();
        if (SelectedFile is null)
        {
            SelectedDiff = null;
            return;
        }

        var query = DiffSearchText.Trim();
        foreach (var diff in SelectedFile.Diffs)
        {
            if (SeverityFilter != "All" && !string.Equals(diff.Severity.ToString(), SeverityFilter, StringComparison.Ordinal))
            {
                continue;
            }

            if (query.Length > 0 &&
                !ContainsIgnoreCase(diff.Location, query) &&
                !ContainsIgnoreCase(diff.Category, query) &&
                !ContainsIgnoreCase(diff.Message, query) &&
                !ContainsIgnoreCase(diff.Item.OriginalValue, query) &&
                !ContainsIgnoreCase(diff.Item.RestoredValue, query))
            {
                continue;
            }

            FilteredDiffs.Add(diff);
        }

        SelectedDiff = FilteredDiffs.FirstOrDefault();
    }

    private void OpenHtmlReport()
    {
        if (_lastReport is null) return;
        try
        {
            var tempPath = Path.Combine(Path.GetTempPath(), $"DocVerifier_Report_{DateTime.Now:yyyyMMdd_HHmmss}.html");
            HtmlReportWriter.Write(_lastReport, tempPath);
            Process.Start(new ProcessStartInfo(tempPath) { UseShellExecute = true });
            StatusMessage = $"HTML レポートをブラウザで開きました: {tempPath}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"HTML レポートの表示に失敗しました: {ex.Message}";
        }
    }

    private void SaveHtmlReport()
    {
        if (_lastReport is null) return;
        var dlg = new SaveFileDialog
        {
            Filter = "HTML ファイル (*.html)|*.html",
            FileName = $"verify_report_{DateTime.Now:yyyyMMdd_HHmmss}.html",
        };
        if (dlg.ShowDialog() == true)
        {
            HtmlReportWriter.Write(_lastReport, dlg.FileName);
            StatusMessage = $"HTML レポートを保存しました: {dlg.FileName}";
        }
    }

    private void SaveMarkdownReport()
    {
        if (_lastReport is null) return;
        var dlg = new SaveFileDialog
        {
            Filter = "Markdown ファイル (*.md)|*.md",
            FileName = $"verify_report_{DateTime.Now:yyyyMMdd_HHmmss}.md",
        };
        if (dlg.ShowDialog() == true)
        {
            MarkdownReportWriter.Write(_lastReport, dlg.FileName);
            StatusMessage = $"Markdown レポートを保存しました: {dlg.FileName}";
        }
    }

    private void SaveJsonReport()
    {
        if (_lastReport is null) return;
        var dlg = new SaveFileDialog
        {
            Filter = "JSON ファイル (*.json)|*.json",
            FileName = $"verify_report_{DateTime.Now:yyyyMMdd_HHmmss}.json",
        };
        if (dlg.ShowDialog() == true)
        {
            JsonReportWriter.WriteReport(_lastReport, dlg.FileName);
            StatusMessage = $"JSON レポートを保存しました: {dlg.FileName}";
        }
    }

    private void DumpNormalized()
    {
        if (_lastReport is null) return;
        var dlg = new OpenFolderDialog { Title = "正規化 JSON スナップショットの出力先フォルダを選択" };
        if (dlg.ShowDialog() == true)
        {
            JsonReportWriter.DumpNormalizedSnapshots(_lastReport, dlg.FolderName);
            StatusMessage = $"正規化 JSON を出力しました: {dlg.FolderName}";
        }
    }

    private void NotifyReportChanged()
    {
        OnPropertyChanged(nameof(HasReport));
        OnPropertyChanged(nameof(OverallVerdictText));
        OnPropertyChanged(nameof(OverallVerdictBackground));
        OnPropertyChanged(nameof(OverallVerdictForeground));
        OnPropertyChanged(nameof(SummaryDetailText));
        OpenHtmlReportCommand.RaiseCanExecuteChanged();
        SaveHtmlReportCommand.RaiseCanExecuteChanged();
        SaveMarkdownReportCommand.RaiseCanExecuteChanged();
        SaveJsonReportCommand.RaiseCanExecuteChanged();
        DumpNormalizedCommand.RaiseCanExecuteChanged();
    }

    private static bool ContainsIgnoreCase(string? source, string value) =>
        source is not null && source.Contains(value, StringComparison.OrdinalIgnoreCase);

    private static SolidColorBrush Freeze(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
