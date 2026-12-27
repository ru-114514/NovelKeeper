using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using NovelKeeper.Services;

namespace NovelKeeper.Views;

/// <summary>
/// プレイメモ：どこまで進めたか、攻略ページの URL などを自由に書く小さなウィンドウ。
/// 保存のボタンはなく、入力が止まったとき・ほかの画面に移ったとき・閉じるときに自動で保存する
/// </summary>
public sealed class PlayMemoWindow : Window
{
    private readonly Action<string> _save;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly TextBlock _status = new() { Opacity = 0.7, FontSize = 12, Margin = new Thickness(2, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly TextBox _text;
    private string _saved;

    public PlayMemoWindow(Window owner, string title, string memo, Action<string> save)
    {
        _save = save;
        _saved = memo;
        Owner = owner;
        Title = $"プレイメモ：{title}";
        Width = 420; Height = 340; MinWidth = 260; MinHeight = 200;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _text = new TextBox
        {
            Text = memo, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalContentAlignment = VerticalAlignment.Top,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        System.Windows.Automation.AutomationProperties.SetName(_text, "プレイメモ");
        _text.TextChanged += (_, _) => { _timer.Stop(); _timer.Start(); };
        _status.Text = "自動で保存します。批評空間には送りません。";

        var root = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(_status, Dock.Bottom);
        root.Children.Add(_status);
        root.Children.Add(_text);
        Content = root;

        _timer.Tick += (_, _) => Flush();
        Deactivated += (_, _) => Flush();
        Closed += (_, _) => { _timer.Stop(); Flush(); }; // 親の画面と一緒に閉じられたときも、ここで保存する
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
        Loaded += (_, _) => { _text.Focus(); _text.CaretIndex = _text.Text.Length; };
    }

    /// <summary>閉じる前に保存する。保存できなければ、書いた内容を失わないように、閉じてよいか聞く</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!Flush() && MessageBox.Show(this, "メモを保存できませんでした。\n閉じると、書いた内容は失われます。閉じますか？", "プレイメモ",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            e.Cancel = true;
        base.OnClosing(e);
    }

    /// <summary>変わっていれば保存する。保存できなければ false（次の入力や、閉じるときにもう一度試す）</summary>
    private bool Flush()
    {
        _timer.Stop();
        if (_text.Text == _saved) return true;
        try
        {
            _save(_text.Text);
            _saved = _text.Text;
            _status.Text = $"保存しました（{DateTime.Now:HH:mm}）。批評空間には送りません。";
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn("プレイメモを保存できませんでした", ex);
            _status.Text = "保存できませんでした：" + ex.Message;
            return false;
        }
    }
}
