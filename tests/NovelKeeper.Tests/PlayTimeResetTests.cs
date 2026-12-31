using NovelKeeper.Data;
using NovelKeeper.Models;
using NovelKeeper.Services;
using Microsoft.Data.Sqlite;

namespace NovelKeeper.Tests;

/// <summary>プレイ時間のリセット：消す記録の選び方と、消す処理</summary>
public sealed class PlayTimeResetTests : IDisposable
{
    private static readonly DateTime Clear = new(2026, 12, 10);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "NovelKeeperTests_" + Guid.NewGuid().ToString("N"));

    static PlayTimeResetTests() => SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
    public PlayTimeResetTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { /* 一時ファイルなので残っても害はない */ }
    }

    private static SessionEntry Entry(long id, DateTime start, long seconds, bool manual = false) => new(id, start, start.AddSeconds(seconds), seconds, manual);

    [Fact]
    public void AfterClear_KeepsTheClearDay_AndSessionsThatStartedOnIt()
    {
        SessionEntry[] entries =
        [
            Entry(1, Clear.AddDays(-3), 100),
            Entry(2, Clear.AddHours(23.5), 7200),            // クリア日の夜に始めて、翌日まで遊んだ
            Entry(3, Clear.AddDays(1), 30),                  // 翌日の0時ちょうど
            Entry(4, Clear.AddDays(5), 40, manual: true),    // 手動の記録も対象
        ];
        var plan = PlayTimeReset.Plan(entries, ResetRange.AfterClear, Clear.AddHours(12)); // 時刻が付いていても、日付で比べる
        Assert.Equal([3L, 4L], plan.Ids);
        Assert.Equal(70, plan.Seconds);
        Assert.Equal(7300, plan.KeptSeconds);
        Assert.Equal([1L, 2L, 3L, 4L], PlayTimeReset.Plan(entries, ResetRange.All, null).Ids);
    }

    [Fact]
    public void NothingIsSelected_WithoutClearDateOrEntries()
    {
        Assert.Empty(PlayTimeReset.Plan([Entry(1, Clear, 10)], ResetRange.AfterClear, null).Ids);
        Assert.Empty(PlayTimeReset.Plan([], ResetRange.All, null).Ids);
    }

    [Fact]
    public void AfterClear_IsOnlyForPlayedWithClearDate()
    {
        Assert.Null(PlayTimeReset.AfterClearBlocked(new Game { Status = GameStatus.Played, ClearDate = Clear }));
        Assert.NotNull(PlayTimeReset.AfterClearBlocked(new Game { Status = GameStatus.Played }));
        Assert.NotNull(PlayTimeReset.AfterClearBlocked(new Game { Status = GameStatus.Playing, ClearDate = Clear }));
    }

    [Theory]
    [InlineData(GameStatus.Playing, ResetRange.All, true)]
    [InlineData(GameStatus.Playing, ResetRange.AfterClear, false)]
    [InlineData(GameStatus.Played, ResetRange.All, false)]
    [InlineData(GameStatus.Dropped, ResetRange.All, false)]
    public void OnlyPlayingCanGoBackToUnplayed(GameStatus status, ResetRange range, bool expected) =>
        Assert.Equal(expected, PlayTimeReset.CanSetUnplayed(status, range));

    [Fact]
    public void WithoutSnapshot_NothingIsErased()
    {
        var erased = false;
        Assert.False(PlayTimeReset.Run(() => null, () => erased = true));
        Assert.False(erased);
        Assert.True(PlayTimeReset.Run(() => "backup.db", () => erased = true));
        Assert.True(erased);
    }

    private (Database Db, Game A, Game B, long A1, long A2, long B1) Seed()
    {
        var db = new Database(Path.Combine(_dir, "games.db"));
        Game a = new() { Title = "A", Status = GameStatus.Playing }, b = new() { Title = "B", Status = GameStatus.Playing };
        db.Insert(a);
        db.Insert(b);
        return (db, a, b, db.AddSession(a.Id, Clear, Clear.AddMinutes(1), 60), db.AddSession(a.Id, Clear.AddDays(1), Clear.AddDays(1).AddMinutes(1), 60),
            db.AddSession(b.Id, Clear, Clear.AddMinutes(2), 120));
    }

    [Fact]
    public void Reset_ErasesOnlyTheGivenSessionsOfThatGame()
    {
        var (db, a, b, a1, a2, b1) = Seed();
        db.ResetSessions(a.Id, [a1, b1], setUnplayed: false); // 別の作品の記録の番号が混ざっても、消さない
        Assert.Equal(a2, Assert.Single(db.GetGameSessions(a.Id)).Id);
        Assert.Single(db.GetGameSessions(b.Id));
        Assert.Equal(GameStatus.Playing, db.Get(a.Id)!.Status);
    }

    [Fact]
    public void Reset_CanSetUnplayed_ButNeverChangesPlayed()
    {
        var (db, a, b, a1, a2, b1) = Seed();
        db.ResetSessions(a.Id, [a1, a2], setUnplayed: true);
        Assert.Equal(GameStatus.Unplayed, db.Get(a.Id)!.Status);
        Assert.Equal(0, db.Get(a.Id)!.TotalSeconds);
        b.Status = GameStatus.Played;
        db.Update(b);
        db.ResetSessions(b.Id, [b1], setUnplayed: true);
        Assert.Equal(GameStatus.Played, db.Get(b.Id)!.Status);
    }

    [Fact]
    public void Reset_ErasesNothing_WhenItFailsHalfway()
    {
        var (db, a, _, a1, a2, _) = Seed();
        using (var c = new SqliteConnection($"Data Source={Path.Combine(_dir, "games.db")}"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"CREATE TRIGGER stop BEFORE DELETE ON sessions WHEN old.id = {a2} BEGIN SELECT RAISE(ABORT, 'test'); END";
            cmd.ExecuteNonQuery();
        }
        Assert.ThrowsAny<SqliteException>(() => db.ResetSessions(a.Id, [a1, a2], setUnplayed: true));
        Assert.Equal(2, db.GetGameSessions(a.Id).Count);
        Assert.Equal(GameStatus.Playing, db.Get(a.Id)!.Status);
    }
}
