using NovelKeeper.Models;
using NovelKeeper.Services;

namespace NovelKeeper.Tests;

/// <summary>プレイ時間を測る・測らないの決まり</summary>
public class MeasureTests
{
    private sealed class Store : ISessionStore
    {
        public List<string> Calls { get; } = new();
        public long AddSession(long gameId, DateTime start, DateTime end, long seconds) { Calls.Add("add"); return 1; }
        public void UpdateSession(long sessionId, DateTime end, long seconds) => Calls.Add($"update:{seconds}");
        public void DeleteSession(long sessionId) => Calls.Add("delete");
        public void SetPlayingIfUnplayed(long gameId) => Calls.Add("playing");
    }

    private static readonly DateTime T0 = new(2026, 12, 31, 20, 0, 0);

    private static SessionUpdate Tick(SessionBook book, int seconds, Game? running) =>
        book.Update(T0.AddSeconds(seconds), 10,
            running == null ? new() : new Dictionary<long, (Game, HashSet<int>)> { [running.Id] = (running, [1]) }, false, false, 0);

    [Fact]
    public void Unmeasured_IsRunningButLeavesNoRecord()
    {
        var (store, game) = (new Store(), new Game { Id = 1, Measure = false });
        var book = new SessionBook(store);
        Assert.Empty(Tick(book, 0, game).Started);
        Assert.Empty(Tick(book, 10, game).Active);
        Assert.True(book.IsRunning(1)); // 二重起動を防ぐのに使う
        Tick(book, 20, null);
        var end = Tick(book, 30, null);
        Assert.Empty(end.Ended);
        Assert.Equal([1L], end.EndedUnrecorded); // セーブの控えに使う
        Assert.Empty(store.Calls);
    }

    [Fact]
    public void TurningOnAndOffWhileRunning_RecordsOnlyThatPart()
    {
        var store = new Store();
        var book = new SessionBook(store);
        Tick(book, 0, new Game { Id = 1, Measure = false });
        Tick(book, 10, new Game { Id = 1 });
        Tick(book, 20, new Game { Id = 1 });
        Tick(book, 30, new Game { Id = 1, Status = GameStatus.Played }); // クリアした
        Tick(book, 40, new Game { Id = 1, Status = GameStatus.Played });
        Assert.Equal(["add", "playing", "update:10"], store.Calls);
        Assert.True(book.IsRunning(1));
    }

    [Fact]
    public void MarksUseful_OnlyWhenUnplayedIsTurnedOff()
    {
        Assert.True(MeasureRules.MarksUseful(GameStatus.Unplayed, on: false));
        Assert.False(MeasureRules.MarksUseful(GameStatus.Unplayed, on: true));
        Assert.False(MeasureRules.MarksUseful(GameStatus.Playing, on: false));
    }

    [Theory]
    [InlineData(GameStatus.Playing, GameStatus.Played, null, false, null)]   // クリア → オフ
    [InlineData(GameStatus.Playing, GameStatus.Played, null, true, true)]    // ☑のあとオンにして保存 → オンのまま
    [InlineData(GameStatus.Played, GameStatus.Playing, true, true, null)]    // 戻す → オン
    [InlineData(GameStatus.Unplayed, GameStatus.Playing, false, false, null)]
    [InlineData(GameStatus.Played, GameStatus.Played, true, true, true)]     // 感想だけ保存
    [InlineData(GameStatus.Playing, GameStatus.Dropped, false, false, false)]
    public void AfterStatusChange(GameStatus before, GameStatus after, bool? current, bool shown, bool? expected) =>
        Assert.Equal(expected, MeasureRules.AfterStatusChange(before, after, current, shown));

    [Fact]
    public void UnmeasuredUnplayed_StillCountsAsUnplayedAndBacklog()
    {
        Game[] games = [new() { Id = 1, ExePath = "a", Measure = false, IsUseful = true }, new() { Id = 2, ExePath = "b" }];
        Assert.Equal([1L, 2L], ListQuery.Apply(games, ListFilter.Unplayed, "", true).Select(g => g.Id).Order());
        Assert.Equal([1L], ListQuery.Apply(games, ListFilter.All, "", true, usefulOnly: true).Select(g => g.Id));
        Assert.Equal(2, SummaryExtras.BacklogCount(games));
    }
}
