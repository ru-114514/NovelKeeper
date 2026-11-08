using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using NovelKeeper.Services;
using static NovelKeeper.Views.ViewHelpers;

namespace NovelKeeper.Views;

/// <summary>セール情報タブのグラフ：ストアごとに、セール1回ずつの金額を縦の棒、割引率を折れ線で描く（ライブラリは使わず Canvas に描く）</summary>
public partial class SaleTabView
{
    private const double PlotHeight = 170;   // 棒を描く高さ
    private const double TopPad = 18;        // 「最安」「最高」の文字の分
    private const double BottomPad = 22;     // 年月の文字の分
    private const double LeftPad = 58;       // 金額の目盛り
    private const double RightPad = 40;      // 割引率の目盛り
    private const double Slot = 34;          // セール1回分の幅
    private const double BarWidth = 24;

    /// <summary>1ストア分のグラフ（見出しはストアのイメージカラー。記録がなければ「記録なし」）</summary>
    private static UIElement BuildChart(SaleStore store, List<SaleRow> allRows)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 4, 0, 10) };
        panel.Children.Add(new TextBlock
        {
            Text = SaleStats.StoreName(store), FontWeight = FontWeights.Bold, FontSize = 14,
            Foreground = store == SaleStore.Fanza ? FanzaBrush : DLsiteBrush, Margin = new Thickness(0, 0, 0, 2),
        });

        var rows = allRows.Where(r => r.Record.Store == store && r.Phase != SalePhase.Upcoming).ToList();
        if (rows.Count == 0)
        {
            panel.Children.Add(new TextBlock { Text = "記録なし", Opacity = 0.7 });
            return panel;
        }

        var (min, max) = SaleStats.PriceRange(allRows, store);
        var canvas = new Canvas
        {
            Width = LeftPad + rows.Count * Slot + RightPad,
            Height = TopPad + PlotHeight + BottomPad,
        };
        var baseY = TopPad + PlotHeight;

        // 目盛り：左は金額（0〜最高値）、右は割引率（0〜100%）
        AddLine(canvas, LeftPad, baseY, canvas.Width - RightPad, baseY, SaleLineBrush, 1, 0.6);
        AddLine(canvas, LeftPad, TopPad, canvas.Width - RightPad, TopPad, SaleLineBrush, 1, 0.25);
        AddText(canvas, "0円", 0, baseY - 8, 10, LeftPad - 6, TextAlignment.Right);
        if (max is int top) AddText(canvas, $"{top:N0}円", 0, TopPad - 8, 10, LeftPad - 6, TextAlignment.Right);
        AddText(canvas, "0%", canvas.Width - RightPad + 4, baseY - 8, 10);
        AddText(canvas, "100%", canvas.Width - RightPad + 4, TopPad - 8, 10);

        var points = new PointCollection();
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var x = LeftPad + i * Slot + (Slot - BarWidth) / 2;
            var tip = $"{r.Record.Name}\n{r.Record.Start:yyyy/MM/dd}〜{(r.Record.End is DateTime e ? e.ToString("yyyy/MM/dd") : "")}" +
                      $"\n金額：{(r.Price is int p0 ? $"{p0:N0}円" : "読めない")}　割引率：{(r.Discount is int d0 ? $"{d0}%" : "読めない")}" +
                      (r.Phase == SalePhase.Current ? "\n（開催中）" : "");

            // 金額が読めない回も、マウスを乗せれば中身がわかるようにする（透明の当たり判定）
            var hit = new Rectangle { Width = Slot, Height = PlotHeight + TopPad, Fill = Brushes.Transparent, ToolTip = tip };
            Canvas.SetLeft(hit, LeftPad + i * Slot);
            Canvas.SetTop(hit, 0);
            canvas.Children.Add(hit);

            if (r.Price is int price && max is int mx && mx > 0)
            {
                var h = Math.Max(2, PlotHeight * price / mx);
                var strong = price == min || price == mx;
                var bar = new Rectangle
                {
                    Width = BarWidth, Height = h, RadiusX = 2, RadiusY = 2,
                    Fill = strong ? SaleBarStrongBrush : SaleBarBrush, ToolTip = tip,
                };
                Canvas.SetLeft(bar, x);
                Canvas.SetTop(bar, baseY - h);
                canvas.Children.Add(bar);
                if (strong)
                {
                    var label = price == min && price == mx ? "最安" : price == min ? "最安" : "最高";
                    AddText(canvas, label, LeftPad + i * Slot, baseY - h - 15, 10, Slot, TextAlignment.Center, bold: true);
                }
            }

            if (r.Discount is int d)
                points.Add(new Point(LeftPad + i * Slot + Slot / 2, baseY - PlotHeight * d / 100.0));

            AddText(canvas, r.Record.Start.ToString("yy/MM"), LeftPad + i * Slot, baseY + 4, 10, Slot, TextAlignment.Center, opacity: 0.75);
        }

        // 割引率の折れ線（読めない回は飛ばして、前後の点をつなぐ）
        if (points.Count > 1)
            canvas.Children.Add(new Polyline { Points = points, Stroke = SaleLineBrush, StrokeThickness = 2, IsHitTestVisible = false });
        foreach (var pt in points)
        {
            var dot = new Ellipse { Width = 6, Height = 6, Fill = SaleLineBrush, IsHitTestVisible = false };
            Canvas.SetLeft(dot, pt.X - 3);
            Canvas.SetTop(dot, pt.Y - 3);
            canvas.Children.Add(dot);
        }

        var scroller = new ScrollViewer
        {
            Content = canvas, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, MaxWidth = 1060, HorizontalAlignment = HorizontalAlignment.Left,
        };
        scroller.PreviewMouseWheel += ChartScroller_PreviewMouseWheel;
        panel.Children.Add(scroller);
        return panel;
    }

    /// <summary>
    /// グラフの上のホイール：ふだんはページ全体を縦にスクロールし、Shift＋ホイールでグラフを左右に動かす
    /// （グラフの枠がホイールを受け取って止めてしまい、ページが下へ進まなくなるのを防ぐ）
    /// </summary>
    private static void ChartScroller_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer inner) return;
        e.Handled = true;
        if (System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Shift)
        {
            inner.ScrollToHorizontalOffset(inner.HorizontalOffset - e.Delta);
            return;
        }
        for (var p = VisualTreeHelper.GetParent(inner); p != null; p = VisualTreeHelper.GetParent(p))
            if (p is ScrollViewer outer)
            {
                outer.ScrollToVerticalOffset(outer.VerticalOffset - e.Delta);
                return;
            }
    }

    private static void AddLine(Canvas c, double x1, double y1, double x2, double y2, Brush brush, double thickness, double opacity) =>
        c.Children.Add(new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = brush, StrokeThickness = thickness, Opacity = opacity, IsHitTestVisible = false });

    private static void AddText(Canvas c, string text, double x, double y, double size, double width = double.NaN,
        TextAlignment align = TextAlignment.Left, bool bold = false, double opacity = 0.85)
    {
        var t = new TextBlock
        {
            Text = text, FontSize = size, Width = width, TextAlignment = align, Opacity = opacity, IsHitTestVisible = false,
            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
        };
        Canvas.SetLeft(t, x);
        Canvas.SetTop(t, y);
        c.Children.Add(t);
    }
}
