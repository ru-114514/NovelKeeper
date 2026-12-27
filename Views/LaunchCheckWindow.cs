using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using NovelKeeper.Services;

namespace NovelKeeper.Views;

/// <summary>
/// 「起動設定を点検…」：開けなくなった起動設定を並べ、その場でファイルを選び直せる。
/// 判定は LaunchCheck に任せる。点検だけでは何も書き換えない
/// </summary>
public sealed class LaunchCheckWindow : Window
{
    private readonly IMainHost _host;
    private readonly StackPanel _list = new();
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
    private readonly Button _again = new() { Content = "もう一度点検", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 0, 6, 0) };

    internal LaunchCheckWindow(IMainHost host)
    {
        _host = host;
        Owner = host.Window;
        Title = "起動設定の点検";
        Width = 820; Height = 560; MinWidth = 520; MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var root = new DockPanel { Margin = new Thickness(14) };
        DockPanel.SetDock(_summary, Dock.Top);
        root.Children.Add(_summary);
        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        _again.Click += async (_, _) => await CheckAsync();
        var close = new Button { Content = "閉じる", Padding = new Thickness(16, 4, 16, 4), IsCancel = true };
        close.Click += (_, _) => Close();
        buttons.Children.Add(_again);
        buttons.Children.Add(close);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _list });
        Content = root;
        Loaded += async (_, _) => await CheckAsync();
    }

    private async Task CheckAsync()
    {
        _again.IsEnabled = false;
        _summary.Text = "点検しています…";
        _list.Children.Clear();
        try
        {
            // 止まっているドライブが動き出すまで待つことがあるので、画面を止めずに調べる
            var report = await Task.Run(() => LaunchCheck.Run(_host.Db.GetAll()));
            var skipped = report.Unchecked == 0 ? "" : $"\nSteam などの URL と、ネットワーク上の場所の {report.Unchecked} 件は、点検の対象外です。";
            _summary.Text = (report.Broken.Count == 0
                ? $"開けない起動設定はありませんでした（{report.Ok} 件を確認）。"
                : $"{report.Broken.Count} 件が開けません（{report.Ok} 件は問題ありません）。ファイルを移したときは「選び直す…」で直せます。") + skipped;
            foreach (var item in report.Broken) _list.Children.Add(Row(item));
        }
        catch (Exception ex)
        {
            Log.Warn("起動設定を点検できませんでした", ex);
            _summary.Text = "点検できませんでした：" + ex.Message;
        }
        finally { _again.IsEnabled = true; }
    }

    private UIElement Row(LaunchCheckItem item)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = item.Title, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = item.Title });
        text.Children.Add(new TextBlock
        {
            Text = $"{(item.Target.IsCurrent ? "▶ 今使うもの" : "登録だけ")}：{item.Target.Path}", FontSize = 12, Opacity = 0.8,
            TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = item.Target.Path,
        });
        var reason = new TextBlock { Text = item.Reason, FontSize = 12, Opacity = 0.8, TextWrapping = TextWrapping.Wrap };
        text.Children.Add(reason);

        var pick = new Button { Content = "選び直す…", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(pick, $"{item.Title} のファイルを選び直す");
        pick.Click += (_, _) =>
        {
            var dlg = new OpenFileDialog
            {
                Title = $"起動するファイルを選んでください：{item.Title}",
                Filter = "実行ファイル・ショートカット (*.exe;*.lnk;*.url;*.bat)|*.exe;*.lnk;*.url;*.bat|すべてのファイル (*.*)|*.*",
                DereferenceLinks = false,
            };
            if (dlg.ShowDialog(this) != true) return;
            if (_host.ReplaceTargetFile(item.GameId, item.Target.Id, dlg.FileName) is string error)
            {
                MessageBox.Show(this, error, "選び直せません", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            pick.IsEnabled = false;
            pick.Content = "直しました";
            reason.Text = "新しいファイル：" + dlg.FileName;
        };
        var row = new DockPanel { Margin = new Thickness(0, 4, 8, 8) };
        DockPanel.SetDock(pick, Dock.Right);
        row.Children.Add(pick);
        row.Children.Add(text);
        return row;
    }
}
