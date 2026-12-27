using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using NovelKeeper.Models;

namespace NovelKeeper.Services;

/// <param name="Root">探し始めたフォルダ</param>
/// <param name="Outside">ゲームのフォルダの外（ドキュメントや AppData の、作品名のフォルダなど）か</param>
/// <param name="AnyName">作品の名前に合わないフォルダも含めて集めたものか（遊んでいる間に書き換わったときだけ、候補にする）</param>
public record SaveFile(string Root, string Path, DateTime Modified, bool Outside, bool AnyName = false);

/// <summary>セーブの場所の候補。ChangedInPlay は、前回遊んでいる間に書き換わったか。AnyName は、作品の名前に合わない場所か</summary>
public record SaveCandidate(string Folder, bool ChangedInPlay, bool NameLooksLikeSave, DateTime Modified, int Files, bool AnyName = false)
{
    public string Reason => AnyName ? "前回遊んでいる間に書き換わったフォルダです（作品の名前とは合わないので、別のアプリのものかもしれません）" : (ChangedInPlay, NameLooksLikeSave) switch
    {
        (true, true) => "前回遊んでいる間に書き換わっていて、名前もセーブらしいフォルダです",
        (true, false) => "前回遊んでいる間に書き換わったフォルダです",
        (false, true) => "名前がセーブらしいフォルダです（書き換わったかは確かめられていません）",
        _ => "作品の名前のフォルダに、セーブらしいファイルがあります",
    };
}

/// <summary>
/// セーブデータの場所の推測。候補を出すだけで、登録は利用者が確かめてから行う。
/// 調べるのは、ゲームのフォルダと、ドキュメント・Saved Games・AppData の浅い所だけ。作品の名前に合わないフォルダは、
/// 前回遊んでいる間に書き換わったセーブらしいファイルがあるときだけ候補にする（見るのは名前と更新日時だけで、中身は読まない）
/// </summary>
public static class SaveLocator
{
    private const int MaxFilesPerRoot = 5000, MaxDepth = 4, MaxCandidates = 5;

    private static readonly Regex SaveFolder = new(@"^(sav|save.*|.*savedata.*|userdata|セーブ.*)$", RegexOptions.IgnoreCase);
    private static readonly HashSet<string> SaveExt = new(StringComparer.OrdinalIgnoreCase)
        { ".sav", ".save", ".ksd", ".kdt", ".dat", ".rpgsave", ".rmmzsave", ".rvdata2", ".sdt", ".asd", ".rsv" };
    private static readonly HashSet<string> NotSaveExt = new(StringComparer.OrdinalIgnoreCase)
        { ".exe", ".dll", ".log", ".tmp", ".ini", ".cfg", ".txt", ".dmp", ".html", ".url", ".lnk" };
    // どの作品でも使われる名前。これで探すと、関係のないフォルダが当たる
    private static readonly HashSet<string> Common = ["game", "start", "launcher", "main", "data", "steam", "setup", "config", "windows", "microsoft"];

    /// <summary>ファイルの名前と更新日時から、候補を確からしい順に並べる（start・end は、前回遊んだ時間。記録がなければ null）</summary>
    internal static List<SaveCandidate> Rank(IEnumerable<SaveFile> files, DateTime? start, DateTime? end)
    {
        var found = new Dictionary<string, SaveCandidate>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in files)
        {
            var ext = Path.GetExtension(f.Path);
            if (NotSaveExt.Contains(ext)) continue;
            var (folder, named) = FolderOf(f);
            var changed = f.Modified >= start && f.Modified <= end?.AddMinutes(1);
            if (f.AnyName && !changed) continue;
            if (!named && !(SaveExt.Contains(ext) && (changed || f.Outside))) continue;

            found[folder] = found.TryGetValue(folder, out var c)
                ? c with { ChangedInPlay = c.ChangedInPlay || changed, Modified = c.Modified > f.Modified ? c.Modified : f.Modified, Files = c.Files + 1 }
                : new(folder, changed, named, f.Modified, 1, f.AnyName);
        }
        return found.Values.OrderByDescending(c => c.ChangedInPlay).ThenBy(c => c.AnyName).ThenByDescending(c => c.NameLooksLikeSave)
            .ThenByDescending(c => c.Modified).Take(MaxCandidates).ToList();
    }

    /// <summary>ファイルの上の、いちばん外側のセーブらしい名前のフォルダ。なければ、ファイルのあるフォルダ</summary>
    private static (string Folder, bool Named) FolderOf(SaveFile f)
    {
        var parts = Path.GetRelativePath(f.Root, f.Path).Split(Path.DirectorySeparatorChar);
        for (var i = 0; i < parts.Length - 1; i++)
            if (SaveFolder.IsMatch(parts[i])) return (Path.Combine([f.Root, .. parts[..(i + 1)]]), true);
        return (Path.GetDirectoryName(f.Path)!, SaveFolder.IsMatch(Path.GetFileName(f.Root)) && parts.Length == 1);
    }

    /// <summary>作品の名前とフォルダの名前が合うか（表記の違いと、「完全版」などの付け足しは許す）</summary>
    internal static bool NameMatches(string a, string b)
    {
        var (x, y) = (Fold(a), Fold(b));
        if (Math.Min(x.Length, y.Length) < 4 || Common.Contains(x) || Common.Contains(y)) return false;
        return x.StartsWith(y, StringComparison.Ordinal) || y.StartsWith(x, StringComparison.Ordinal);
    }

    private static string Fold(string s) =>
        new(s.Normalize(NormalizationForm.FormKC).ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    // ================================================================
    // ファイルを集める
    // ================================================================

    /// <summary>この PC の中を探して、候補を返す（時間がかかることがあるので、画面とは別のスレッドで呼ぶ）</summary>
    public static List<SaveCandidate> Find(Game g, DateTime? start, DateTime? end, string? backupRoot)
    {
        var files = new List<SaveFile>();
        var skipped = new List<string>(); // 見られなかったフォルダ
        var names = new List<string> { g.Title };
        if (GameFolder(g) is { } dir)
        {
            files.AddRange(Walk(dir, false, skipped));
            names.Add(Path.GetFileName(dir));
            // 古いゲームを Program Files に入れていると、セーブが VirtualStore に置かれることがある
            if (Path.GetPathRoot(dir) is { Length: > 0 } root)
                files.AddRange(Walk(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VirtualStore", dir[root.Length..]), true, skipped));
            if (!ShortcutResolver.IsUrl(g.ExePath ?? "")) names.Add(Path.GetFileNameWithoutExtension(g.ExePath)!);
        }
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); // ほかのアプリのものが多いので、名前の合うものだけ
        foreach (var place in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Path.Combine(profile, "Saved Games"),
                     Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Path.Combine(profile, "AppData", "LocalLow"), local,
                 })
        {
            foreach (var folder in Named(place, names, skipped)) files.AddRange(Walk(folder, true, skipped));
            if (place == local || start == null) continue;
            foreach (var folder in Folders(place, skipped).Where(d => !Common.Contains(d.Name.ToLowerInvariant())))
                files.AddRange(Walk(folder.FullName, true, skipped, depth: 2).Select(f => f with { AnyName = true }));
        }

        if (skipped.Count > 0) Log.Warn($"セーブの場所を探すとき、見られないフォルダを飛ばしました（{skipped.Count} 件）");

        return Rank(files.DistinctBy(f => f.Path, StringComparer.OrdinalIgnoreCase), start, end)
            .Where(c => SaveBackup.CheckSource(c.Folder, backupRoot) == null).ToList();
    }

    private static string? GameFolder(Game g)
    {
        var dir = !string.IsNullOrWhiteSpace(g.InstallDir) ? g.InstallDir
            : g.IsLaunchUnset || ShortcutResolver.IsUrl(g.ExePath!) || DataBackup.IsNetworkPath(g.ExePath) ? null
            : Path.GetDirectoryName(g.ExePath);
        return SaveBackup.CheckSource(dir, null) == null ? dir : null; // デスクトップやドライブの直下などは調べない
    }

    /// <summary>作品の名前に合うフォルダ（すぐ下か、メーカー名のフォルダの中）</summary>
    private static IEnumerable<string> Named(string place, List<string> names, List<string> skipped)
    {
        bool Match(DirectoryInfo d) => names.Any(n => NameMatches(n, d.Name));
        foreach (var d in Folders(place, skipped))
        {
            if (Match(d)) yield return d.FullName;
            else foreach (var sub in Folders(d.FullName, skipped).Where(Match)) yield return sub.FullName;
        }
    }

    private static List<DirectoryInfo> Folders(string path, List<string> skipped)
    {
        try
        {
            var dir = new DirectoryInfo(path);
            return dir.Exists ? dir.EnumerateDirectories().Where(d => d.LinkTarget == null).ToList() : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped.Add(path); return []; }
    }

    /// <summary>浅い所から順に、ファイルの名前と更新日時を集める（深さと数に上限を付ける）</summary>
    private static List<SaveFile> Walk(string root, bool outside, List<string> skipped, int depth = MaxDepth)
    {
        var list = new List<SaveFile>();
        var queue = new Queue<(string Dir, int Depth)>([(root, 0)]);
        while (queue.TryDequeue(out var at) && list.Count < MaxFilesPerRoot)
        {
            try
            {
                var dir = new DirectoryInfo(at.Dir);
                if (!dir.Exists) continue;
                foreach (var f in dir.EnumerateFiles().Take(MaxFilesPerRoot - list.Count)) list.Add(new(root, f.FullName, f.LastWriteTime, outside));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped.Add(at.Dir); continue; }
            if (at.Depth < depth) foreach (var sub in Folders(at.Dir, skipped)) queue.Enqueue((sub.FullName, at.Depth + 1));
        }
        return list;
    }
}
