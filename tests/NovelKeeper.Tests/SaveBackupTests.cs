using System.Diagnostics;
using Microsoft.Data.Sqlite;
using NovelKeeper.Data;
using NovelKeeper.Models;
using NovelKeeper.Services;

namespace NovelKeeper.Tests;

/// <summary>セーブデータの控え（複製・場所の記録・世代の整理）と、使ってよい場所の判定</summary>
public class SaveBackupTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "NovelKeeperTests_" + Guid.NewGuid().ToString("N"));
    private readonly string _save, _root;
    private static readonly DateTime Now = new(2026, 12, 27, 21, 0, 0);

    public SaveBackupTests()
    {
        _save = Path.Combine(_dir, "game", "savedata");
        _root = Path.Combine(_dir, "控え");
        Directory.CreateDirectory(Path.Combine(_save, "sub"));
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_save, "1.ksd"), "one");
        File.WriteAllText(Path.Combine(_save, "sub", "2.ksd"), "two");
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private Game G(string title = "作品", int egs = 1) => new() { Id = 5, EgsId = egs, Title = title, SaveDir = _save };

    private SaveBackupResult Copy(Game g, DateTime now, long max = SaveBackup.MaxBytes) => SaveBackup.Run(g, SaveBackupMode.Copy, _root, now, max);

    private static string[] Generations(string folder) =>
        Directory.GetDirectories(folder).Select(d => Path.GetFileName(d)!).Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public void Copy_MakesTitleFolder_WithFilesAndPlace()
    {
        var r = Copy(G(), Now);

        Assert.Equal(SaveBackupKind.Copied, r.Kind);
        var folder = Path.Combine(_root, "作品");
        Assert.Equal(folder, r.Folder);
        var gen = Path.Combine(folder, "2026-12-27_210000");
        Assert.Equal("one", File.ReadAllText(Path.Combine(gen, "1.ksd")));
        Assert.Equal("two", File.ReadAllText(Path.Combine(gen, "sub", "2.ksd")));
        Assert.Contains(_save, File.ReadAllText(Path.Combine(folder, SaveBackup.NoteName)));
        Assert.Equal("one", File.ReadAllText(Path.Combine(_save, "1.ksd"))); // 元はそのまま
    }

    [Fact]
    public void PathOnly_WritesOnlyThePlace()
    {
        var r = SaveBackup.Run(G(), SaveBackupMode.PathOnly, _root, Now);
        Assert.Equal(SaveBackupKind.PathSaved, r.Kind);
        Assert.Empty(Directory.GetDirectories(r.Folder!));
        Assert.Contains(_save, File.ReadAllText(Path.Combine(r.Folder!, SaveBackup.NoteName)));
    }

    [Fact]
    public void Copy_KeepsThreeGenerations_AndLeavesOtherFolders()
    {
        var folder = Copy(G(), Now).Folder!;
        Directory.CreateDirectory(Path.Combine(folder, "自分で残した控え"));
        for (var i = 1; i <= 4; i++)
        {
            File.WriteAllText(Path.Combine(_save, "1.ksd"), new string('x', i));
            Assert.Equal(SaveBackupKind.Copied, Copy(G(), Now.AddHours(i)).Kind);
        }
        Assert.Equal(["2026-12-27_230000", "2026-12-28_000000", "2026-12-28_010000", "自分で残した控え"], Generations(folder));
    }

    [Fact]
    public void Copy_SkipsWhenNothingChanged_SoGoodGenerationsAreNotPushedOut()
    {
        var folder = Copy(G(), Now).Folder!;
        Assert.Equal(SaveBackupKind.Unchanged, Copy(G(), Now.AddHours(1)).Kind);
        Assert.Single(Generations(folder));
    }

    [Fact]
    public void Copy_EmptyOrMissingSource_KeepsOldGenerations()
    {
        var folder = Copy(G(), Now).Folder!;
        File.Delete(Path.Combine(_save, "1.ksd"));
        File.Delete(Path.Combine(_save, "sub", "2.ksd"));
        Assert.Equal(SaveBackupKind.Failed, Copy(G(), Now.AddHours(1)).Kind);
        Directory.Delete(_save, true);
        Assert.Equal(SaveBackupKind.Failed, Copy(G(), Now.AddHours(2)).Kind);
        Assert.Single(Generations(folder));
    }

    [Fact]
    public void Copy_TooLarge_CopiesNothing()
    {
        Assert.Equal(SaveBackupKind.TooLarge, Copy(G(), Now, max: 5).Kind);
        Assert.DoesNotContain(Directory.GetDirectories(_root), d => Directory.GetDirectories(d).Length > 0);
    }

    [Fact]
    public void Copy_LockedFile_LeavesNoHalfMadeCopy()
    {
        var folder = Copy(G(), Now).Folder!;
        File.WriteAllText(Path.Combine(_save, "1.ksd"), "changed");
        using (new FileStream(Path.Combine(_save, "1.ksd"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Equal(SaveBackupKind.Failed, Copy(G(), Now.AddHours(1)).Kind);
        Assert.Equal(["2026-12-27_210000"], Generations(folder));
    }

    [Fact]
    public void Copy_ReadOnlyFiles_CanStillBeRotated()
    {
        File.SetAttributes(Path.Combine(_save, "1.ksd"), FileAttributes.ReadOnly);
        try
        {
            var folder = "";
            for (var i = 0; i < 5; i++)
            {
                File.WriteAllText(Path.Combine(_save, "sub", "2.ksd"), new string('y', i + 1));
                folder = Copy(G(), Now.AddHours(i)).Folder!;
            }
            Assert.Equal(3, Generations(folder).Length);
        }
        finally { File.SetAttributes(Path.Combine(_save, "1.ksd"), FileAttributes.Normal); }
    }

    [Fact]
    public void SameTitle_DifferentGame_UsesAnotherFolder()
    {
        var a = Copy(G(egs: 1), Now).Folder;
        var b = Copy(G(egs: 2), Now).Folder;
        Assert.Equal(Path.Combine(_root, "作品 (2)"), b);
        Assert.Equal(a, SaveBackup.FolderOf(_root, G(egs: 1)));
        Assert.Equal(b, SaveBackup.FolderOf(_root, G(egs: 2)));

        Directory.CreateDirectory(Path.Combine(_root, "別")); // 利用者が前から持っているフォルダには入れない
        Assert.Equal(Path.Combine(_root, "別 (2)"), Copy(G("別", 3), Now).Folder);
    }

    /// <summary>題名が変わったり、あとから批評空間の作品とつないだりしても、同じフォルダを使い続ける</summary>
    [Fact]
    public void RenamedOrLinkedLater_KeepsUsingTheSameFolder()
    {
        var g = new Game { Id = 5, Title = "作品", SaveDir = _save };
        var folder = Copy(g, Now).Folder;
        g.EgsId = 77;
        Assert.Equal(folder, SaveBackup.FolderOf(_root, g));
        g.Title = "作品 完全版";
        Assert.Equal(SaveBackupKind.Unchanged, Copy(g, Now.AddHours(1)).Kind);
        Assert.Equal(folder, SaveBackup.FolderOf(_root, g));
        // DB を作り直して番号が変わっても、批評空間の番号で見分ける
        Assert.Equal(folder, SaveBackup.FolderOf(_root, new Game { Id = 9, EgsId = 77, Title = "作品 完全版" }));
        // 批評空間の番号が違えば、アプリの番号が同じでも別の作品
        Assert.NotEqual(folder, SaveBackup.FolderOf(_root, new Game { Id = 5, EgsId = 78, Title = "作品" }));
    }

    [Theory]
    [InlineData("A/B:C*?", "A_B_C__")]
    [InlineData("終わり... ", "終わり")]
    [InlineData("CON", "_CON")]
    [InlineData("nul.txt", "_nul.txt")]
    [InlineData("..", "無題")]
    [InlineData("  ", "無題")]
    public void SafeName_CanBeUsedAsFolder(string title, string expected) => Assert.Equal(expected, SaveBackup.SafeName(title));

    [Fact]
    public void SafeName_LongTitle_IsCut() => Assert.True(SaveBackup.SafeName(new string('長', 300)).Length <= 80);

    [Fact]
    public void Copy_DoesNotFollowLinks()
    {
        var secret = Path.Combine(_dir, "secret");
        Directory.CreateDirectory(secret);
        File.WriteAllText(Path.Combine(secret, "s.txt"), "s");
        // ジャンクションは管理者でなくても作れる
        using (var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Path.Combine(_save, "link")}\" \"{secret}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!)
            p.WaitForExit();
        Assert.True(Directory.Exists(Path.Combine(_save, "link")));

        var gen = Path.Combine(Copy(G(), Now).Folder!, "2026-12-27_210000");
        Assert.True(File.Exists(Path.Combine(gen, "1.ksd")));
        Assert.False(Directory.Exists(Path.Combine(gen, "link")));
        Directory.Delete(Path.Combine(_save, "link"));
    }

    [Fact]
    public void CheckSource_RefusesPlacesThatAreTooBroadOrOverlap()
    {
        Assert.Null(SaveBackup.CheckSource(_save, _root));
        Assert.NotNull(SaveBackup.CheckSource("", _root));
        Assert.NotNull(SaveBackup.CheckSource("savedata", _root));                         // 途中からのパス
        Assert.NotNull(SaveBackup.CheckSource(Path.Combine(_dir, "ない"), _root));
        Assert.NotNull(SaveBackup.CheckSource(Path.GetPathRoot(_dir), _root));              // ドライブ全体
        Assert.NotNull(SaveBackup.CheckSource(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), _root));
        Assert.NotNull(SaveBackup.CheckSource(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), _root));
        Assert.NotNull(SaveBackup.CheckSource(_dir, _root));                                // 保存先を含む
        Assert.NotNull(SaveBackup.CheckSource(_save, Path.Combine(_dir, "game")));          // 保存先の中にある
        Assert.NotNull(SaveBackup.CheckSource(_save, _save));
        Assert.Null(SaveBackup.CheckSource(_save, Path.Combine(_dir, "game", "save")));     // 名前が似ているだけなら別の場所
    }

    [Theory]
    [InlineData(@"\\nas\save")]
    [InlineData(@"\\?\UNC\nas\save")]
    [InlineData("//nas/save")]
    public void CheckSource_RefusesNetwork_WithoutTouchingIt(string path)
        => Assert.Contains("ネットワーク", SaveBackup.CheckSource(path, _root));

    [Fact]
    public void IsReady_NeedsBothModeAndFolder()
    {
        Assert.False(SaveBackup.IsReady(new EgsConfig()));
        Assert.False(SaveBackup.IsReady(new EgsConfig { SaveBackupMode = SaveBackupMode.Copy }));
        Assert.False(SaveBackup.IsReady(new EgsConfig { SaveBackupDir = _root }));
        Assert.False(SaveBackup.IsReady(new EgsConfig { SaveBackupDir = _root, SaveBackupMode = (SaveBackupMode)9 }));
        Assert.True(SaveBackup.IsReady(new EgsConfig { SaveBackupDir = _root, SaveBackupMode = SaveBackupMode.PathOnly }));
        Assert.Contains(nameof(EgsConfig.SaveBackupMode), EgsConfig.KeptOnImport);
        Assert.Contains(nameof(EgsConfig.SaveBackupDir), EgsConfig.KeptOnImport);
    }

    /// <summary>自動の許可は、残し方・保存先とは別。許可していなくても手動では取れる</summary>
    [Fact]
    public void IsAuto_NeedsPermission_ButManualDoesNot()
    {
        var cfg = new EgsConfig { SaveBackupDir = _root, SaveBackupMode = SaveBackupMode.Copy };
        Assert.True(SaveBackup.IsReady(cfg));
        Assert.False(SaveBackup.IsAuto(cfg));
        cfg.SaveBackupAuto = true;
        Assert.True(SaveBackup.IsAuto(cfg));
        cfg.SaveBackupDir = "";
        Assert.False(SaveBackup.IsAuto(cfg));
        Assert.Contains(nameof(EgsConfig.SaveBackupAuto), EgsConfig.KeptOnImport);
    }

    [Fact]
    public void SaveDir_IsKeptByUpdate_AndBadPlacesAreRemovedOnImport()
    {
        var path = Path.Combine(_dir, "games.db");
        var db = new Database(path);
        var places = new[] { _save, @"\\nas\save", Path.Combine(_dir, "ない"), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) };
        for (var i = 0; i < places.Length; i++)
        {
            var g = new Game { Title = $"{i}" };
            db.Insert(g);
            db.SetSaveDir(g.Id, places[i]);
            db.Update(g);
            Assert.Equal(places[i], db.Get(g.Id)!.SaveDir);
        }
        Assert.Equal(3, DataBackup.ClearUnusableSaveDirs(path));
        Assert.Equal([_save, null, null, null], new Database(path).GetAll().Select(g => g.SaveDir));
    }
}

/// <summary>セーブの場所の推測（ファイルの名前と更新日時だけで決める）</summary>
public class SaveLocatorTests
{
    private static readonly DateTime Start = new(2026, 12, 27, 20, 0, 0), End = Start.AddHours(1);
    private const string Game = @"D:\g\作品", Docs = @"C:\Users\u\Documents\作品";

    private static SaveFile F(string root, string rel, DateTime at, bool outside = false) => new(root, Path.Combine(root, rel), at, outside);

    [Fact]
    public void ChangedDuringPlay_ComesFirst()
    {
        var list = SaveLocator.Rank([
            F(Game, @"save_sample\1.sav", Start.AddYears(-1)),
            F(Game, @"data\slot\1.dat", Start.AddMinutes(30)),
            F(Game, @"savedata\sys\a.ksd", Start.AddMinutes(20)),
        ], Start, End);
        Assert.Equal([@"D:\g\作品\savedata", @"D:\g\作品\data\slot", @"D:\g\作品\save_sample"], list.Select(c => c.Folder));
        Assert.True(list[0].ChangedInPlay);
        Assert.False(list[2].ChangedInPlay);
    }

    /// <summary>同じように書き換わっていれば、作品の名前に合う場所を先にする（ほかのアプリのファイルに押し出されないように）</summary>
    [Fact]
    public void MatchingFolder_ComesBeforeUnrelatedOnes()
    {
        var others = Enumerable.Range(1, 6).Select(i => F(@"C:\Users\u\Documents", $@"other{i}\savedata\1.dat", Start.AddMinutes(50), outside: true) with { AnyName = true });
        var list = SaveLocator.Rank([.. others, F(Docs, "001.sav", Start.AddMinutes(5), outside: true)], Start, End);
        Assert.Equal(Docs, list[0].Folder);
    }

    [Fact]
    public void LogsAndPrograms_AreNotSaves()
        => Assert.Empty(SaveLocator.Rank([
            F(Game, "error.log", Start.AddMinutes(1)), F(Game, "game.exe", Start.AddMinutes(1)), F(Game, @"data\a.xp3", Start.AddYears(-1)),
            F(Game, "config.dat", Start.AddYears(-1)),
        ], Start, End));

    /// <summary>名前が作品と合わないフォルダは、遊んでいる間に書き換わったセーブらしいものだけを候補にする</summary>
    [Fact]
    public void UnrelatedFolders_NeedChangeDuringPlay()
    {
        const string places = @"C:\Users\u\Saved Games";
        SaveFile Any(string rel, DateTime at) => F(places, rel, at, outside: true) with { AnyName = true };
        var files = new[]
        {
            Any(@"brand_x\title_en\1.sav", Start.AddMinutes(5)),
            Any(@"other\savedata\1.bin", Start.AddDays(-1)),
            Any(@"other2\1.sav", End.AddHours(1)),
            Any(@"other3\note.docx", Start.AddMinutes(5)),
        };
        Assert.Equal([@"C:\Users\u\Saved Games\brand_x\title_en"], SaveLocator.Rank(files, Start, End).Select(c => c.Folder));
        Assert.Empty(SaveLocator.Rank(files, null, null));
    }

    [Fact]
    public void WithoutPlayRecord_UsesNamesOnly()
    {
        var list = SaveLocator.Rank([F(Docs, "001.sav", Start, outside: true), F(Game, @"セーブデータ\1.bin", Start)], null, null);
        Assert.Equal(new[] { Docs, @"D:\g\作品\セーブデータ" }.Order(), list.Select(c => c.Folder).Order());
    }

    [Theory]
    [InlineData("月の物語 完全版", "月の物語", true)]
    [InlineData("月の物語", "月の物語 完全版", true)]
    [InlineData("ＭＯＯＮ　Story!", "moon_story", true)]
    [InlineData("月", "月の物語", false)]     // 短すぎる名前は、たまたま合いやすい
    [InlineData("game", "game", false)]        // どの作品でも使う名前
    [InlineData("月の物語", "星の物語", false)]
    public void NameMatches(string a, string b, bool expected) => Assert.Equal(expected, SaveLocator.NameMatches(a, b));
}
