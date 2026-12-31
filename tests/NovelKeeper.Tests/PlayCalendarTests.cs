using NovelKeeper.Services;
using Xunit;

namespace NovelKeeper.Tests;

/// <summary>遊んだ日のカレンダーの範囲と、色の濃さ</summary>
public class PlayCalendarTests
{
    private static readonly Dictionary<DateTime, double> None = new();

    [Fact]
    public void WithinTwelveMonths_ShowsEveryMonth()
    {
        var c = PlayCalendar.Of(new(2026, 1, 15), new(2026, 12, 31), None);
        Assert.False(c.Cut);
        Assert.Equal(12, c.Months().Count());
        Assert.Equal(new DateTime(2026, 1, 1), c.FirstMonth);
        Assert.Equal(new DateTime(2026, 1, 15), c.From); // 月の途中から始まる期間は、その日から色を付ける
        Assert.False(c.Contains(new(2026, 1, 14)));
        Assert.True(c.Contains(new(2026, 12, 31)));
    }

    [Fact]
    public void LongerThanTwelveMonths_ShowsOnlyTheLatestTwelve()
    {
        var daily = new Dictionary<DateTime, double> { [new(2025, 12, 31)] = 9000, [new(2026, 3, 1)] = 1200 };
        var c = PlayCalendar.Of(new(2025, 12, 31), new(2026, 12, 1), daily);
        Assert.False(PlayCalendar.Of(new(2026, 1, 1), new(2026, 12, 31), None).Cut);
        Assert.True(c.Cut);
        Assert.Equal(12, c.Months().Count());
        Assert.Equal(new DateTime(2026, 1, 1), c.From);
        Assert.Equal(1200, c.Max); // 省いた月の記録は、濃さの基準に入れない
        Assert.Contains("直近12か月", c.Caption);
    }

    [Theory]
    [InlineData(0, 100, 0)]
    [InlineData(0.9, 0.9, 0)]
    [InlineData(25, 100, 1)]
    [InlineData(26, 100, 2)]
    [InlineData(75, 100, 3)]
    [InlineData(100, 100, 4)]
    [InlineData(0, 0, 0)]
    public void Level(double seconds, double max, int expected) => Assert.Equal(expected, PlayCalendar.Level(seconds, max));
}
