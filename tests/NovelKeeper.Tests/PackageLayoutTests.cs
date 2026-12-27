using NovelKeeper.Services;

namespace NovelKeeper.Tests;

/// <summary>パッケージ表示の、カードの並べ方と大きさの規則</summary>
public class PackageLayoutTests
{
    [Theory]
    [InlineData(1000, 150, 6)]
    [InlineData(150 + 2 * PackageLayout.Gap, 150, 1)]
    [InlineData(80, 150, 1)]   // カード1枚に足りない幅でも、1列は出す
    [InlineData(0, 150, 1)]
    public void Columns_FitTheWidth(double view, double card, int expected)
    {
        var s = PackageLayout.Arrange(view, card, 100);
        Assert.Equal(expected, s.Columns);
        if (expected > 1) Assert.True(s.Left + (s.Columns - 1) * s.Pitch + card <= view); // 右にはみ出さない
        Assert.True(s.Pitch >= card);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(6, 1)]
    [InlineData(7, 2)]
    public void Rows_CountTheLastPartialRow(int count, int rows) =>
        Assert.Equal(rows, PackageLayout.Arrange(1000, 150, count).Rows);

    [Fact]
    public void Visible_AddsOneRowAround_AndStaysInRange()
    {
        var s = PackageLayout.Arrange(1000, 150, 100); // 6列
        Assert.Equal((0, -1), PackageLayout.Visible(s, 0, 500, 0));
        Assert.Equal(0, PackageLayout.Visible(s, 0, 500, 100).First);
        var (first, last) = PackageLayout.Visible(s, s.RowHeight * 5, s.RowHeight * 2, 100);
        Assert.Equal(4 * 6, first);          // 1つ前の行から
        Assert.InRange(last, 7 * 6 + 5, 8 * 6 + 5);
        Assert.Equal(99, PackageLayout.Visible(s, s.RowHeight * 15, s.RowHeight * 3, 100).Last);
        var past = PackageLayout.Visible(s, s.RowHeight * 999, 500, 100); // 絞り込みで短くなった直後
        Assert.True(past.First <= past.Last && past.Last == 99);
    }

    [Theory]
    [InlineData(0, CardMove.Left, 0)]
    [InlineData(7, CardMove.Left, 6)]
    [InlineData(9, CardMove.Right, 9)]
    [InlineData(1, CardMove.Up, 1)]
    [InlineData(5, CardMove.Up, 1)]
    [InlineData(1, CardMove.Down, 5)]
    [InlineData(7, CardMove.Down, 9)]  // 真下がない：最後の作品へ
    [InlineData(8, CardMove.Down, 8)]  // もう最後の行
    [InlineData(5, CardMove.Home, 0)]
    [InlineData(5, CardMove.End, 9)]
    [InlineData(1, CardMove.PageDown, 9)]
    [InlineData(9, CardMove.PageUp, 1)]
    [InlineData(-1, CardMove.Down, 0)] // 何も選んでいない
    public void Move_In10Cards4Columns(int from, CardMove move, int expected) =>
        Assert.Equal(expected, PackageLayout.Move(from, 10, 4, 2, move));

    [Fact]
    public void Move_WithNoCards_IsNone() => Assert.Equal(-1, PackageLayout.Move(0, 0, 4, 2, CardMove.Down));

    [Theory]
    [InlineData(100)]
    [InlineData(260)]
    public void Cover_IsSquare(double width)
    {
        // 絵の枠は正方形。残りは文字の欄（48）と、その上のすき間（6）
        Assert.Equal(width + 48 + 6, PackageLayout.CardHeight(width), 6);
    }

    [Fact]
    public void Width_IsKeptInRange()
    {
        Assert.Equal(160, PackageLayout.NormalizeWidth(double.NaN));
        Assert.Equal(100, PackageLayout.NormalizeWidth(-5));
        Assert.Equal(260, PackageLayout.NormalizeWidth(9999));
        Assert.Equal(160, PackageLayout.StepWidth(150, 120));
        Assert.Equal(140, PackageLayout.StepWidth(150, -120));
        Assert.Equal(260, PackageLayout.StepWidth(260, 120));
    }
}
