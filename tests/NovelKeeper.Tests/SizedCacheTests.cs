using NovelKeeper.Services;

namespace NovelKeeper.Tests;

/// <summary>合計の大きさに上限のある、一時的な置き場</summary>
public class SizedCacheTests
{
    [Fact]
    public void OverLimit_DropsTheLeastRecentlyUsed()
    {
        var c = new SizedCache<string, int>(100);
        c.Put("a", 1, 40);
        c.Put("b", 2, 40);
        Assert.True(c.TryGet("a", out _)); // a を使った
        c.Put("c", 3, 40);
        Assert.False(c.TryGet("b", out _));
        Assert.True(c.TryGet("a", out var a) && a == 1);
        Assert.True(c.TryGet("c", out _));
    }

    [Fact]
    public void SameKey_IsReplaced_NotCountedTwice()
    {
        var c = new SizedCache<string, int>(100);
        for (var i = 0; i < 5; i++) c.Put("a", i, 60);
        c.Put("b", 9, 40);
        Assert.True(c.TryGet("a", out var a) && a == 4);
        Assert.True(c.TryGet("b", out _));
    }

    [Fact]
    public void TooBig_IsNotKept_AndRemoveWorks()
    {
        var c = new SizedCache<string, int>(100);
        c.Put("small", 1, 10);
        c.Put("big", 2, 101);
        Assert.False(c.TryGet("big", out _));
        Assert.True(c.TryGet("small", out _));
        c.Remove(k => k == "small");
        Assert.False(c.TryGet("small", out _));
    }
}
