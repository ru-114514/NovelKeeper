using NovelKeeper.Models;
using NovelKeeper.Services;

namespace NovelKeeper.Tests;

/// <summary>起動設定の点検（開けない起動設定を探す）</summary>
public class LaunchCheckTests
{
    private static Game GameOf(string title, params string[] paths) => new()
    {
        Id = title.GetHashCode(), Title = title, ExePath = paths.FirstOrDefault(),
        Targets = paths.Select((p, i) => new LaunchTarget { Id = i + 1, Path = p, IsCurrent = i == 0 }).ToList(),
    };

    private static LaunchCheckReport Run(params Game[] games) =>
        LaunchCheck.Run(games, f => f == @"D:\g\ok.exe", d => d is @"D:\" or @"D:\g");

    [Fact]
    public void Broken_TellsWhy()
    {
        var r = Run(GameOf("作品", @"D:\g\ok.exe", @"D:\g\none.exe", @"D:\moved\a.exe", @"X:\g\a.exe"));

        Assert.Equal(1, r.Ok);
        Assert.Equal([LaunchProblem.NoFile, LaunchProblem.NoFolder, LaunchProblem.NoDrive], r.Broken.Select(b => b.Problem));
        Assert.All(r.Broken, b => Assert.False(b.Target.IsCurrent));
    }

    /// <summary>Steam などの URL と、ネットワーク上の場所は、「開けない」と言い切らない（ネットワークは、確かめるだけでも通信になる）</summary>
    [Theory]
    [InlineData("steam://rungameid/1")]
    [InlineData("dmmgameplayer://play/x")]
    [InlineData(@"\\nas\games\a.exe")]
    public void UrlAndNetwork_AreNotChecked(string path)
    {
        var r = LaunchCheck.Run([GameOf("作品", path)], _ => throw new InvalidOperationException("触らない"), _ => throw new InvalidOperationException("触らない"));
        Assert.Empty(r.Broken);
        Assert.Equal(1, r.Unchecked);
    }

    [Fact]
    public void Broken_IsSortedByTitle_CurrentFirst()
    {
        var r = Run(GameOf("B", @"D:\g\1.exe"), GameOf("A", @"D:\g\ok.exe", @"D:\g\2.exe"), new Game { Title = "未設定" });
        Assert.Equal(["B", "A"], r.Broken.Select(b => b.Title)); // 今使うものが開けない作品を先に
    }
}
