using NovelKeeper.Services;
using Xunit;

namespace NovelKeeper.Tests;

public class WindowPlacementTests
{
    // 画面全体（モニター2枚分など）：左上 (0,0)、幅 1920・高さ 1080
    private static readonly ScreenArea Screen = new(0, 0, 1920, 1080);

    [Theory]
    [InlineData(100.0, 100.0, true)]
    [InlineData(-40.0, 0.0, true)]      // 少しはみ出すのはよい
    [InlineData(-60.0, 0.0, false)]     // 左の外
    [InlineData(1830.0, 500.0, false)]  // 右端に 100 より近い（つかむ所が見えない）
    [InlineData(500.0, 990.0, false)]   // 下の外
    [InlineData(null, 100.0, false)]    // 覚えていない
    [InlineData(double.NaN, 100.0, false)]
    public void IsOnScreen_ByTopLeft(double? left, double? top, bool expected)
    {
        Assert.Equal(expected, WindowPlacement.IsOnScreen(left, top, Screen));
    }

    [Fact]
    public void FitSize_KeepsSavedSize_WithinScreen()
    {
        Assert.Equal((1070.0, 805.0), WindowPlacement.FitSize(1070, 805, Screen, 800, 500));
    }

    [Fact]
    public void FitSize_ClampsToScreenAndMinimum()
    {
        // 画面より大きい（モニターを外した）→ 画面の大きさまで。小さすぎる → 最小まで
        Assert.Equal((1920.0, 1080.0), WindowPlacement.FitSize(3000, 2000, Screen, 800, 500));
        Assert.Equal((800.0, 500.0), WindowPlacement.FitSize(100, 50, Screen, 800, 500));
    }

    [Fact]
    public void FitSize_NotSavedOrBroken_IsNull()
    {
        Assert.Null(WindowPlacement.FitSize(null, 805, Screen, 800, 500));
        Assert.Null(WindowPlacement.FitSize(double.NaN, 805, Screen, 800, 500));
        Assert.Null(WindowPlacement.FitSize(1070, double.PositiveInfinity, Screen, 800, 500));
    }
}
