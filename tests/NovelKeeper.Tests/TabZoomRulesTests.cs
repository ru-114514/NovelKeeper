using NovelKeeper.Services;

namespace NovelKeeper.Tests;

/// <summary>タブごとの表示倍率（Ctrl＋ホイール）の規則のテスト</summary>
public class TabZoomRulesTests
{
    [Theory]
    [InlineData(0.1, 0.6)]
    [InlineData(5, 2.0)]
    [InlineData(1.26, 1.3)]
    [InlineData(1.25, 1.3)]
    [InlineData(double.NaN, 1.0)]
    [InlineData(double.PositiveInfinity, 1.0)]
    [InlineData(double.NegativeInfinity, 1.0)]
    public void Normalize_ClampsRoundsAndRejectsNaN(double input, double expected)
    {
        Assert.Equal(expected, TabZoomRules.Normalize(input), 6);
    }

    [Theory]
    [InlineData(1.0, 120, 1.1)]
    [InlineData(1.0, -120, 0.9)]
    [InlineData(2.0, 120, 2.0)]
    [InlineData(0.6, -120, 0.6)]
    public void Step_MovesByTenPercent_WithinRange(double current, int delta, double expected)
    {
        Assert.Equal(expected, TabZoomRules.Step(current, delta), 6);
    }

    [Fact]
    public void Choices_From60To200_By10()
    {
        // 詳細設定の「アプリの表示倍率」の選択肢
        var c = TabZoomRules.Choices;
        Assert.Equal(15, c.Count);
        Assert.Equal(0.6, c[0], 6);
        Assert.Equal(2.0, c[^1], 6);
        Assert.Contains(1.0, c);
    }

    [Fact]
    public void Get_DefaultsToOne_AndNormalizesStoredValues()
    {
        Assert.Equal(1.0, TabZoomRules.Get(null, "SaleTab"));
        Assert.Equal(1.0, TabZoomRules.Get(new Dictionary<string, double>(), "SaleTab"));
        Assert.Equal(2.0, TabZoomRules.Get(new Dictionary<string, double> { ["SaleTab"] = 9.9 }, "SaleTab"));
        Assert.Equal(1.2, TabZoomRules.Get(new Dictionary<string, double> { ["SaleTab"] = 1.2 }, "SaleTab"));
    }

    [Fact]
    public void Set_StoresNormalized_AndRemovesEntryAtHundredPercent()
    {
        var map = new Dictionary<string, double>();
        TabZoomRules.Set(map, "SummaryTab", 1.26);
        Assert.Equal(1.3, map["SummaryTab"], 6);
        TabZoomRules.Set(map, "SummaryTab", 1.0);
        Assert.False(map.ContainsKey("SummaryTab"));
    }
}
