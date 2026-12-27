using NovelKeeper.Services;

namespace NovelKeeper.Tests;

/// <summary>詳細欄の、保存していない入力の扱い</summary>
public class DetailEditRulesTests
{
    [Theory]
    [InlineData(DetailTrigger.SelectOther, DetailAction.Ask)]
    [InlineData(DetailTrigger.ExitApp, DetailAction.Ask)]
    [InlineData(DetailTrigger.RestoreBackup, DetailAction.Ask)]
    [InlineData(DetailTrigger.Reload, DetailAction.KeepEdits)]
    [InlineData(DetailTrigger.FilterChanged, DetailAction.KeepEdits)]
    [InlineData(DetailTrigger.HideToTray, DetailAction.KeepEdits)]
    [InlineData(DetailTrigger.SessionEnding, DetailAction.Proceed)] // Windows の終了は止めない
    public void Decide_WhenDirty(DetailTrigger trigger, DetailAction expected)
    {
        Assert.Equal(expected, DetailEditRules.Decide(trigger, dirty: true));
        Assert.Equal(DetailAction.Proceed, DetailEditRules.Decide(trigger, dirty: false));
        Assert.Equal(DetailAction.Proceed, DetailEditRules.Decide(trigger, dirty: true, gameExists: false)); // 作品が削除された
    }

    [Fact]
    public void Reload_KeepsTouched_AndTakesNewValuesForTheRest()
    {
        // 感想を書きかけたままゲームを起動し、状態が 未プレイ → プレイ中 に変わった
        var shown = new Dictionary<string, string> { ["progress"] = "未プレイ", ["memo"] = "" };
        var now = new Dictionary<string, string> { ["progress"] = "未プレイ", ["memo"] = "書きかけ" };
        var touched = DetailEditRules.Touched(shown, now);
        Assert.Equal(["memo"], touched);

        var refreshed = new Dictionary<string, string> { ["progress"] = "プレイ中", ["memo"] = "書きかけ" };
        var next = DetailEditRules.Rebase(shown, refreshed, touched);
        Assert.Equal("プレイ中", next["progress"]);
        Assert.Equal("", next["memo"]);
        Assert.Equal(["memo"], DetailEditRules.Touched(next, refreshed)); // 感想は、まだ未保存のまま
    }

    [Fact]
    public void Touched_IsEmpty_WhenEditsAreUndone()
    {
        var shown = new Dictionary<string, string> { ["score"] = "80", ["memo"] = "感想" };
        Assert.Empty(DetailEditRules.Touched(shown, new Dictionary<string, string>(shown)));
    }

    [Fact]
    public void Touched_TreatsMissingKeyAsChanged()
    {
        var one = new Dictionary<string, string> { ["memo"] = "" };
        var none = new Dictionary<string, string>();
        Assert.Equal(["memo"], DetailEditRules.Touched(one, none));
        Assert.Equal(["memo"], DetailEditRules.Touched(none, one));
    }
}
