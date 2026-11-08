namespace NovelKeeper.Services;

/// <summary>画面全体（すべてのモニターを合わせた範囲。WPF の単位）</summary>
public readonly record struct ScreenArea(double Left, double Top, double Width, double Height);

/// <summary>
/// 覚えておいたウィンドウの位置・大きさを、今の画面に収まるように直す決まり。
/// モニターを外した・解像度を変えたときに、画面の外や画面より大きいウィンドウで開かないようにする
/// </summary>
public static class WindowPlacement
{
    /// <summary>左上の位置が画面の中か（少しのはみ出しはよい。右と下は、つかむ所が見えるよう 100 残す）。覚えていなければ false</summary>
    public static bool IsOnScreen(double? left, double? top, ScreenArea screen) =>
        left is double l && top is double t && double.IsFinite(l) && double.IsFinite(t) &&
        l > screen.Left - 50 && t > screen.Top - 50 &&
        l < screen.Left + screen.Width - 100 && t < screen.Top + screen.Height - 100;

    /// <summary>覚えておいた大きさを、最小〜画面の大きさに収める。覚えていない・壊れた値なら null（決まった大きさで開く）</summary>
    public static (double Width, double Height)? FitSize(double? width, double? height, ScreenArea screen, double minWidth, double minHeight)
    {
        if (width is not double w || height is not double h || !double.IsFinite(w) || !double.IsFinite(h)) return null;
        return (Math.Clamp(w, minWidth, Math.Max(minWidth, screen.Width)), Math.Clamp(h, minHeight, Math.Max(minHeight, screen.Height)));
    }
}
