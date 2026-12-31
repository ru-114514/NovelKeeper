using System.Text;
using NovelKeeper.Models;

namespace NovelKeeper.Services;

/// <summary>一覧の絞り込みの種類</summary>
public enum ListFilter
{
    All, Unplayed, Playing, Played, Dropped,
    LaunchUnset, Unreleased, Released, BeforePurchase, PurchaseCheck,
    NeedsAction,
}

/// <summary>一覧の検索・絞り込み・件数。通信もDBの読み込みもしない（渡された作品の中から選ぶだけ。並び順は変えない）</summary>
public static class ListQuery
{
    private const char LongVowel = 'ー';

    /// <summary>
    /// 絞り込みと検索の両方に合う作品。
    /// keepId は、条件に合わなくても残す作品（詳細欄で編集中のもの。一覧から消えると保存できなくなるため）
    /// </summary>
    public static List<Game> Apply(IReadOnlyList<Game> every, ListFilter filter, string search, bool showBeforePurchase, long? keepId = null,
        bool usefulOnly = false, bool favoriteOnly = false)
    {
        var tokens = Tokens(search);
        return every
            .Where(g => g.Id == keepId || (InFilter(g, filter, showBeforePurchase) && (!usefulOnly || g.IsUseful) && (!favoriteOnly || g.IsFavorite) && MatchesTokens(g, tokens)))
            .ToList();
    }

    /// <summary>その絞り込みを選んだときの本数（検索の文字には関係しない）</summary>
    public static int Count(IReadOnlyList<Game> every, ListFilter filter, bool showBeforePurchase) =>
        every.Count(g => InFilter(g, filter, showBeforePurchase));

    public static string Label(ListFilter filter) => filter switch
    {
        ListFilter.All => "すべて",
        ListFilter.Unplayed => "未プレイ",
        ListFilter.Playing => "プレイ中",
        ListFilter.Played => "プレイ済",
        ListFilter.Dropped => "中断",
        ListFilter.LaunchUnset => "起動設定が未設定",
        ListFilter.Unreleased => "発売前",
        ListFilter.Released => "発売後",
        ListFilter.BeforePurchase => "購入前",
        ListFilter.PurchaseCheck => "購入確認が必要",
        ListFilter.NeedsAction => "要対応",
        _ => "",
    };

    private static bool InFilter(Game g, ListFilter filter, bool showBeforePurchase)
    {
        // 購入前の作品は、設定がオフなら省く（「発売前」「購入前」などを選んだときは、設定に関係なく出す）。
        // ただし、発売済みで購入確認が必要な作品は、見落とさないよう、設定がオフでも出す
        var shown = showBeforePurchase || !g.IsBeforePurchase || g.NeedsPurchaseCheck;
        return filter switch
        {
            ListFilter.Unplayed => shown && g.Status == GameStatus.Unplayed,
            ListFilter.Playing => shown && g.Status == GameStatus.Playing,
            ListFilter.Played => shown && g.Status == GameStatus.Played,
            ListFilter.Dropped => shown && g.Status == GameStatus.Dropped,
            ListFilter.LaunchUnset => shown && g.IsLaunchUnset,
            ListFilter.Unreleased => g.IsUnreleased,
            ListFilter.Released => shown && g.IsReleased,
            ListFilter.BeforePurchase => g.IsBeforePurchase,
            ListFilter.PurchaseCheck => g.NeedsPurchaseCheck,
            ListFilter.NeedsAction => g.ActionReason != "",
            _ => shown,
        };
    }

    // ================================================================
    // 検索（空白で区切った語を、すべて含む作品）
    // ================================================================

    /// <summary>検索する語。Plain は記号を除いてそろえた形、Raw は記号を残した形（記号だけの語で使う）</summary>
    private readonly record struct Token(string Plain, string Raw);

    public static bool Matches(Game game, string search) => MatchesTokens(game, Tokens(search));

    private static List<Token> Tokens(string search) =>
        EgsSearchQuery.Tokens(search).Select(t => new Token(Plain(t), Raw(t))).ToList();

    private static bool MatchesTokens(Game game, List<Token> tokens)
    {
        if (tokens.Count == 0) return true;
        var (title, brand) = (game.Title, game.Brand ?? "");
        return tokens.All(t => t.Plain != ""
            ? Contains(Plain(title), t.Plain) || Contains(Plain(brand), t.Plain)
            : Raw(title).Contains(t.Raw, StringComparison.Ordinal) || Raw(brand).Contains(t.Raw, StringComparison.Ordinal));
    }

    /// <summary>全角と半角、大文字と小文字をそろえる</summary>
    private static string Raw(string s)
    {
        try { return s.Normalize(NormalizationForm.FormKC).ToLowerInvariant(); }
        catch (ArgumentException) { return s.ToLowerInvariant(); } // 絵文字の片割れなど、文字として壊れているもの（そのまま比べる）
    }

    /// <summary>さらに、ひらがなをカタカナにそろえ、記号と空白を除く（「ー」は残る）</summary>
    private static string Plain(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in Raw(s))
            if (char.IsLetterOrDigit(c))
                sb.Append(c is >= 'ぁ' and <= 'ゖ' or 'ゝ' or 'ゞ' ? (char)(c + 0x60) : c);
        return sb.ToString();
    }

    /// <summary>text が word を含むか。「ー」は、どの1文字とも合うものとして扱う（「スカーレット」と「スカアレット」）</summary>
    private static bool Contains(string text, string word)
    {
        for (var start = 0; start + word.Length <= text.Length; start++)
        {
            var i = 0;
            while (i < word.Length && (text[start + i] == word[i] || text[start + i] == LongVowel || word[i] == LongVowel)) i++;
            if (i == word.Length) return true;
        }
        return false;
    }
}
