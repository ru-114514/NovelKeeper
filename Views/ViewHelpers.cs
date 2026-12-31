using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NovelKeeper.Services;

namespace NovelKeeper.Views;

/// <summary>
/// メイン画面と、そこから分けたタブの画面（UserControl）で共通に使う、小さな道具。
/// ファイルの先頭で using static NovelKeeper.Views.ViewHelpers; とすると、名前だけで呼べる
/// </summary>
internal static class ViewHelpers
{
    /// <summary>グラフの棒の色（レポート・投稿画像で共通）</summary>
    public static readonly Brush BarBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x4C, 0x8D, 0xFF)));

    /// <summary>セール情報タブ：ストアのイメージカラー（見出し・ストア名の文字だけに使う）。暗い・明るいテーマの両方で読める濃さ</summary>
    public static readonly Brush FanzaBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xE0, 0x3E, 0x3E)));
    public static readonly Brush DLsiteBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x3B, 0x7D, 0xE0)));

    /// <summary>セール情報タブのグラフ：ふだんの棒（薄めの緑）、最安値・最高値の棒（濃い緑）、割引率の折れ線（灰色）</summary>
    public static readonly Brush SaleBarBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x8C, 0xCB, 0x9B)));
    public static readonly Brush SaleBarStrongBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x2E, 0x8B, 0x57)));
    /// <summary>セール情報の「まとめ買い」の札（橙。最安値の緑と見分ける）</summary>
    public static readonly Brush SaleBundleBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xD9, 0x82, 0x2B)));
    public static readonly Brush SaleLineBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x77, 0x77, 0x77)));

    /// <summary>カレンダー・ヒートマップの濃淡（0：なし 〜 4：いちばん長い）</summary>
    public static readonly Brush[] CalendarBrushes =
    {
        Freeze(new SolidColorBrush(Color.FromArgb(0x40, 0x80, 0x80, 0x80))),
        Freeze(new SolidColorBrush(Color.FromArgb(0x66, 0x4C, 0x8D, 0xFF))),
        Freeze(new SolidColorBrush(Color.FromArgb(0x99, 0x4C, 0x8D, 0xFF))),
        Freeze(new SolidColorBrush(Color.FromArgb(0xCC, 0x4C, 0x8D, 0xFF))),
        Freeze(new SolidColorBrush(Color.FromArgb(0xFF, 0x4C, 0x8D, 0xFF))),
    };

    /// <summary>起動するファイルを選ぶ画面の、ファイルの種類</summary>
    public const string LaunchFileFilter =
        "実行ファイル・ショートカット (*.exe;*.lnk;*.url;*.bat)|*.exe;*.lnk;*.url;*.bat|すべてのファイル (*.*)|*.*";

    public static Brush Freeze(SolidColorBrush b) { b.Freeze(); return b; }

    /// <summary>親の部品（文字の一部などの場合は、見た目の部品ではないので別の方法でたどる）</summary>
    public static DependencyObject? ParentOf(DependencyObject d) =>
        d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);

    /// <summary>自分か、いちばん近い親のうち、その種類の部品（なければ null）</summary>
    public static T? FindParent<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null && d is not T) d = ParentOf(d);
        return d as T;
    }

    /// <summary>ドラッグ中の置き場所を、上にあるときだけ濃くする</summary>
    public static void SetZoneHighlight(Border zone, bool on)
    {
        zone.Background = new SolidColorBrush(on ? Color.FromArgb(0x70, 0x4A, 0x90, 0xE2) : Color.FromArgb(0x26, 0x4A, 0x90, 0xE2));
    }

    /// <summary>マウスカーソルの位置（画面の拡大率を考慮した WPF の座標）。拡大率は、visual が表示されている画面のものを使う</summary>
    public static Point CursorPositionInDip(Visual visual)
    {
        var p = System.Windows.Forms.Cursor.Position; // 実ピクセル
        var source = PresentationSource.FromVisual(visual);
        var m = source?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        return m.Transform(new Point(p.X, p.Y));
    }

    /// <summary>画面全体（すべてのモニターを合わせた範囲）。覚えておいたウィンドウの位置が画面の中かを確かめるときに使う</summary>
    public static ScreenArea VirtualScreen() => new(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
        SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);

    /// <summary>ブラウザで開く（http / https のときだけ）</summary>
    public static void OpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp)) return;
        Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true });
    }

    /// <summary>フォルダをエクスプローラーで開く（explorer.exe は Windows フォルダのものを指定する。同じ名前の偽物を使わないため）</summary>
    public static void OpenInExplorer(string folder)
    {
        var explorer = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        Process.Start(new ProcessStartInfo(explorer, $"\"{folder}\"") { UseShellExecute = true });
    }
}
