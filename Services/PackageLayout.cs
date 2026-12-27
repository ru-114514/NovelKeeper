namespace NovelKeeper.Services;

/// <summary>パッケージ表示で、キーボードで動く向き</summary>
public enum CardMove { Left, Right, Up, Down, Home, End, PageUp, PageDown }

/// <summary>パッケージ表示の、カードの大きさと並べ方の規則（画面に触れないので、そのままテストできる）</summary>
public static class PackageLayout
{
    public const double MinWidth = 100, MaxWidth = 260, DefaultWidth = 160;

    /// <summary>カードどうしの、いちばん狭いすき間（左右の端も同じだけあける）</summary>
    public const double Gap = 14;

    /// <summary>絵の下に出す文字（作品名とプレイ時間）の高さ（48）と、絵との間のすき間（6）。PackageView.xaml と合わせる</summary>
    public const double TextHeight = 54;

    /// <summary>範囲に収める（数でない値は初期の大きさ）</summary>
    public static double NormalizeWidth(double width) =>
        double.IsFinite(width) ? Math.Round(Math.Clamp(width, MinWidth, MaxWidth)) : DefaultWidth;

    /// <summary>ホイール1回分：奥へ回すと大きく、手前へ回すと小さく</summary>
    public static double StepWidth(double current, int wheelDelta) =>
        NormalizeWidth(NormalizeWidth(current) + 10 * Math.Sign(wheelDelta));

    /// <summary>カード1枚の高さ。絵の枠は正方形（縦長のパッケージと横長の絵が混ざるので、どちらも同じくらいの大きさに見せる）</summary>
    public static double CardHeight(double cardWidth) => cardWidth + TextHeight;

    /// <param name="Pitch">隣のカードまでの間隔（左端から左端まで）</param>
    /// <param name="Left">1列目の左の余白</param>
    public readonly record struct Shape(int Columns, int Rows, double Pitch, double RowHeight, double Left);

    /// <summary>幅に入るだけ横に並べ、余った幅はすき間に等しく分ける。1枚も入らない幅でも1列は出す</summary>
    public static Shape Arrange(double viewWidth, double cardWidth, int count)
    {
        var columns = Math.Max(1, (int)Math.Floor((viewWidth - Gap) / (cardWidth + Gap)));
        var gap = Math.Max(Gap, (viewWidth - columns * cardWidth) / (columns + 1));
        return new Shape(columns, (count + columns - 1) / columns, cardWidth + gap, CardHeight(cardWidth) + Gap, gap);
    }

    /// <summary>見えている行と、その前後1行の作品（最初と最後の番号）。0本なら (0, -1)</summary>
    public static (int First, int Last) Visible(Shape s, double offset, double viewHeight, int count)
    {
        if (count <= 0) return (0, -1);
        var top = Math.Clamp((int)Math.Floor(offset / s.RowHeight) - 1, 0, s.Rows - 1);
        var bottom = Math.Clamp((int)Math.Floor((offset + viewHeight) / s.RowHeight) + 1, top, s.Rows - 1);
        return (top * s.Columns, Math.Min(count, (bottom + 1) * s.Columns) - 1);
    }

    /// <summary>今の番号から動いた先の番号。何も選んでいなければ最初の作品。行き先がなければ動かない。0本なら -1</summary>
    public static int Move(int index, int count, int columns, int pageRows, CardMove move)
    {
        if (count <= 0) return -1;
        if (index < 0) return 0;
        var lastRow = (count - 1) / columns;
        int Down(int rows)
        {
            var row = Math.Min(lastRow, index / columns + rows);
            return row == index / columns ? index : Math.Min(count - 1, row * columns + index % columns);
        }
        int Up(int rows) => Math.Max(0, index / columns - rows) * columns + index % columns;
        return move switch
        {
            CardMove.Left => Math.Max(0, index - 1),
            CardMove.Right => Math.Min(count - 1, index + 1),
            CardMove.Up => Up(1),
            CardMove.Down => Down(1),
            CardMove.PageUp => Up(Math.Max(1, pageRows)),
            CardMove.PageDown => Down(Math.Max(1, pageRows)),
            CardMove.Home => 0,
            _ => count - 1,
        };
    }
}
