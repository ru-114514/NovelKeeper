using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NovelKeeper.Services;

namespace NovelKeeper.Views;

/// <summary>
/// メイン画面：タブごとの表示倍率（Ctrl＋マウスホイールで拡大縮小、Ctrl＋0 で 100%）。
/// タブの中身全体を拡大縮小する。一覧タブ（表だけを拡大縮小）と、投稿設定タブのプレビューの上は、それぞれの今の処理に任せる。
/// 詳細設定の「アプリの表示倍率」は窓全体に掛かり、タブごとの倍率はその中でさらに掛かる
/// </summary>
public partial class MainWindow
{
    /// <summary>起動時に、保存した倍率をタブに当てて、Ctrl＋ホイールを受け取る（タブを足しても自動で効く）</summary>
    private void InitTabZoom()
    {
        foreach (var tab in MainTabs.Items.OfType<TabItem>().Where(IsZoomableTab)) ApplyTabZoom(tab);
        MainTabs.PreviewMouseWheel += MainTabs_PreviewMouseWheel_Zoom;
    }

    /// <summary>倍率を覚えるタブか（名前のあるタブ。一覧タブは名前がなく、表の倍率 ListZoom を使う）</summary>
    private static bool IsZoomableTab(TabItem tab) => !string.IsNullOrEmpty(tab.Name) && tab.Content is FrameworkElement;

    /// <summary>いま開いているタブで、タブ全体の拡大縮小を使うか（一覧タブと、投稿設定のプレビューの上は使わない）</summary>
    private bool UsesTabZoomNow(out TabItem tab)
    {
        tab = (MainTabs.SelectedItem as TabItem)!;
        if (tab == null || !IsZoomableTab(tab)) return false;
        return !(ReferenceEquals(tab, PostTab) && PostView.IsMouseOverPreview);
    }

    private void MainTabs_PreviewMouseWheel_Zoom(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0 || !UsesTabZoomNow(out var tab)) return;
        SetTabZoom(tab, TabZoomRules.Step(TabZoomRules.Get(_cfg.TabZoom, tab.Name), e.Delta));
        e.Handled = true;
    }

    /// <summary>Ctrl＋0：いま開いているタブを 100% に戻す（タブ全体の拡大縮小を使っているときだけ。true なら戻した）</summary>
    private bool ResetCurrentTabZoom()
    {
        if (!UsesTabZoomNow(out var tab)) return false;
        SetTabZoom(tab, 1.0);
        return true;
    }

    private void SetTabZoom(TabItem tab, double zoom)
    {
        _cfg.TabZoom ??= new Dictionary<string, double>();
        var before = TabZoomRules.Get(_cfg.TabZoom, tab.Name);
        TabZoomRules.Set(_cfg.TabZoom, tab.Name, zoom);
        var after = TabZoomRules.Get(_cfg.TabZoom, tab.Name);
        if (Math.Abs(after - before) > 0.001) _cfg.Save();
        ApplyTabZoom(tab);
        StatusText.Text = $"{tab.Header}の表示倍率：{after * 100:0}%（Ctrl＋0 で 100% に戻す）";
    }

    /// <summary>アプリ全体の表示倍率を当てる（窓の中身ぜんぶ。タブごとの倍率は、この中でさらに掛かる）</summary>
    private void ApplyAppZoom()
    {
        var zoom = TabZoomRules.Normalize(_cfg.AppZoom);
        AppRoot.LayoutTransform = Math.Abs(zoom - 1.0) < 0.001 ? Transform.Identity : new ScaleTransform(zoom, zoom);
    }

    /// <summary>詳細設定から：アプリ全体の表示倍率を変えて保存する</summary>
    private void SetAppZoom(double zoom)
    {
        var z = TabZoomRules.Normalize(zoom);
        if (Math.Abs(z - _cfg.AppZoom) > 0.001)
        {
            _cfg.AppZoom = z;
            _cfg.Save();
        }
        ApplyAppZoom();
        StatusText.Text = $"アプリの表示倍率：{z * 100:0}%";
    }

    /// <summary>詳細設定から：タブごとの倍率（一覧の表も）をすべて 100% に戻す（アプリの倍率はそのまま）</summary>
    private void ResetAllTabZooms()
    {
        _cfg.TabZoom = new Dictionary<string, double>();
        foreach (var tab in MainTabs.Items.OfType<TabItem>().Where(IsZoomableTab)) ApplyTabZoom(tab);
        _cfg.ListZoom = 1.0;
        SetListZoom(1.0, showStatus: false);
        _cfg.Save();
        StatusText.Text = "タブごとの表示倍率を、すべて 100% に戻しました";
    }

    private void ApplyTabZoom(TabItem tab)
    {
        var zoom = TabZoomRules.Get(_cfg.TabZoom, tab.Name);
        ((FrameworkElement)tab.Content).LayoutTransform = Math.Abs(zoom - 1.0) < 0.001 ? Transform.Identity : new ScaleTransform(zoom, zoom);
    }
}
