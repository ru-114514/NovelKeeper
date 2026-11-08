using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using NovelKeeper.Services;
using static NovelKeeper.Views.ViewHelpers;

namespace NovelKeeper.Views;

/// <summary>
/// セール情報のグラフ1つ分（1ストア）：横の軸は本当の日付の目盛りで、年・月の区切り線と見出しを付ける。
/// 棒＝金額（開催した期間の幅）、折れ線＝割引率。金額の目盛りは 5,000円ごとで、最安値の高さに丸角の札「最安値 ○円」と点線を出す。
/// 置かれた場所の幅に合わせて、大きさが変わるたびに描き直す。
/// 位置の計算は SaleChartLayout に任せる（ここは描くだけ）
/// </summary>
internal sealed class SaleChart : DockPanel
{
    private const double LeftPad = 124;   // 金額の目盛りと、最安値の札
    private const double RightPad = 40;   // 割引率の目盛り
    // 上：年の見出しの行（YearRow）＋「最安」「最高」の文字の行。下：月の見出しの行＋年の見出しの行。
    // どの文字も専用の行に置き、グラフの棒・線とも、ほかの文字とも重ならないようにする
    private const double YearRow = 20;
    private const double TopPad = YearRow + 16;
    private const double MonthRow = 15;
    private const double BottomPad = MonthRow + YearRow;
    private const double YearFontSize = 13;
    private const double HitWidth = 10;   // マウスを乗せる場所の最低の幅

    private readonly SaleStore _store;
    private readonly double _plotHeight;  // NaN なら、置かれた場所の高さに合わせる（拡大ウィンドウ）
    private readonly Canvas _canvas = new() { ClipToBounds = true };
    // 記録のないストアは、グラフを描かずにこの1行だけにする（空のグラフで場所を取らないように）
    private readonly TextBlock _empty = new() { Text = "記録なし", Opacity = 0.7, Margin = new Thickness(0, 0, 0, 2), Visibility = Visibility.Collapsed };
    private IReadOnlyList<SaleRow> _rows = Array.Empty<SaleRow>();
    private DateTime _now;

    public SaleChart(SaleStore store, double plotHeight)
    {
        _store = store;
        _plotHeight = plotHeight;
        Margin = new Thickness(0, 4, 0, 10);
        var head = new TextBlock
        {
            Text = SaleStats.StoreName(store), FontWeight = FontWeights.Bold, FontSize = 14,
            Foreground = store == SaleStore.Fanza ? FanzaBrush : DLsiteBrush, Margin = new Thickness(0, 0, 0, 2),
        };
        SetDock(head, Dock.Top);
        Children.Add(head);
        SetDock(_empty, Dock.Top);
        Children.Add(_empty);
        if (!double.IsNaN(plotHeight)) _canvas.Height = TopPad + plotHeight + BottomPad;
        Children.Add(_canvas);
        _canvas.SizeChanged += (_, _) => Draw();
    }

    /// <summary>このストアに、グラフに描くセール（予定を除く）があるか</summary>
    public bool HasData { get; private set; }

    private bool _hasBundle;

    /// <summary>表示するセールを替えて描き直す</summary>
    public void Update(IReadOnlyList<SaleRow> rows, DateTime now)
    {
        _rows = rows;
        _now = now;
        HasData = SaleStats.HadSales(rows, _store);
        _hasBundle = SaleStats.HasBundle(rows, _store); // 描き直し（大きさが変わるたび）では読み直さない
        _canvas.Visibility = HasData ? Visibility.Visible : Visibility.Collapsed;
        _empty.Visibility = HasData ? Visibility.Collapsed : Visibility.Visible;
        Draw();
    }

    private void Draw()
    {
        _canvas.Children.Clear();
        var w = _canvas.ActualWidth;
        var h = _canvas.ActualHeight;
        if (w <= LeftPad + RightPad + 20 || h <= TopPad + BottomPad + 20) return; // まだ表示されていない

        var range = SaleChartLayout.Range(_rows, _now); // 2ストアで同じ範囲にそろえる
        if (range == null || !_rows.Any(r => r.Record.Store == _store && r.Phase != SalePhase.Upcoming))
        {
            AddText("記録なし", 0, 0, 12, opacity: 0.7);
            return;
        }
        var (start, end) = range.Value;
        double pw = w - LeftPad - RightPad, ph = h - TopPad - BottomPad, baseY = TopPad + ph;
        double X(DateTime d) => SaleChartLayout.ToX(d, start, end, LeftPad, pw);

        // 年・月の区切り線と見出し
        var pxPerMonth = SaleChartLayout.PixelsPerMonth(start, end, pw);
        var mode = SaleChartLayout.MonthLabels(pxPerMonth);
        var yearStep = SaleChartLayout.YearLabelStep(pxPerMonth * 12); // 狭いときは年の見出しを間引いて、重ならないように
        for (var m = new DateTime(start.Year, start.Month, 1); m <= end; m = m.AddMonths(1))
        {
            var x = X(m);
            if (m.Month == 1)
            {
                AddLine(x, 2, x, baseY + BottomPad - 2, SaleLineBrush, 1.2, 0.6); // 上下の年の見出しの行まで伸ばす
                if ((m.Year - start.Year) % yearStep == 0)
                {
                    AddText($"{m.Year}年", x + 4, 1, YearFontSize, bold: true, opacity: 1);
                    AddText($"{m.Year}年", x + 4, baseY + MonthRow + 1, YearFontSize, bold: true, opacity: 1);
                }
            }
            else if (SaleChartLayout.ShowsMonthLine(mode, m.Month)) AddLine(x, TopPad, x, baseY, SaleLineBrush, 1, 0.18);
            if (SaleChartLayout.ShowsMonthLine(mode, m.Month))
                AddText($"{m.Month}月", x + 2, baseY + 2, 10, opacity: 0.7);
        }
        AddLine(LeftPad, baseY, LeftPad + pw, baseY, SaleLineBrush, 1, 0.6);

        // 目盛り：左は金額（5,000円ごと。上は最高値を 5,000円単位で切り上げた金額）、右は割引率（0〜100%）
        var (min, max) = SaleStats.PriceRange(_rows, _store);
        var top = SaleChartLayout.AxisTop(max ?? 0);
        double PriceY(int price) => baseY - ph * price / top;
        double? minBadgeY = min is int m0 ? PriceY(m0) : null;
        double? bundleBadgeY = _hasBundle ? SaleChartLayout.BundleBadgeCenter(minBadgeY, 10, h - 2) : null;
        foreach (var tick in SaleChartLayout.PriceTicks(top))
        {
            var y = PriceY(tick);
            if (tick > 0) AddLine(LeftPad, y, LeftPad + pw, y, SaleLineBrush, 0.6, 0.35); // 薄い横線（0円は軸の線）
            if (min is int lo && SaleChartLayout.TickHiddenByMinBadge(tick, lo, top, ph)) continue; // 札を優先
            if (bundleBadgeY is double by && SaleChartLayout.TickHiddenByBadgeAt(y, by)) continue;
            AddText($"{tick:N0}円", 0, y - 7, 10, LeftPad - 6, TextAlignment.Right);
        }
        AddText("100%", LeftPad + pw + 4, TopPad - 6, 10);
        AddText("0%", LeftPad + pw + 4, baseY - 8, 10);

        // 金額が読めないセール：場所だけを点線の枠で
        foreach (var f in SaleChartLayout.Unpriced(_rows, _store, start, end, LeftPad, pw))
        {
            var frame = new Rectangle
            {
                Width = f.Width, Height = ph, Stroke = SaleLineBrush, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 3, 3 },
                Fill = Brushes.Transparent, Opacity = 0.7, ToolTip = Tip(f.Row),
            };
            Place(frame, f.X, TopPad);
        }

        // 棒（高い棒を先に描き、低い棒をその上に。少し透けさせて、重なっても両方見えるように）
        var bars = SaleChartLayout.Bars(_rows, _store, start, end, LeftPad, pw);
        // マウスを乗せる場所：短いセールの細い棒でも中身を見られるよう、棒の後ろに少し広い透明の当たり判定を置く
        foreach (var b in bars.OrderBy(b => b.Row.Record.Start))
        {
            var hw = Math.Max(HitWidth, b.Width);
            Place(new Rectangle { Width = hw, Height = ph, Fill = Brushes.Transparent, ToolTip = Tip(b.Row) }, b.X + b.Width / 2 - hw / 2, TopPad);
        }
        foreach (var b in bars)
        {
            var bh = Math.Max(2, ph * b.Row.Price!.Value / top);
            var bar = new Rectangle
            {
                Width = b.Width, Height = bh, RadiusX = 1.5, RadiusY = 1.5, Opacity = 0.85,
                Fill = b.Strong ? SaleBarStrongBrush : SaleBarBrush, ToolTip = Tip(b.Row),
            };
            Place(bar, b.X, baseY - bh);
        }

        // 割引率の折れ線（読めない回は飛ばして、前後の点をつなぐ）
        var points = new PointCollection(SaleChartLayout.Points(_rows, _store, start, end, LeftPad, pw)
            .Select(p => new Point(p.X, baseY - ph * p.Discount / 100.0)));
        if (points.Count > 1)
            _canvas.Children.Add(new Polyline { Points = points, Stroke = SaleLineBrush, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false });
        foreach (var pt in points)
            Place(new Ellipse { Width = 6, Height = 6, Fill = SaleLineBrush, IsHitTestVisible = false }, pt.X - 3, pt.Y - 3);

        // 「最安」の文字（同じ年に1つだけ。最高値は高さでわかるので文字なし）
        foreach (var b in bars.Where(b => b.Label != null))
        {
            var bh = Math.Max(2, ph * b.Row.Price!.Value / top);
            AddText(b.Label!, b.X + b.Width / 2 - 20, Math.Max(0, baseY - bh - 15), 10, 40, TextAlignment.Center, bold: true);
        }

        // 最安値の札：左の目盛りの欄の、最安値の高さに丸角の札。右へ点線を引き、どの棒かを目で追えるように
        if (min is int low)
        {
            var y = PriceY(low);
            AddLine(LeftPad - 2, y, LeftPad + pw, y, SaleBarStrongBrush, 1.2, 0.9, dashed: true);
            PlaceBadge($"最安値 {low:N0}円", SaleBarStrongBrush, y, h);
        }
        // まとめ買い歴あり：最安値の札のすぐ下に、別の色の札
        if (bundleBadgeY is double bundleY) PlaceBadge("まとめ買い歴あり", SaleBundleBrush, bundleY, h);
    }

    /// <summary>左の目盛りの欄に、丸角の札を置く（右端をそろえ、縦は centerY をまん中に）</summary>
    private void PlaceBadge(string text, Brush brush, double centerY, double h)
    {
        var badge = new Border
        {
            CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), BorderBrush = brush,
            Background = brush, Padding = new Thickness(8, 1, 8, 2), IsHitTestVisible = false,
            Child = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.Bold, Foreground = Brushes.White },
        };
        badge.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var bw = badge.DesiredSize.Width;
        Place(badge, Math.Max(0, LeftPad - 4 - bw), Math.Clamp(centerY - badge.DesiredSize.Height / 2, 0, h - badge.DesiredSize.Height));
    }

    private static string Tip(SaleRow r) =>
        $"{r.Record.Name}\n{r.Record.Start:yyyy/MM/dd}〜{(r.Record.End is DateTime e ? e.ToString("yyyy/MM/dd") : "")}" +
        $"\n金額：{(r.Price is int p ? $"{p:N0}円" : "読めない")}　割引率：{(r.Discount is int d ? $"{d}%" : "読めない")}" +
        (r.Phase == SalePhase.Current ? "\n（開催中）" : "");

    private void Place(UIElement e, double x, double y)
    {
        Canvas.SetLeft(e, x);
        Canvas.SetTop(e, y);
        _canvas.Children.Add(e);
    }

    private void AddLine(double x1, double y1, double x2, double y2, Brush brush, double thickness, double opacity, bool dashed = false)
    {
        var line = new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = brush, StrokeThickness = thickness, Opacity = opacity, IsHitTestVisible = false };
        if (dashed) line.StrokeDashArray = new DoubleCollection { 4, 3 };
        _canvas.Children.Add(line);
    }

    private void AddText(string text, double x, double y, double size, double width = double.NaN,
        TextAlignment align = TextAlignment.Left, bool bold = false, double opacity = 0.85) =>
        Place(new TextBlock
        {
            Text = text, FontSize = size, Width = width, TextAlignment = align, Opacity = opacity, IsHitTestVisible = false,
            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
        }, x, y);
}

/// <summary>セール情報のグラフを大きく見るウィンドウ（FANZA・DLsite を上下に。大きさを変えると描き直す。Ctrl＋ホイールで拡大縮小、倍率は覚えない）</summary>
internal sealed class SaleChartWindow : Window
{
    private readonly SaleChart _fanza = new(SaleStore.Fanza, double.NaN);
    private readonly SaleChart _dlsite = new(SaleStore.DLsite, double.NaN);
    private readonly Grid _root = new() { Margin = new Thickness(12) };
    private double _zoom = 1.0;

    public SaleChartWindow(Window owner)
    {
        Owner = owner;
        var area = SystemParameters.WorkArea;
        Width = Math.Min(1200, area.Width);
        Height = Math.Min(760, area.Height);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _root.RowDefinitions.Add(new RowDefinition());
        _root.RowDefinitions.Add(new RowDefinition());
        Grid.SetRow(_dlsite, 1);
        _root.Children.Add(_fanza);
        _root.Children.Add(_dlsite);
        Content = _root;
        ShowInTaskbar = false; // ほかの別ウィンドウと同じ（背景は指定せず、アプリのテーマに任せる）

        PreviewMouseWheel += (_, e) =>
        {
            if ((System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) == 0) return;
            SetZoom(TabZoomRules.Step(_zoom, e.Delta));
            e.Handled = true;
        };
        PreviewKeyDown += (_, e) =>
        {
            if ((System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) != 0
                && e.Key is System.Windows.Input.Key.D0 or System.Windows.Input.Key.NumPad0)
            {
                SetZoom(1.0);
                e.Handled = true;
            }
        };
    }

    private void SetZoom(double zoom)
    {
        _zoom = zoom;
        _root.LayoutTransform = Math.Abs(zoom - 1.0) < 0.001 ? Transform.Identity : new ScaleTransform(zoom, zoom);
    }

    /// <summary>表示する作品を替える</summary>
    public void ShowSales(string gameTitle, IReadOnlyList<SaleRow> rows, DateTime now)
    {
        Title = $"セール情報のグラフ：{gameTitle}";
        _fanza.Update(rows, now);
        _dlsite.Update(rows, now);
        // 記録のないストアは1行だけにして、記録のあるほうのグラフに高さを譲る
        _root.RowDefinitions[0].Height = _fanza.HasData || !_dlsite.HasData ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        _root.RowDefinitions[1].Height = _dlsite.HasData || !_fanza.HasData ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
    }
}
