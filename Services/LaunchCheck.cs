using System.IO;
using NovelKeeper.Models;

namespace NovelKeeper.Services;

/// <summary>開けない理由（ドライブごとないときは、外付けドライブを外しているだけかもしれない）</summary>
public enum LaunchProblem { NoFile, NoFolder, NoDrive }

/// <summary>開けない起動設定1つ</summary>
public record LaunchCheckItem(long GameId, string Title, LaunchTarget Target, LaunchProblem Problem)
{
    public string Reason => Problem switch
    {
        LaunchProblem.NoDrive => "ドライブが見つかりません（外しているだけなら、直さなくて大丈夫です）",
        LaunchProblem.NoFolder => "フォルダごと見つかりません（移したか、消した可能性があります）",
        _ => "フォルダはありますが、ファイルが見つかりません",
    };
}

/// <param name="Ok">ファイルがあった数</param>
/// <param name="Unchecked">確かめていない数（Steam などの URL と、ネットワーク上の場所）</param>
public record LaunchCheckReport(IReadOnlyList<LaunchCheckItem> Broken, int Ok, int Unchecked);

/// <summary>起動設定の点検：登録したファイルが今もあるかを確かめる（何も書き換えない）</summary>
public static class LaunchCheck
{
    public static LaunchCheckReport Run(IEnumerable<Game> games, Func<string, bool>? fileExists = null, Func<string, bool>? folderExists = null)
    {
        fileExists ??= File.Exists;
        folderExists ??= Directory.Exists;
        var broken = new List<LaunchCheckItem>();
        int ok = 0, skipped = 0;
        foreach (var g in games)
        {
            foreach (var t in g.Targets.Where(t => !string.IsNullOrWhiteSpace(t.Path)))
            {
                if (t.IsUrl || DataBackup.IsNetworkPath(t.Path)) skipped++;
                else if (fileExists(t.Path)) ok++;
                else broken.Add(new(g.Id, g.Title, t, ProblemOf(t.Path, folderExists)));
            }
        }
        return new(broken.OrderByDescending(b => b.Target.IsCurrent).ThenBy(b => b.Title, StringComparer.CurrentCulture).ToList(), ok, skipped);
    }

    private static LaunchProblem ProblemOf(string path, Func<string, bool> folderExists)
    {
        if (Path.GetPathRoot(path) is { Length: > 0 } root && !folderExists(root)) return LaunchProblem.NoDrive;
        return Path.GetDirectoryName(path) is { Length: > 0 } dir && folderExists(dir) ? LaunchProblem.NoFile : LaunchProblem.NoFolder;
    }
}
