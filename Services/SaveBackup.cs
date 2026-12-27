using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using NovelKeeper.Models;

namespace NovelKeeper.Services;

/// <summary>セーブデータの控えの取り方（初期は Off＝決めていない。保存先と一緒に必ず選んでもらう）</summary>
public enum SaveBackupMode { Off = 0, Copy = 1, PathOnly = 2 }

public enum SaveBackupKind { Copied, Unchanged, PathSaved, TooLarge, Failed }

/// <param name="Message">画面に出す説明</param>
/// <param name="Folder">その作品の控えのフォルダ（作れなかったら null）</param>
public record SaveBackupResult(SaveBackupKind Kind, string Message, string? Folder = null);

/// <summary>
/// セーブデータの控え。保存先に作品名のフォルダを作り、セーブのコピー（直近3回分）と、元の場所を書いたテキストを置く。
/// 元のセーブデータには、決して書き込まない（自動で元に戻す機能も付けない）。
/// 消すのは、このアプリの目印があるフォルダの中の、日時の名前の控えだけ
/// </summary>
public static class SaveBackup
{
    public const int Keep = 3;
    public const long MaxBytes = 500L * 1024 * 1024;
    public const int MaxFiles = 20000;
    public const string NoteName = "セーブデータの場所.txt";
    private const string KeyLabel = "NovelKeeper の目印（消さないでください）：";
    private const string TempPrefix = "_作成中_";
    private const string Stamp = "yyyy-MM-dd_HHmmss";

    private static readonly Regex GenerationName = new(@"^\d{4}-\d{2}-\d{2}_\d{6}$");
    private static readonly Regex Reserved = new(@"^(CON|PRN|AUX|NUL|COM\d|LPT\d)(\..*)?$", RegexOptions.IgnoreCase);
    private static readonly object Gate = new(); // 続けて終わったゲームの控えが、重ならないように

    /// <summary>遊び終わったときに自動で控えを残すか（許可していて、取り方と保存先も決まっているとき）</summary>
    public static bool IsAuto(EgsConfig cfg) => cfg.SaveBackupAuto && IsReady(cfg);

    /// <summary>控えを取れる設定か（取り方と保存先の両方が決まっているとき。自動の許可がなくても、手動で取れる）</summary>
    public static bool IsReady(EgsConfig cfg) =>
        cfg.SaveBackupMode is SaveBackupMode.Copy or SaveBackupMode.PathOnly && !string.IsNullOrWhiteSpace(cfg.SaveBackupDir);

    // ================================================================
    // 使ってよい場所か
    // ================================================================

    /// <summary>セーブの場所として使えるか。使えなければ理由、使えれば null。root（控えの保存先）は、未設定なら空でよい</summary>
    public static string? CheckSource(string? path, string? root)
    {
        if (string.IsNullOrWhiteSpace(path)) return "フォルダが指定されていません。";
        // ネットワーク上の場所は、確かめるだけで認証情報が送られることがあるので、触る前に文字だけで断る
        if (DataBackup.IsNetworkPath(path)) return "ネットワーク上の場所は使えません。";
        if (!Path.IsPathFullyQualified(path)) return "ドライブ名から始まるフォルダを指定してください。";
        if (!Directory.Exists(path)) return "フォルダが見つかりません。";
        if (Path.GetPathRoot(path) is { } drive && Same(drive, path) || BroadFolders().Any(b => IsInside(b, path)))
            return "範囲が広すぎます。セーブデータだけが入っているフォルダを選んでください。";
        if (IsInside(path, AppPaths.Dir) || IsInside(AppPaths.Dir, path)) return "NovelKeeper のデータのフォルダは選べません。";
        if (!string.IsNullOrWhiteSpace(root) && (IsInside(path, root) || IsInside(root, path)))
            return "控えの保存先と重なっています。別のフォルダを選んでください。";
        return null;
    }

    private static IEnumerable<string> BroadFolders()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new[]
        {
            profile, Path.Combine(profile, "Saved Games"), Path.Combine(profile, "AppData", "LocalLow"), Path.Combine(profile, "Downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.Windows), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        }.Where(p => p != "");
    }

    private static string Normal(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)) + Path.DirectorySeparatorChar;
    private static bool Same(string a, string b) => string.Equals(Normal(a), Normal(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>child が parent と同じか、その中にあるか</summary>
    internal static bool IsInside(string child, string parent) => Normal(child).StartsWith(Normal(parent), StringComparison.OrdinalIgnoreCase);

    // ================================================================
    // 作品のフォルダ
    // ================================================================

    /// <summary>作品名を、フォルダの名前に使える形にする</summary>
    internal static string SafeName(string title)
    {
        var bad = Path.GetInvalidFileNameChars();
        var name = new string(title.Trim().Select(c => bad.Contains(c) ? '_' : c).ToArray());
        if (name.Length > 80) name = name[..(char.IsHighSurrogate(name[79]) ? 79 : 80)];
        name = name.TrimEnd('.', ' ');
        if (name == "") return "無題";
        return Reserved.IsMatch(name) ? "_" + name : name;
    }

    private static string KeyOf(Game g) => g.EgsId is int egs ? $"egs-{egs} id-{g.Id}" : $"id-{g.Id}";

    /// <summary>目印がその作品のものか。両方に批評空間の番号があればそれで、なければアプリの番号で見分ける（あとから批評空間の作品とつないでも同じと分かる）</summary>
    private static bool IsKeyOf(string? key, Game g)
    {
        if (key == null) return false;
        var parts = key.Split(' ');
        var egs = parts.FirstOrDefault(p => p.StartsWith("egs-", StringComparison.Ordinal));
        return egs != null && g.EgsId != null ? egs == $"egs-{g.EgsId}" : parts.Contains($"id-{g.Id}");
    }

    /// <summary>その作品の控えのフォルダ。同じ名前の別の作品や、利用者のフォルダがあれば「作品名 (2)」などにする（まだなければ、これから作る場所）</summary>
    public static string FolderOf(string root, Game g)
    {
        // 題名が変わっていても、前から使っているフォルダを使い続ける
        if (Directory.Exists(root) && Directory.GetDirectories(root).FirstOrDefault(d => IsKeyOf(ReadKey(d), g)) is { } used) return used;

        var name = SafeName(g.Title);
        for (var n = 1; ; n++)
        {
            var folder = Path.Combine(root, n == 1 ? name : $"{name} ({n})");
            if (!Directory.Exists(folder) && !File.Exists(folder)) return folder;
        }
    }

    private static string? ReadKey(string folder)
    {
        var note = Path.Combine(folder, NoteName);
        if (!File.Exists(note)) return null;
        return File.ReadLines(note).FirstOrDefault(l => l.StartsWith(KeyLabel, StringComparison.Ordinal))?[KeyLabel.Length..].Trim();
    }

    private static void WriteNote(string folder, Game g, SaveBackupMode mode, DateTime now) => File.WriteAllText(Path.Combine(folder, NoteName),
        $"""
        作品：{g.Title}
        セーブデータの場所：{g.SaveDir}
        書き込んだ日時：{now:yyyy/MM/dd HH:mm}

        {(mode == SaveBackupMode.Copy
            ? $"このフォルダの中の、日時の名前のフォルダが、セーブデータの控えです（新しいものから {Keep} 回分）。\r\n元に戻すときは、ゲームを終了してから、中身を上の場所へ手で写してください（先に、今のセーブを別の場所に残すと安全です）。"
            : "場所だけを残す設定です。セーブデータは複製していません。")}

        {KeyLabel}{KeyOf(g)}
        """.ReplaceLineEndings("\r\n"));

    // ================================================================
    // 控えを取る
    // ================================================================

    /// <summary>1作品の控えを取る。時間がかかることがあるので、画面とは別のスレッドで呼ぶ</summary>
    public static SaveBackupResult Run(Game g, SaveBackupMode mode, string root, DateTime now, long maxBytes = MaxBytes)
    {
        lock (Gate)
        {
            string? temp = null;
            try
            {
                if (CheckSource(g.SaveDir, root) is string problem) return Fail("セーブの場所を使えません。" + problem);
                if (!Directory.Exists(root)) return Fail("控えの保存先が見つかりません。ドライブがつながっているか確認してください。");

                if (mode == SaveBackupMode.PathOnly)
                {
                    var only = FolderOf(root, g);
                    Directory.CreateDirectory(only);
                    WriteNote(only, g, mode, now);
                    return new(SaveBackupKind.PathSaved, "セーブデータの場所を残しました", only);
                }

                if (List(g.SaveDir!, maxBytes) is not { } files)
                    return new(SaveBackupKind.TooLarge, $"セーブのフォルダが大きすぎるため（{maxBytes / 1024 / 1024}MB か {MaxFiles:N0} ファイルを超えています）、控えを取りませんでした。セーブデータだけが入ったフォルダか、確認してください。");
                if (files.Count == 0) return Fail("セーブのフォルダが空です。これまでの控えは、そのまま残しています。");

                var folder = FolderOf(root, g);
                Directory.CreateDirectory(folder);
                WriteNote(folder, g, mode, now);
                foreach (var old in Directory.GetDirectories(folder, TempPrefix + "*")) Delete(old); // 前に途中で止まったもの

                var latest = Generations(folder).FirstOrDefault();
                if (latest != null && SameFiles(files, List(latest, long.MaxValue)))
                    return new(SaveBackupKind.Unchanged, "セーブデータは前の控えから変わっていません", folder);

                if (!HasSpace(root, files.Sum(f => f.Size))) return Fail("保存先の空き容量が足りないため、控えを取りませんでした。");

                temp = Path.Combine(folder, TempPrefix + Guid.NewGuid().ToString("N"));
                foreach (var f in files)
                {
                    var to = Path.Combine(temp, f.Name);
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    File.Copy(Path.Combine(g.SaveDir!, f.Name), to);
                    File.SetAttributes(to, FileAttributes.Normal); // 読み取り専用のままだと、古い控えを消せない
                }
                while (Directory.Exists(Path.Combine(folder, now.ToString(Stamp, CultureInfo.InvariantCulture)))) now = now.AddSeconds(1);
                Directory.Move(temp, Path.Combine(folder, now.ToString(Stamp, CultureInfo.InvariantCulture)));
                temp = null;

                foreach (var old in Generations(folder).Skip(Keep)) Delete(old); // 新しい控えができてから、古いものを消す
                return new(SaveBackupKind.Copied, $"セーブデータの控えを取りました（{files.Count} ファイル）", folder);
            }
            catch (Exception ex)
            {
                Log.Warn("セーブデータの控えを取れませんでした", ex);
                if (temp != null) Delete(temp);
                return Fail("セーブデータの控えを取れませんでした：" + ex.Message);
            }
        }
    }

    private static SaveBackupResult Fail(string message) => new(SaveBackupKind.Failed, message);

    /// <summary>控えを新しい順に（日時の名前のフォルダだけ）</summary>
    private static List<string> Generations(string folder) =>
        Directory.GetDirectories(folder).Where(d => GenerationName.IsMatch(Path.GetFileName(d))).OrderByDescending(Path.GetFileName, StringComparer.Ordinal).ToList();

    private static void Delete(string dir)
    {
        try { Directory.Delete(dir, true); }
        catch (Exception ex) { Log.Warn("古い控えを消せませんでした", ex); }
    }

    private static bool HasSpace(string root, long need)
    {
        if (DataBackup.IsNetworkPath(root) || Path.GetPathRoot(root) is not { Length: > 0 } drive) return true; // 量を調べられない場所
        return new DriveInfo(drive).AvailableFreeSpace > need + AutoBackup.MinFreeBytes;
    }

    private record Entry(string Name, long Size, DateTime Modified);

    /// <summary>フォルダの中のファイル（別の場所へのリンクはたどらない）。上限を超えたら、そこで数えるのをやめて null</summary>
    private static List<Entry>? List(string folder, long maxBytes)
    {
        var list = new List<Entry>();
        long total = 0;
        var queue = new Queue<DirectoryInfo>([new DirectoryInfo(folder)]);
        while (queue.TryDequeue(out var dir))
        {
            foreach (var e in dir.EnumerateFileSystemInfos())
            {
                if (e.LinkTarget != null) continue;
                if (e is DirectoryInfo sub) { queue.Enqueue(sub); continue; }
                var file = (FileInfo)e;
                total += file.Length;
                if (total > maxBytes || list.Count >= MaxFiles) return null;
                list.Add(new(Path.GetRelativePath(folder, file.FullName), file.Length, file.LastWriteTimeUtc));
            }
        }
        return list;
    }

    /// <summary>ファイルの名前・大きさ・更新日時が同じか（FAT の USB メモリでは日時が2秒単位になるので、その分は許す）</summary>
    private static bool SameFiles(List<Entry> a, List<Entry>? b)
    {
        if (b == null || a.Count != b.Count) return false;
        var map = b.ToDictionary(x => x.Name, StringComparer.OrdinalIgnoreCase);
        return a.All(x => map.TryGetValue(x.Name, out var y) && x.Size == y.Size && Math.Abs((x.Modified - y.Modified).TotalSeconds) <= 2);
    }
}
