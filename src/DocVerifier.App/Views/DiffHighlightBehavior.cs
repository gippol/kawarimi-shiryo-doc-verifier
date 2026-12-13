using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using DocVerifier.App.ViewModels;

namespace DocVerifier.App.Views;

/// <summary>
/// <see cref="HighlightPiece"/> のリストを受け取り、差分部分を色付きハイライトで <see cref="TextBlock"/> に描画する。
/// </summary>
public static class DiffHighlightBehavior
{
    public static readonly DependencyProperty PiecesProperty =
        DependencyProperty.RegisterAttached(
            "Pieces",
            typeof(IReadOnlyList<HighlightPiece>),
            typeof(DiffHighlightBehavior),
            new PropertyMetadata(null, OnChanged));

    public static readonly DependencyProperty IsRestoredSideProperty =
        DependencyProperty.RegisterAttached(
            "IsRestoredSide",
            typeof(bool),
            typeof(DiffHighlightBehavior),
            new PropertyMetadata(false, OnChanged));

    public static IReadOnlyList<HighlightPiece>? GetPieces(DependencyObject obj) =>
        (IReadOnlyList<HighlightPiece>?)obj.GetValue(PiecesProperty);

    public static void SetPieces(DependencyObject obj, IReadOnlyList<HighlightPiece>? value) =>
        obj.SetValue(PiecesProperty, value);

    public static bool GetIsRestoredSide(DependencyObject obj) =>
        (bool)obj.GetValue(IsRestoredSideProperty);

    public static void SetIsRestoredSide(DependencyObject obj, bool value) =>
        obj.SetValue(IsRestoredSideProperty, value);

    private static readonly SolidColorBrush DeletedBg = Freeze(0xFF, 0xCE, 0xCB);
    private static readonly SolidColorBrush DeletedFg = Freeze(0x82, 0x07, 0x1E);
    private static readonly SolidColorBrush InsertedBg = Freeze(0xAC, 0xEE, 0xBB);
    private static readonly SolidColorBrush InsertedFg = Freeze(0x11, 0x63, 0x29);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock tb)
        {
            return;
        }

        tb.Inlines.Clear();
        var pieces = GetPieces(tb);
        if (pieces is null || pieces.Count == 0)
        {
            return;
        }

        var isRestored = GetIsRestoredSide(tb);
        foreach (var piece in pieces)
        {
            var run = new Run(piece.Text);
            if (piece.IsChanged)
            {
                run.Background = isRestored ? InsertedBg : DeletedBg;
                run.Foreground = isRestored ? InsertedFg : DeletedFg;
                run.FontWeight = FontWeights.SemiBold;
            }

            tb.Inlines.Add(run);
        }
    }

    private static SolidColorBrush Freeze(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
