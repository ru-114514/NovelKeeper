using System.Diagnostics.CodeAnalysis;

namespace NovelKeeper.Services;

/// <summary>合計の大きさに上限のある、一時的な置き場。上限を超えたら、しばらく使っていないものから手放す（画面のスレッドだけで使う）</summary>
public sealed class SizedCache<TKey, TValue>(long limit) where TKey : notnull
{
    private readonly LinkedList<(TKey Key, TValue Value, long Size)> _order = new(); // 先頭ほど、最近使ったもの
    private readonly Dictionary<TKey, LinkedListNode<(TKey Key, TValue Value, long Size)>> _map = new();
    private long _total;

    public bool TryGet(TKey key, [MaybeNullWhen(false)] out TValue value)
    {
        if (!_map.TryGetValue(key, out var node)) { value = default; return false; }
        _order.Remove(node);
        _order.AddFirst(node);
        value = node.Value.Value;
        return true;
    }

    /// <summary>入れる（同じ鍵なら置き換える）。1つで上限を超えるものは持たない</summary>
    public void Put(TKey key, TValue value, long size)
    {
        if (_map.TryGetValue(key, out var old)) Drop(old);
        if (size > limit) return;
        _map[key] = _order.AddFirst((key, value, size));
        _total += size;
        while (_total > limit) Drop(_order.Last!);
    }

    public void Remove(Func<TKey, bool> match)
    {
        foreach (var node in _map.Values.Where(n => match(n.Value.Key)).ToList()) Drop(node);
    }

    private void Drop(LinkedListNode<(TKey Key, TValue Value, long Size)> node)
    {
        _order.Remove(node);
        _map.Remove(node.Value.Key);
        _total -= node.Value.Size;
    }
}
