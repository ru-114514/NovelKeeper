using NovelKeeper.Services;

namespace NovelKeeper.Tests;

/// <summary>レポートの欄を、同じ置き場所の中で並べる順番（PanelOrder）のテスト</summary>
public class PanelOrderTests
{
    private static readonly string[] Keys = { "chart", "calendar", "games", "heat" };

    [Fact]
    public void Ordered_UsesOrder_ThenOriginalPosition()
    {
        // 古い設定（順番がすべて 0）は、今までどおりの並び
        Assert.Equal(Keys, PanelOrder.Ordered(Keys, _ => 0));

        var order = new Dictionary<string, int> { ["chart"] = 2, ["calendar"] = 0, ["games"] = 1, ["heat"] = 1 };
        Assert.Equal(new[] { "calendar", "games", "heat", "chart" }, PanelOrder.Ordered(Keys, k => order[k]));
    }

    [Fact]
    public void MoveBefore_PutsKeyBeforeTarget_OrAtEnd()
    {
        Assert.Equal(new[] { "games", "chart", "calendar", "heat" }, PanelOrder.MoveBefore(Keys, "games", "chart"));
        Assert.Equal(new[] { "calendar", "games", "heat", "chart" }, PanelOrder.MoveBefore(Keys, "chart", null));
        // ほかの置き場所から来た欄（まだ一覧にない）も入れられる
        Assert.Equal(new[] { "chart", "goal", "calendar" }, PanelOrder.MoveBefore(new[] { "chart", "calendar" }, "goal", "calendar"));
        // 自分の前に置く＝動かない
        Assert.Equal(Keys, PanelOrder.MoveBefore(Keys, "games", "games"));
    }

    [Theory]
    [InlineData("games", -1, "calendar")]          // 1つ前へ：前の欄の前に
    [InlineData("calendar", 1, "heat")]            // 1つ後ろへ：次の次の欄の前に
    [InlineData("games", 1, null)]                 // 最後から2番目を後ろへ：最後に
    [InlineData("heat", int.MinValue, "chart")]    // 先頭へ
    [InlineData("chart", int.MaxValue, null)]      // 最後へ
    public void StepTarget_ReturnsKeyToPutBefore(string key, int step, string? expected)
    {
        Assert.Equal(expected, PanelOrder.StepTarget(Keys, key, step));
    }

    [Theory]
    [InlineData("chart", -1)]
    [InlineData("heat", 1)]
    public void CanStep_FalseAtTheEnds(string key, int step)
    {
        Assert.False(PanelOrder.CanStep(Keys, key, step));
        Assert.True(PanelOrder.CanStep(Keys, key, -step));
    }

    [Fact]
    public void DropTarget_IsFirstPanelWhoseCenterIsPastTheCursor()
    {
        var panels = new[] { ("chart", 50.0), ("calendar", 150.0), ("games", 250.0) };
        Assert.Equal("chart", PanelOrder.DropTarget(panels, 10));
        Assert.Equal("calendar", PanelOrder.DropTarget(panels, 120));
        Assert.Null(PanelOrder.DropTarget(panels, 300));
        Assert.Null(PanelOrder.DropTarget(Array.Empty<(string, double)>(), 10)); // 空の置き場所：最後に
    }
}
