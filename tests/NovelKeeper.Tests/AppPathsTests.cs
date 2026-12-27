using NovelKeeper.Services;

namespace NovelKeeper.Tests;

public class AppPathsTests
{
    [Theory]
    [InlineData(@"C:\tmp\nk", @"C:\tmp\nk")]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("nk", null)]     // 相対パスは、起動した場所しだいで変わるので使わない
    [InlineData(@"\nk", null)]   // ドライブのない指定も同じ
    public void DevDir_AcceptsOnlyAbsolutePath(string? value, string? expected)
        => Assert.Equal(expected, AppPaths.DevDir(value));
}
