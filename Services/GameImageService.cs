using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;

namespace NovelKeeper.Services;

/// <summary>画像を取りに行った結果：取れた／サイトに画像がない／通信に失敗した（あるかどうか分からない）</summary>
public enum ImageFetch { Found, Missing, Failed }

/// <summary>
/// 作品の画像（パッケージ画像など）を取得して、PCに保存しておく。
///  - 保存場所：%AppData%\NovelKeeper\images\{批評空間ID}.jpg
///  - 一度保存した画像は、次からは通信せずに使う
///  - サイトに画像がなかった作品は、しばらく（14日）探し直さない（通信に失敗しただけなら、次にまた探す）
/// </summary>
public class GameImageService
{
    private static readonly TimeSpan RetryAfter = TimeSpan.FromDays(14);
    private const int MinBytes = 6000; // これより小さい画像は「準備中」などの仮の画像とみなす
    private const int MaxBytes = 10_000_000; // 大きすぎるものは取得しない

    /// <summary>画像を取りに行ってよい場所（https のみ。批評空間のデータで、ほかの場所に向けられないようにする）</summary>
    private static readonly string[] AllowedDomains = { "dmm.co.jp", "dmm.com", "suruga-ya.jp", "dlsite.jp" };

    private readonly EgsClient _egs;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _lock = new(1, 1);

    private readonly TimeSpan _gap;   // まとめて取得するときに、1回ごとにあける時間
    private long? _lastRequest;       // 画像の置き場所へ、最後に取りに行った時刻
    private long? _lastDlsite;        // DLsite の画像を、最後に取りに行った時刻（DLsite は自動のアクセスに10秒あけるよう求めているので、いつも _gap の10倍あける）

    /// <summary>作品の画像が変わった（保存・差し替え・取り消し）。批評空間IDを渡す。0 はすべての作品。別のスレッドから呼ばれることもある</summary>
    public static event Action<int>? ImageChanged;

    public GameImageService(EgsClient egs)
        : this(egs, new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All, AllowAutoRedirect = false },
            TimeSpan.FromMilliseconds(EgsConfig.RequestIntervalMs)) { }

    /// <summary>テスト用に、通信の中身とあける時間を差し替えられる</summary>
    internal GameImageService(EgsClient egs, HttpMessageHandler handler, TimeSpan gap)
    {
        _egs = egs;
        _gap = gap;
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = MaxBytes };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"Mozilla/5.0 (Windows NT 10.0; Win64; x64) NovelKeeper/{AppVersion.Text}");
    }

    /// <summary>テストで、保存先を一時フォルダに変える</summary>
    internal static string? DirOverride { get; set; }

    public static string Dir
    {
        get
        {
            var dir = DirOverride ?? Path.Combine(AppPaths.Dir, "images");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    /// <summary>探さなくてよい作品（保存済み・差し替え済み・しばらく探し直さない作品）の批評空間ID。フォルダを1回だけ見る</summary>
    public static IReadOnlySet<int> Settled()
    {
        var ids = new HashSet<int>();
        foreach (var f in new DirectoryInfo(Dir).EnumerateFiles())
        {
            if (!int.TryParse(Path.GetFileNameWithoutExtension(f.Name), out var id)) continue;
            var ext = f.Extension.ToLowerInvariant();
            if (ext is ".jpg" or ".custom" || (ext == ".none" && IsValidNone(f))) ids.Add(id);
        }
        return ids;
    }

    /// <summary>取得に失敗した作品と、その時刻（アプリを閉じるまで）。あるかどうか分からないので、ファイルには残さない</summary>
    private static readonly ConcurrentDictionary<int, DateTime> Failures = new();

    /// <summary>失敗したばかりか（この間は、作品を選んだとき・画面を作り直したときに、自動では取りに行かない）</summary>
    public static bool FailedRecently(int egsId) => Failures.TryGetValue(egsId, out var at) && DateTime.UtcNow - at < FailureRest;

    private static readonly TimeSpan FailureRest = TimeSpan.FromMinutes(10);

    /// <summary>起動してから、取得に失敗したままの作品（まとめ取得で後ろに回す）</summary>
    public static IReadOnlySet<int> FailedIds() => Failures.Keys.ToHashSet();

    internal static void ClearFailures() => Failures.Clear();

    /// <summary>画像のフォルダの中身をまとめて変えたあとに呼ぶ</summary>
    public static void NotifyAllChanged()
    {
        Failures.Clear();
        ImageChanged?.Invoke(0);
    }

    private static string ImagePath(int egsId) => Path.Combine(Dir, $"{egsId}.jpg");
    private static string NonePath(int egsId) => Path.Combine(Dir, $"{egsId}.none");

    /// <summary>自分で差し替えた画像の保存先（取り直しや「すべて削除」では消えない）</summary>
    private static string CustomPath(int egsId) => Path.Combine(Dir, $"{egsId}.custom");

    /// <summary>自分で差し替えた画像があればそのパス</summary>
    public static string? Custom(int egsId)
    {
        var path = CustomPath(egsId);
        return File.Exists(path) ? path : null;
    }

    /// <summary>保存済みの画像があればそのパス（通信しない）。自分で差し替えた画像を優先する</summary>
    public static string? Cached(int egsId)
    {
        if (Custom(egsId) is string custom) return custom;
        var path = ImagePath(egsId);
        return File.Exists(path) ? path : null;
    }

    /// <summary>
    /// 通信せずに出せる画像のパス。画像の表示がオンなら保存済みの画像（差し替えた画像を優先）、
    /// オフなら差し替えた画像だけ（取得しておいた画像も出さない）。どの画面もこれで決める
    /// </summary>
    public static string? Local(int egsId, bool showImages) => showImages ? Cached(egsId) : Custom(egsId);

    /// <summary>選んだ画像ファイルを、この作品の画像として保存する。画像として読めなければ false</summary>
    public static bool SetCustom(int egsId, string sourcePath)
    {
        try
        {
            var info = new FileInfo(sourcePath);
            if (!info.Exists || info.Length == 0 || info.Length > MaxBytes) return false;
            var bytes = File.ReadAllBytes(sourcePath);
            if (!LooksLikeImage(bytes)) return false;
            File.WriteAllBytes(CustomPath(egsId), bytes);
            ImageChanged?.Invoke(egsId);
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn("差し替える画像を保存できませんでした: " + sourcePath, ex);
            return false;
        }
    }

    /// <summary>差し替えた画像をやめて、取得した画像に戻す</summary>
    public static void ClearCustom(int egsId)
    {
        try { if (File.Exists(CustomPath(egsId))) File.Delete(CustomPath(egsId)); }
        catch (Exception ex) { Log.Warn("保存した画像を消せませんでした（使用中など）", ex); }
        ImageChanged?.Invoke(egsId);
    }

    /// <summary>画像のパスを返す。保存していなければ取得する。見つからなければ null</summary>
    public async Task<string?> GetAsync(int egsId, CancellationToken token)
    {
        if (Cached(egsId) is string cached) return cached;
        if (KnownMissing(egsId) || FailedRecently(egsId)) return null;
        return await FetchAsync(egsId, null, spaced: false, token) == ImageFetch.Found ? Cached(egsId) : null;
    }

    /// <summary>サイトに画像がないと、最近分かった作品か</summary>
    private static bool KnownMissing(int egsId)
    {
        var none = new FileInfo(NonePath(egsId));
        return none.Exists && IsValidNone(none);
    }

    /// <summary>
    /// 「画像なし」の記録の先頭に付ける印。画像を探す場所を増やしたら、文字数を増やす。
    /// 前の決まりで探した記録（印がなく、日時の19文字だけ）は、14日を待たずに探し直す
    /// </summary>
    private const string NoneMark = "v2 ";

    /// <summary>「画像なし」の記録が、今の決まりで探した、新しいものか（一覧で何百件も見るので、中身は開かず長さで見分ける）</summary>
    private static bool IsValidNone(FileInfo none) =>
        none.Length >= NoneMark.Length + 19 && DateTime.Now - none.LastWriteTime < RetryAfter;

    /// <summary>
    /// 画像を1作品分取りに行って、保存する。urls は画像の候補（null なら批評空間に聞く）。
    /// spaced は、まとめて取得するとき用：1回ごとに間をあけ、取りやめたらすぐに止まる
    /// </summary>
    public async Task<ImageFetch> FetchAsync(int egsId, IReadOnlyList<string>? urls, bool spaced, CancellationToken token)
    {
        await _lock.WaitAsync(token); // 1作品ずつ取得する
        try
        {
            // 順番を待つ間に、詳細欄とまとめ取得のもう一方が済ませていることがある
            if (Cached(egsId) != null) return ImageFetch.Found;
            if (KnownMissing(egsId)) return ImageFetch.Missing;
            token.ThrowIfCancellationRequested();

            var failed = false;
            foreach (var url in urls ?? await _egs.GetImageCandidatesAsync(egsId))
            {
                token.ThrowIfCancellationRequested();
                var (result, bytes) = await TryDownloadAsync(url, spaced, token);
                if (result == ImageFetch.Failed) failed = true;
                if (result != ImageFetch.Found) continue;

                // 途中で終わっても壊れた画像が残らないように、書き終えてから置き換える
                var path = ImagePath(egsId);
                await File.WriteAllBytesAsync(path + ".tmp", bytes!, CancellationToken.None);
                File.Move(path + ".tmp", path, overwrite: true);
                if (File.Exists(NonePath(egsId))) File.Delete(NonePath(egsId));
                Failures.TryRemove(egsId, out _);
                ImageChanged?.Invoke(egsId);
                return ImageFetch.Found;
            }
            if (failed) // 画像がないとは言い切れないので、「画像なし」とは記録しない
            {
                Failures[egsId] = DateTime.UtcNow;
                return ImageFetch.Failed;
            }

            await File.WriteAllTextAsync(NonePath(egsId), NoneMark + DateTime.Now.ToString("s"), CancellationToken.None);
            Failures.TryRemove(egsId, out _);
            return ImageFetch.Missing;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !token.IsCancellationRequested)
        {
            Failures[egsId] = DateTime.UtcNow; // 批評空間に候補を聞けなかったときなど
            throw;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>画像を取り直す（保存済みの画像と「見つからなかった」記録を消す）</summary>
    public static void Forget(int egsId)
    {
        Failures.TryRemove(egsId, out _);
        try
        {
            if (File.Exists(ImagePath(egsId))) File.Delete(ImagePath(egsId));
            if (File.Exists(NonePath(egsId))) File.Delete(NonePath(egsId));
        }
        catch (Exception ex) { Log.Warn("保存した画像を消せませんでした（使用中など）", ex); }
        ImageChanged?.Invoke(egsId);
    }

    private static bool IsNoImage(string url) =>
        url.Contains("now_printing", StringComparison.OrdinalIgnoreCase) || url.Contains("noimage", StringComparison.OrdinalIgnoreCase);

    private static bool IsAllowed(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps &&
        AllowedDomains.Any(d => u.Host.Equals(d, StringComparison.OrdinalIgnoreCase) ||
                                u.Host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase));

    /// <summary>中身が本当に画像か（JPEG / PNG / GIF / WebP の先頭の印）</summary>
    private static bool LooksLikeImage(byte[] b) =>
        (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) ||
        (b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) ||
        (b.Length > 6 && b[0] == 0x47 && b[1] == 0x49 && b[2] == 0x46) ||
        (b.Length > 12 && b[0] == 0x52 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x46 && b[8] == 0x57 && b[9] == 0x45 && b[10] == 0x42 && b[11] == 0x50);

    private async Task<(ImageFetch Result, byte[]? Bytes)> TryDownloadAsync(string url, bool spaced, CancellationToken token)
    {
        var none = (ImageFetch.Missing, (byte[]?)null);
        try
        {
            // 転送は自動で追わず、転送先も許可した場所か確かめてから取りに行く（最大3回）
            for (var hop = 0; hop < 4; hop++)
            {
                if (IsNoImage(url)) return none; // 「準備中」の画像
                if (!IsAllowed(url))
                {
                    if (hop == 0) return none; // はじめから取りに行かない場所
                    Log.Warn("画像の代わりに、別の場所へ転送された: " + url);
                    return (ImageFetch.Failed, null); // メンテナンスの案内など
                }
                if (spaced && _lastRequest is long last && _gap - Stopwatch.GetElapsedTime(last) is { Ticks: > 0 } wait)
                    await Task.Delay(wait, token);
                var dlsite = new Uri(url).Host.EndsWith("dlsite.jp", StringComparison.OrdinalIgnoreCase);
                if (dlsite && _lastDlsite is long lastDlsite && _gap * 10 - Stopwatch.GetElapsedTime(lastDlsite) is { Ticks: > 0 } rest)
                    await Task.Delay(rest, token);
                HttpResponseMessage res;
                // 1作品だけのときは、別の作品に移っても最後まで受け取って保存する（次に開いたとき、また通信しないため）
                try { res = await _http.GetAsync(url, spaced ? token : CancellationToken.None); }
                finally
                {
                    _lastRequest = Stopwatch.GetTimestamp();
                    if (dlsite) _lastDlsite = _lastRequest;
                }
                using var _ = res;
                if (res.Headers.Location is { } next && (int)res.StatusCode is >= 300 and < 400)
                {
                    url = new Uri(new Uri(url), next).ToString();
                    continue;
                }
                if (!res.IsSuccessStatusCode)
                {
                    if (res.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) return none;
                    Log.Warn($"画像の取得に失敗（{(int)res.StatusCode}）: {url}");
                    return (ImageFetch.Failed, null); // 混雑や一時的な拒否。画像がないとは限らない
                }
                var type = res.Content.Headers.ContentType?.MediaType ?? "";
                if (!type.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                {
                    Log.Warn($"画像の代わりに、別のもの（{type}）が返ってきた: {url}");
                    return (ImageFetch.Failed, null); // メンテナンスの画面など。「画像なし」と取り違えない
                }
                var bytes = await res.Content.ReadAsByteArrayAsync(CancellationToken.None);
                return bytes.Length >= MinBytes && LooksLikeImage(bytes) ? (ImageFetch.Found, bytes) : none;
            }
            return (ImageFetch.Failed, null); // 転送が終わらない
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            Log.Warn("画像の取得に失敗: " + url, ex);
            return (ImageFetch.Failed, null);
        }
    }
}
