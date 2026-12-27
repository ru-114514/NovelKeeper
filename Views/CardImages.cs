using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NovelKeeper.Services;

namespace NovelKeeper.Views;

/// <summary>カード1枚分の絵。Back は、余白に敷くためのごく小さなぼかした絵</summary>
internal sealed record CardPicture(BitmapSource Front, BitmapSource Back);

/// <summary>
/// カードの絵を、画面とは別の処理で縮めて読む（通信はしない）。読んだ絵は、合計の大きさの上限まで残す。
/// 画面のスレッドだけから呼ぶ
/// </summary>
internal static class CardImages
{
    private const long Limit = 128L * 1024 * 1024;
    private static readonly int[] Widths = { 160, 240, 360, 540 }; // 大きさを変えるたびに読み直さないよう、段階にする

    private static readonly SizedCache<(int EgsId, int Width), CardPicture?> Cache = new(Limit);
    private static readonly SemaphoreSlim Slots = new(2);
    private static int _version; // 絵を捨てるたびに進める（読んでいる途中のものを、古いまま残さない）

    /// <summary>取得した画像も出すか（オフなら、自分で差し替えた画像だけ）</summary>
    public static bool ShowFetched { get; set; } = true;

    /// <summary>画面上の幅（ピクセル）に合う段階</summary>
    public static int StepFor(double pixels) => Widths.FirstOrDefault(w => w >= pixels * 0.95, Widths[^1]);

    public static bool TryGet(int egsId, int width, out CardPicture? picture) => Cache.TryGet((egsId, width), out picture);

    /// <summary>絵を読む。画像がない・読めないときは null</summary>
    public static async Task<CardPicture?> LoadAsync(int egsId, int width, CancellationToken token)
    {
        await Slots.WaitAsync(token);
        try
        {
            if (Cache.TryGet((egsId, width), out var ready)) return ready;
            var (version, fetched) = (_version, ShowFetched);
            var picture = await Task.Run(() => Read(egsId, width, fetched), token);
            if (version == _version)
                Cache.Put((egsId, width), picture, picture == null ? 64 : (long)picture.Front.PixelWidth * picture.Front.PixelHeight * 4 + 4096);
            return picture;
        }
        finally { Slots.Release(); }
    }

    /// <summary>読んだ絵を捨てる（0 はすべて）</summary>
    public static void Forget(int egsId)
    {
        _version++;
        Cache.Remove(k => egsId == 0 || k.EgsId == egsId);
    }

    private static CardPicture? Read(int egsId, int width, bool fetched)
    {
        try
        {
            if (GameImageService.Local(egsId, fetched) is not string path) return null;
            int natural;
            using (var file = File.OpenRead(path))
                natural = BitmapDecoder.Create(file, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0].PixelWidth;
            var front = ImageFile.Load(path, decodeWidth: Math.Min(natural, width)); // 元より大きくは読まない
            return new CardPicture(front, Blur(front));
        }
        catch (Exception ex)
        {
            Log.Warn("カードの画像を読めなかった", ex); // 消さない（詳細欄で開いたときに取り直す）
            return null;
        }
    }

    /// <summary>ごく小さくしてならす。引き伸ばすと、ぼかしたように見える（ぼかしの効果をカードごとに掛けると重いため）</summary>
    private static BitmapSource Blur(BitmapSource source)
    {
        const int w = 24;
        var h = Math.Clamp((int)Math.Round((double)w * source.PixelHeight / source.PixelWidth), 1, 96);
        var small = new TransformedBitmap(source, new ScaleTransform((double)w / source.PixelWidth, (double)h / source.PixelHeight));
        var plain = new FormatConvertedBitmap(small, PixelFormats.Bgr32, null, 0);
        (int cols, int rows) = (plain.PixelWidth, plain.PixelHeight);
        var from = new byte[cols * rows * 4];
        plain.CopyPixels(from, cols * 4, 0);
        for (var pass = 0; pass < 2; pass++)
        {
            var to = new byte[from.Length];
            for (var y = 0; y < rows; y++)
            for (var x = 0; x < cols; x++)
            for (var c = 0; c < 3; c++)
            {
                int sum = 0, n = 0;
                for (var v = Math.Max(0, y - 2); v <= Math.Min(rows - 1, y + 2); v++)
                for (var u = Math.Max(0, x - 2); u <= Math.Min(cols - 1, x + 2); u++, n++)
                    sum += from[(v * cols + u) * 4 + c];
                to[(y * cols + x) * 4 + c] = (byte)(sum / n);
            }
            from = to;
        }
        var result = BitmapSource.Create(cols, rows, 96, 96, PixelFormats.Bgr32, null, from, cols * 4);
        result.Freeze();
        return result;
    }
}
