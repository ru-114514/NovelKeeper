using System.Reflection;

namespace NovelKeeper.Services;

/// <summary>アプリのバージョン（version.txt の番号が、ビルドで埋め込まれる。「1.6.1」の形）</summary>
public static class AppVersion
{
    public static string Text { get; } = typeof(AppVersion).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    /// <summary>
    /// 開発用のビルド（dotnet run / dotnet build の Debug）か。配布用（build.bat）は Release なので false。
    /// 開発用もいつものデータを使うので、普段使いの exe と見分けられるよう、タイトルに「開発版」と出す
    /// </summary>
#if DEBUG
    public static bool IsDevBuild => true;
#else
    public static bool IsDevBuild => false;
#endif

    /// <summary>ビルドしたときのコミット（短い形。分からなければ null）</summary>
    public static string? Commit { get; } = CommitOf(
        typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    /// <summary>メイン画面のタイトル</summary>
    public static string WindowTitle { get; } = Title(Text, Commit, IsDevBuild);

    /// <summary>
    /// タイトルの文字。開発版は、どのコミットから作ったかも出す
    /// （版の番号は version.txt のままなので、その版のあとの変更も入っている）
    /// </summary>
    internal static string Title(string version, string? commit, bool dev)
    {
        var devMark = !dev ? "" : commit == null ? " 開発版" : $" 開発版（{commit}）";
        return $"NovelKeeper {version}{devMark} ― ノベルゲーム ランチャー";
    }

    /// <summary>「1.7.2+0fcbb9d58…」から、コミットの短い形「0fcbb9d」を取り出す</summary>
    internal static string? CommitOf(string? informational) =>
        informational?.Split('+', 2) is [_, { Length: > 0 } hash] ? hash[..Math.Min(7, hash.Length)] : null;
}
