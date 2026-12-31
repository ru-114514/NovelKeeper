using NovelKeeper.Models;
using NovelKeeper.Services;

namespace NovelKeeper.Tests;

/// <summary>一覧の検索・絞り込み・件数</summary>
public class ListQueryTests
{
    private const string Past = "2020-01-01", Future = "2999-01-01";

    // ---------------- 検索 ----------------

    [Theory]
    [InlineData("スカアレット", null, "すかーれっと", true)]   // かな・カナと「ー」
    [InlineData("スカーレット", null, "スカアレット", true)]
    [InlineData("ＡＢＣ物語", null, "abc", true)]            // 全角・大文字
    [InlineData("星・空のメモリア", null, "星空", true)]      // 記号は無視
    [InlineData("作品", "Navel", "navel 作品", true)]        // ブランドも対象。空白で区切ると、すべて含むもの
    [InlineData("作品", "Navel", "作品　NAVEL", true)]       // 全角の空白
    [InlineData("作品", "Navel", "navel 別", false)]
    [InlineData("ﾊﾞﾙﾄﾞ", null, "バルド", true)]              // 半角カナ
    [InlineData("月☆虹", null, "☆", true)]                   // 記号だけの検索は、記号そのものを探す
    [InlineData("月虹", null, "☆", false)]
    [InlineData("100%の空", null, "%", true)]
    [InlineData("月虹", null, "%", false)]
    [InlineData("何でも", null, "", true)]
    [InlineData("何でも", null, " 　", true)]
    [InlineData("月", null, "月虹", false)]                  // 題名より長い検索
    public void Matches_IgnoresNotation(string title, string? brand, string search, bool expected)
        => Assert.Equal(expected, ListQuery.Matches(new Game { Title = title, Brand = brand }, search));

    [Fact]
    public void Matches_LongVowelAlone_DoesNotThrow()
    {
        Assert.True(ListQuery.Matches(new Game { Title = "スカーレット" }, "ー"));
        Assert.False(ListQuery.Matches(new Game { Title = "" }, "ー"));
    }

    [Fact]
    public void Matches_BrokenCharacter_DoesNotThrow() // 絵文字を入れている途中など、2つで1文字のものの片方だけ
        => Assert.False(ListQuery.Matches(new Game { Title = "作品" }, "\uD83D"));

    [Fact]
    public void Matches_BrandNull_DoesNotThrow()
        => Assert.False(ListQuery.Matches(new Game { Title = "作品", Brand = null }, "Navel"));

    [Fact]
    public void PlayMemoTip_ShowsTheMemo_AndCutsLongOnes()
    {
        Assert.Contains("批評空間には送りません", new Game().PlayMemoTip);
        Assert.Equal("続きから", new Game { PlayMemo = " 続きから\n" }.PlayMemoTip);
        Assert.Equal(301, new Game { PlayMemo = new string('あ', 1000) }.PlayMemoTip.Length);
    }

    // ---------------- 絞り込み ----------------

    private static List<Game> Samples() =>
    [
        new() { Id = 1, Title = "未プレイ", SellDay = Past, Status = GameStatus.Unplayed, EgsPossession = true },
        new() { Id = 2, Title = "プレイ中", SellDay = Past, Status = GameStatus.Playing, ExePath = @"C:\g\a.exe" },
        new() { Id = 3, Title = "プレイ済", SellDay = Past, Status = GameStatus.Played },
        new() { Id = 4, Title = "中断", SellDay = Past, Status = GameStatus.Dropped },
        new() { Id = 5, Title = "発売前", SellDay = Future, Status = GameStatus.Unplayed },
        new() { Id = 6, Title = "購入前", SellDay = Past, Status = GameStatus.Unplayed },
        new() { Id = 7, Title = "購入確認", SellDay = Past, Status = GameStatus.Unplayed, Review = new Review { PurchaseWill = "必ず購入" } },
    ];

    private static long[] Ids(IEnumerable<Game> games) => games.Select(g => g.Id).ToArray();

    [Theory]
    [InlineData(ListFilter.All, true, new long[] { 1, 2, 3, 4, 5, 6, 7 })]
    [InlineData(ListFilter.All, false, new long[] { 1, 2, 3, 4, 7 })]          // 購入前は省く。購入確認が必要な作品は出す
    [InlineData(ListFilter.Unplayed, true, new long[] { 1, 5, 6, 7 })]
    [InlineData(ListFilter.Unplayed, false, new long[] { 1, 7 })]
    [InlineData(ListFilter.Playing, true, new long[] { 2 })]
    [InlineData(ListFilter.Playing, false, new long[] { 2 })]
    [InlineData(ListFilter.Played, true, new long[] { 3 })]
    [InlineData(ListFilter.Played, false, new long[] { 3 })]
    [InlineData(ListFilter.Dropped, true, new long[] { 4 })]
    [InlineData(ListFilter.Dropped, false, new long[] { 4 })]
    [InlineData(ListFilter.LaunchUnset, true, new long[] { 1, 3, 4, 5, 6, 7 })]
    [InlineData(ListFilter.LaunchUnset, false, new long[] { 1, 3, 4, 7 })]
    [InlineData(ListFilter.Unreleased, true, new long[] { 5 })]
    [InlineData(ListFilter.Unreleased, false, new long[] { 5 })]               // 設定に関係なく出す
    [InlineData(ListFilter.Released, true, new long[] { 1, 2, 3, 4, 6, 7 })]
    [InlineData(ListFilter.Released, false, new long[] { 1, 2, 3, 4, 7 })]
    [InlineData(ListFilter.BeforePurchase, true, new long[] { 5, 6, 7 })]
    [InlineData(ListFilter.BeforePurchase, false, new long[] { 5, 6, 7 })]     // 設定に関係なく出す
    [InlineData(ListFilter.PurchaseCheck, true, new long[] { 7 })]
    [InlineData(ListFilter.PurchaseCheck, false, new long[] { 7 })]
    public void Apply_SameAsBefore(ListFilter filter, bool showBeforePurchase, long[] expected)
    {
        var every = Samples();
        Assert.Equal(expected, Ids(ListQuery.Apply(every, filter, "", showBeforePurchase)));
        Assert.Equal(expected.Length, ListQuery.Count(every, filter, showBeforePurchase));
    }

    [Fact]
    public void Apply_CombinesSearchAndFilter()
        => Assert.Equal([3], Ids(ListQuery.Apply(Samples(), ListFilter.Played, "ぷれい", true)));

    [Fact]
    public void Apply_KeepsEditingGame()
    {
        var every = Samples();
        Assert.Equal([2, 3], Ids(ListQuery.Apply(every, ListFilter.Playing, "", true, keepId: 3)));       // 絞り込みに合わなくても残す
        Assert.Equal([2], Ids(ListQuery.Apply(every, ListFilter.Playing, "", true, keepId: 2)));          // 重複しない
        Assert.Equal([3], Ids(ListQuery.Apply(every, ListFilter.All, "どれにも合わない", true, keepId: 3))); // 検索に合わなくても残す
        Assert.Equal([2], Ids(ListQuery.Apply(every, ListFilter.Playing, "", true, keepId: 99)));         // 削除された作品
    }

    // ---------------- 要対応 ----------------

    [Fact]
    public void NeedsAction_ContainsEachReason_AndExcludesUnsetLaunchOfOthers()
    {
        List<Game> every =
        [
            .. Samples(),
            new() { Id = 10, Title = "起動設定なし", SellDay = Past, Status = GameStatus.Playing },
            new() { Id = 11, Title = "未反映", SellDay = Past, Status = GameStatus.Played, PendingReview = ["memo"] },
        ];
        // 起動設定のない未プレイ・プレイ済・中断（1・3・4）は入らない
        Assert.Equal([7, 10, 11], Ids(ListQuery.Apply(every, ListFilter.NeedsAction, "", showBeforePurchase: false)));
        Assert.Equal(3, ListQuery.Count(every, ListFilter.NeedsAction, showBeforePurchase: false));
    }

    [Fact]
    public void ActionReason_JoinsReasons()
    {
        var g = new Game { Status = GameStatus.Playing, PendingReview = ["memo"] };
        Assert.Equal("起動設定なし・未反映", g.ActionReason);
        g.ExePath = @"C:\g\a.exe";
        Assert.Equal("未反映", g.ActionReason);
        g.PendingReview.Clear();
        Assert.Equal("", g.ActionReason);
    }

    [Fact]
    public void ActionReason_PurchaseCheck()
        => Assert.Equal("購入確認", Samples().Single(g => g.Id == 7).ActionReason);

    [Fact]
    public void ActionReasonText_PutsRescoreLast()
        => Assert.Equal("起動設定なし・購入確認・未反映・採点し直し", Game.JoinReasons(true, true, true, true));

    // ---------------- 一覧の表示 ----------------

    [Fact]
    public void LaunchStateText_IsSetUnsetOrError()
    {
        var g = new Game();
        Assert.Equal("未設定", g.LaunchStateText);
        g.ExePath = @"D:\g\a.exe";
        Assert.Equal("設定済", g.LaunchStateText);
        g.Targets.AddRange([new LaunchTarget { Path = @"D:\g\a.exe", Label = "本編" }, new LaunchTarget { Path = @"D:\g\b.exe", Label = "続編" }]);
        Assert.Equal("設定済", g.LaunchStateText); // 起動ファイルがいくつあっても同じ言葉
        g.LaunchErrorPath = @"D:\g\a.exe";
        Assert.Equal("起動エラー", g.LaunchStateText);
        Assert.True(g.IsLaunchFailed && !g.IsLaunchReady);
        g.ExePath = @"D:\g\b.exe"; // 起動するものを選び直したら、赤は消える
        Assert.Equal("設定済", g.LaunchStateText);
        g.ExePath = null;
        Assert.Equal("未設定", g.LaunchStateText);
        Assert.False(g.IsLaunchFailed || g.IsLaunchReady);
    }

    [Fact]
    public void LaunchError_ExcludesAlreadyRunning()
    {
        // すでに起動中と断っただけなら、起動の設定に問題はない
        Assert.False(PlayTimeTracker.IsLaunchError(new AlreadyRunningException()));
        Assert.True(PlayTimeTracker.IsLaunchError(new InvalidOperationException("実行ファイルが見つかりません。")));
        Assert.True(PlayTimeTracker.IsLaunchError(new System.ComponentModel.Win32Exception(5)));
    }

    [Fact]
    public void LaunchTip_TellsFileNameAndPermission()
    {
        var g = new Game { ExePath = @"C:\g\a.exe" };
        Assert.StartsWith("a.exe\n通常の権限で起動します。", g.LaunchTip); // 一覧には「▶」しか出ないので、ここで名前が分かるようにする
        g.RunAsAdmin = true;
        Assert.StartsWith("a.exe\n管理者権限で起動します。", g.LaunchTip);
        g.ExePath = null;
        Assert.StartsWith("自動検出で", g.LaunchTip);
    }

    [Fact]
    public void Label_EveryFilterHasName()
    {
        var labels = Enum.GetValues<ListFilter>().Select(ListQuery.Label).ToList();
        Assert.DoesNotContain("", labels);
        Assert.Equal(labels.Count, labels.Distinct().Count());
        Assert.Equal("起動設定が未設定", ListQuery.Label(ListFilter.LaunchUnset));
    }
}
