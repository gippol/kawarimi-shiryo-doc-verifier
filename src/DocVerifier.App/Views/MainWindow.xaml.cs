using System.Windows;
using System.Windows.Controls;
using DocVerifier.App.ViewModels;
using Microsoft.Win32;

namespace DocVerifier.App.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;
    }

    private void BrowseOriginalFile_Click(object sender, RoutedEventArgs e)
    {
        if (PickFile("元ファイルを選択") is { } path)
        {
            _vm.OriginalPath = path;
        }
    }

    private void BrowseOriginalFolder_Click(object sender, RoutedEventArgs e)
    {
        if (PickFolder("元フォルダを選択") is { } path)
        {
            _vm.OriginalPath = path;
        }
    }

    private void BrowseRestoredFile_Click(object sender, RoutedEventArgs e)
    {
        if (PickFile("復元後ファイルを選択") is { } path)
        {
            _vm.RestoredPath = path;
        }
    }

    private void BrowseRestoredFolder_Click(object sender, RoutedEventArgs e)
    {
        if (PickFolder("復元後フォルダを選択") is { } path)
        {
            _vm.RestoredPath = path;
        }
    }

    private void BrowseKawarimiReport_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "KawarimiShiryo の書き出しの記録（report-*.json）を選択",
            Filter = "書き出しの記録 (report-*.json)|report-*.json|JSON (*.json)|*.json",
        };
        if (dlg.ShowDialog() == true)
        {
            _vm.KawarimiReportPath = dlg.FileName;
        }
    }

    private void PathBox_PreviewDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
    }

    private void OriginalPath_PreviewDrop(object sender, DragEventArgs e)
    {
        if (ExtractFirstDroppedPath(e) is { } path)
        {
            _vm.OriginalPath = path;
            e.Handled = true;
        }
    }

    private void RestoredPath_PreviewDrop(object sender, DragEventArgs e)
    {
        if (ExtractFirstDroppedPath(e) is { } path)
        {
            _vm.RestoredPath = path;
            e.Handled = true;
        }
    }

    private void SeverityFilter_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb && rb.Tag is string tag)
        {
            _vm.SeverityFilter = tag;
        }
    }

    private static string? ExtractFirstDroppedPath(DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } paths)
        {
            return paths[0];
        }

        return null;
    }

    private static string? PickFile(string title)
    {
        var dlg = new OpenFileDialog
        {
            Title = title,
            Filter = "対応ドキュメント (*.docx;*.docm;*.xlsx;*.xlsm;*.pptx;*.pptm;*.txt;*.csv;*.tsv;*.md;*.json;*.xml)|*.docx;*.docm;*.xlsx;*.xlsm;*.pptx;*.pptm;*.txt;*.csv;*.tsv;*.md;*.json;*.xml|すべてのファイル (*.*)|*.*",
        };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    private static string? PickFolder(string title)
    {
        var dlg = new OpenFolderDialog { Title = title };
        return dlg.ShowDialog() == true ? dlg.FolderName : null;
    }
}
