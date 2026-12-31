using NovelKeeper.Data;
using NovelKeeper.Models;
using NovelKeeper.Services;
using Microsoft.Data.Sqlite;

namespace NovelKeeper.Tests;

/// <summary>DB と自動バックアップのテスト（アプリ本体と同じ winsqlite3 を使う）</summary>
public sealed class DatabaseTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "NovelKeeperTests_" + Guid.NewGuid().ToString("N"));

    static DatabaseTests() => SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());

    public DatabaseTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { /* 一時ファイルなので残っても害はない */ }
    }

    private Database NewDb(out string path)
    {
        path = Path.Combine(_dir, "games.db");
        return new Database(path);
    }

    [Fact]
    public void Get_ReturnsOnlyTheRequestedGame()
    {
        var db = NewDb(out _);
        var a = new Game { Title = "A", EgsId = 1 };
        var b = new Game { Title = "B", EgsId = 2 };
        db.Insert(a);
        db.Insert(b);

        Assert.Equal("B", db.Get(b.Id)?.Title);
        Assert.Null(db.Get(9999));
        Assert.Equal(2, db.GetAll().Count);
    }

    [Fact]
    public void LaunchError_IsKept_AndNotTouchedByUpdate()
    {
        var db = NewDb(out var path);
        var g = new Game { Title = "A", ExePath = @"D:\g\a.exe" };
        db.Insert(g);
        db.SetLaunchError(g.Id, g.ExePath);
        db.Update(g); // ほかの項目を保存しても、起動エラーの記録は変わらない
        Assert.True(new Database(path).Get(g.Id)!.IsLaunchFailed);
        db.SetLaunchError(g.Id, null);
        Assert.False(db.Get(g.Id)!.IsLaunchFailed);
    }

    [Fact]
    public void DatabaseOfVersion1_GetsTheLaunchErrorColumn()
    {
        var db = NewDb(out var path);
        db.Insert(new Game { Title = "A", ExePath = @"D:\g\a.exe" });
        Scalar(path, "ALTER TABLE games DROP COLUMN launch_error; PRAGMA user_version = 1; SELECT 1");
        var g = new Database(path).GetAll().Single();
        Assert.False(g.IsLaunchFailed);
        new Database(path).SetLaunchError(g.Id, g.ExePath);
        Assert.True(new Database(path).Get(g.Id)!.IsLaunchFailed);
    }

    [Fact]
    public void PlayMemo_IsKept_WhenOtherItemsAreSavedOrSynced()
    {
        var db = NewDb(out var path);
        var g = new Game { Title = "A", EgsId = 1 };
        db.Insert(g);
        db.SetPlayMemo(g.Id, "2周目の途中\nhttps://example.com/");
        // 古い内容を持ったままの保存・同期で、メモが消えない
        db.Update(g);
        db.UpdateFromSync(g);
        var saved = new Database(path).Get(g.Id)!;
        Assert.Equal("2周目の途中\nhttps://example.com/", saved.PlayMemo);
        Assert.True(saved.HasPlayMemo);
        Assert.Equal("", saved.Review.Memo); // 批評空間に送る長文感想とは別のもの
        Assert.Empty(saved.PendingReview);

        db.SetPlayMemo(g.Id, " \r\n ");
        Assert.False(db.Get(g.Id)!.HasPlayMemo); // 空白だけなら、メモなしに戻す
    }

    [Fact]
    public void DatabaseOfVersion2_GetsThePlayMemoColumn()
    {
        var db = NewDb(out var path);
        db.Insert(new Game { Title = "A" });
        Scalar(path, "ALTER TABLE games DROP COLUMN play_memo; PRAGMA user_version = 2; SELECT 1");
        var g = new Database(path).GetAll().Single();
        Assert.False(g.HasPlayMemo);
        new Database(path).SetPlayMemo(g.Id, "メモ");
        Assert.Equal("メモ", new Database(path).Get(g.Id)!.PlayMemo);
    }

    [Fact]
    public void MarksAndMeasure_AreKept_WhenOtherItemsAreSavedOrSynced()
    {
        var db = NewDb(out var path);
        var g = new Game { Title = "A", EgsId = 1 };
        db.Insert(g);
        db.SetMarks(g.Id, useful: true, favorite: true);
        db.SetMeasure(g.Id, false);

        g.MyScore = 80; // 印と測定を変える前に読んだ、古い内容のまま保存する
        db.Update(g);
        db.UpdateFromSync([g]);
        db.UpdateSyncState(g);
        db.SaveImport([g], []);

        var saved = new Database(path).Get(g.Id)!;
        Assert.Equal((80, true, true, (bool?)false), (saved.MyScore, saved.IsUseful, saved.IsFavorite, saved.Measure));
        db.SetMeasure(g.Id, null);
        Assert.Null(db.Get(g.Id)!.Measure);
    }

    [Fact]
    public void DatabaseOfVersion4_GetsTheMarksAndMeasureColumns()
    {
        var db = NewDb(out var path);
        var a = new Game { Title = "A", Status = GameStatus.Played, MyScore = 70 };
        db.Insert(a);
        db.AddSession(a.Id, new DateTime(2026, 1, 1), new DateTime(2026, 1, 1, 1, 0, 0), 3600);
        Scalar(path, "ALTER TABLE games DROP COLUMN is_useful; ALTER TABLE games DROP COLUMN is_favorite; ALTER TABLE games DROP COLUMN measure; PRAGMA user_version = 4; SELECT 1");

        var g = new Database(path).GetAll().Single();
        Assert.Equal(("A", 70, 3600L), (g.Title, g.MyScore, g.TotalSeconds)); // 元の内容と記録は残る
        Assert.Equal((false, false, (bool?)null, false), (g.IsUseful, g.IsFavorite, g.Measure, g.IsMeasured)); // プレイ済は測らない
    }

    private static long Scalar(string path, string sql)
    {
        using var c = new SqliteConnection($"Data Source={path}");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    [Fact]
    public void OldDatabase_IsUpgradedOnce_AndGetsTheSchemaVersion()
    {
        // 版を入れる前の古い形の DB（後から足した列も、起動するものの表もない）
        var path = Path.Combine(_dir, "games.db");
        using (var c = new SqliteConnection($"Data Source={path}"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE games (id INTEGER PRIMARY KEY AUTOINCREMENT, egs_id INTEGER UNIQUE, title TEXT NOT NULL, brand TEXT, sellday TEXT, median INTEGER,
                                    exe_path TEXT, monitor_process TEXT, status INTEGER NOT NULL DEFAULT 0, clear_date TEXT,
                                    egs_played INTEGER NOT NULL DEFAULT 0, egs_clear_date TEXT, egs_synced_at TEXT);
                CREATE TABLE sessions (id INTEGER PRIMARY KEY AUTOINCREMENT, game_id INTEGER NOT NULL, started_at TEXT NOT NULL, ended_at TEXT NOT NULL, seconds INTEGER NOT NULL);
                INSERT INTO games (title, exe_path) VALUES ('A', 'C:\a.exe');
                """;
            cmd.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();

        var db = new Database(path);
        var g = Assert.Single(db.GetAll());
        Assert.Equal(@"C:\a.exe", Assert.Single(g.Targets).Path); // 以前の「実行ファイル1つ」の設定が、起動するものに移る
        Assert.Equal(5, Scalar(path, "PRAGMA user_version"));

        // 移したあとは、開き直しても作り変えない（外した起動先が、また足されることはない）
        db.DeleteTarget(g.Targets[0].Id);
        _ = new Database(path);
        Assert.Equal(0, Scalar(path, "SELECT COUNT(*) FROM launch_targets"));
    }

    [Fact]
    public void SaveImport_UpdatesExistingAndAddsNewGames_WithSyncStateAndLaunchTarget()
    {
        var db = NewDb(out _);
        var old = new Game { Title = "既存", EgsId = 1 };
        db.Insert(old);
        old.MyScore = 80;
        old.EgsPlayed = true;
        var added = new Game { Title = "追加", EgsId = 2, EgsPlayed = true, ExePath = @"C:\Games\a.exe" };

        db.SaveImport([old], [added]);

        var all = db.GetAll().ToDictionary(g => g.EgsId!.Value);
        Assert.Equal(80, all[1].MyScore);
        Assert.True(all[1].EgsPlayed);
        Assert.True(all[2].EgsPlayed); // 批評空間側の状態（egs_*）も書き込む
        Assert.Equal(@"C:\Games\a.exe", Assert.Single(all[2].Targets).Path); // 起動するものも同じトランザクションで追加する
    }

    [Fact]
    public void UpdateFromSync_Batch_WritesNothingIfOneGameFails()
    {
        var db = NewDb(out _);
        var a = new Game { Title = "A", EgsId = 1 };
        var b = new Game { Title = "B", EgsId = 2 };
        db.Insert(a);
        db.Insert(b);
        a.MyScore = 70;
        b.MyScore = 60;
        b.PendingReview = null!; // 書き込みの途中（B の得点を書いたあと）で失敗させる

        Assert.ThrowsAny<Exception>(() => db.UpdateFromSync([a, b]));

        Assert.All(db.GetAll(), g => Assert.Null(g.MyScore)); // 途中まで書き込まれた状態は残らない
    }

    [Fact]
    public void Delete_RemovesTheGameWithItsSessionsAndTargets()
    {
        var db = NewDb(out var path);
        var g = new Game { Title = "A", ExePath = @"C:\a.exe" };
        db.Insert(g);
        db.Update(g);
        db.AddSession(g.Id, DateTime.Now, DateTime.Now, 60);

        db.Delete(g.Id);

        Assert.Empty(db.GetAll());
        using var c = new SqliteConnection($"Data Source={path}");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT (SELECT COUNT(*) FROM sessions) + (SELECT COUNT(*) FROM launch_targets)";
        Assert.Equal(0L, cmd.ExecuteScalar());
    }

    [Fact]
    public void RegisteredDate_IsSavedOnInsert_AndKeptWhenEgsHasNoRecord()
    {
        var db = NewDb(out _);
        var g = new Game { Title = "A", EgsId = 1, EgsRegistered = new DateTime(2026, 10, 25) };
        db.Insert(g);
        var read = db.Get(g.Id)!;
        Assert.Equal(new DateTime(2026, 10, 25), read.EgsRegistered);

        SyncEngine.ApplyEgsState(read, null); // 批評空間に記録がない → 追加した日を残す
        Assert.Equal(new DateTime(2026, 10, 25), read.EgsRegistered);
        SyncEngine.ApplyEgsState(read, new EgsUserRecord(1, false, null, false, null, true, new DateTime(2024, 3, 1))); // あれば、そちらに合わせる
        Assert.Equal(new DateTime(2024, 3, 1), read.EgsRegistered);
    }

    [Fact]
    public void SessionsAreSummedIntoTotalSeconds()
    {
        var db = NewDb(out _);
        var g = new Game { Title = "A" };
        db.Insert(g);
        db.AddSession(g.Id, DateTime.Now, DateTime.Now, 600);
        db.AddSession(g.Id, DateTime.Now, DateTime.Now, 300);

        Assert.Equal(900, db.Get(g.Id)!.TotalSeconds);
    }

    [Fact]
    public void Backup_CreatesReadableCopy_OncePerDay()
    {
        var db = NewDb(out var path);
        db.Insert(new Game { Title = "バックアップ対象" });
        var backups = Path.Combine(_dir, "backups");

        DbBackup.Run(path, backups);
        DbBackup.Run(path, backups); // 同じ日に2回目は何もしない

        var files = Directory.GetFiles(backups);
        var copy = Assert.Single(files);
        Assert.Equal("バックアップ対象", new Database(copy).GetAll().Single().Title);
    }

    [Fact]
    public void Backup_KeepsOnlyTheNewestSevenDays_AndLeavesNoTempFile()
    {
        var db = NewDb(out var path);
        db.Insert(new Game { Title = "A" });
        var backups = Path.Combine(_dir, "backups");
        Directory.CreateDirectory(backups);
        for (var i = 1; i <= 9; i++)
            File.WriteAllText(Path.Combine(backups, $"games_2000010{i}.db"), "old");

        DbBackup.Run(path, backups);

        var names = Directory.GetFiles(backups).Select(Path.GetFileName).OrderBy(x => x).ToList();
        Assert.Equal(7, names.Count);
        Assert.Contains($"games_{DateTime.Now:yyyyMMdd}.db", names);
        Assert.DoesNotContain(names, n => n!.EndsWith(".tmp"));
        Assert.DoesNotContain("games_20000101.db", names); // 古いものから消える
    }

    [Fact]
    public void Backup_MissingDatabase_DoesNothing()
    {
        DbBackup.Run(Path.Combine(_dir, "none.db"), Path.Combine(_dir, "backups"));
        Assert.False(Directory.Exists(Path.Combine(_dir, "backups")));
    }
}
