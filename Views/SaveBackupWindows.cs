using System.Windows;
using System.Windows.Controls;
using NovelKeeper.Services;

namespace NovelKeeper.Views;

/// <summary>セーブの場所の候補から1つを選ぶ。どれが正しいかは利用者に確かめてもらう（自動では登録しない）</summary>
public sealed class SaveCandidateWindow : Window
{
    public string? Chosen { get; private set; }

    public SaveCandidateWindow(Window owner, string title, IReadOnlyList<SaveCandidate> candidates)
    {
        Owner = owner;
        Title = $"セーブの場所の候補：{title}";
        Width = 720; SizeToContent = SizeToContent.Height; MaxHeight = 640; MinWidth = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var ok = new Button { Content = "この場所を登録", IsEnabled = false, IsDefault = true, Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 0, 6, 0) };
        var cancel = new Button { Content = "キャンセル", IsCancel = true, Padding = new Thickness(14, 4, 14, 4) };
        ok.Click += (_, _) => DialogResult = true;
        var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var list = new StackPanel();
        foreach (var c in candidates)
        {
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = c.Folder, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap });
            text.Children.Add(new TextBlock { Text = c.Reason, FontSize = 12, Opacity = 0.8, TextWrapping = TextWrapping.Wrap });
            text.Children.Add(new TextBlock { Text = $"{c.Files} ファイル・最後の更新 {c.Modified:yyyy/MM/dd HH:mm}", FontSize = 12, Opacity = 0.8 });
            var radio = new RadioButton { Content = text, GroupName = "save", VerticalContentAlignment = VerticalAlignment.Top };
            radio.Checked += (_, _) => { Chosen = c.Folder; ok.IsEnabled = true; };
            var open = new Button { Content = "中を見る", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
            open.Click += (_, _) => ViewHelpers.OpenInExplorer(c.Folder);
            var row = new DockPanel { Margin = new Thickness(0, 0, 6, 10) };
            DockPanel.SetDock(open, Dock.Right);
            row.Children.Add(open);
            row.Children.Add(radio);
            list.Children.Add(row);
        }

        var root = new DockPanel { Margin = new Thickness(14) };
        var head = new TextBlock { Text = "名前と更新日時からの推測です。「中を見る」で、セーブデータかどうかを確かめてから登録してください。", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(buttons);
        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list });
        Content = root;
    }
}

/// <summary>セーブデータの控えをオンにするときの設定。取り方と保存先の両方を選ぶまで、決定できない</summary>
public sealed class SaveBackupSetupWindow : Window
{
    public SaveBackupMode Mode { get; private set; }
    public string Folder { get; private set; }

    public SaveBackupSetupWindow(Window owner, SaveBackupMode mode, string folder)
    {
        Mode = mode;
        Folder = folder;
        Owner = owner;
        Title = "セーブデータの控え";
        Width = 600; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var ok = new Button { Content = "この設定で使う", IsDefault = true, Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 0, 6, 0) };
        var cancel = new Button { Content = "キャンセル", IsCancel = true, Padding = new Thickness(14, 4, 14, 4) };
        var place = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        void Update()
        {
            place.Text = Folder == "" ? "まだ選んでいません" : Folder;
            ok.IsEnabled = Mode != SaveBackupMode.Off && Folder != "";
        }

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = "1. 残し方", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 6) });
        foreach (var (value, name, note) in new[]
                 {
                     (SaveBackupMode.Copy, "セーブデータを複製する", $"保存先に作品名のフォルダを作り、セーブのコピー（直近{SaveBackup.Keep}回分）と、元の場所を書いたテキストを置きます。{SaveBackup.MaxBytes / 1024 / 1024}MB を超えるときは複製せずに知らせます。"),
                     (SaveBackupMode.PathOnly, "セーブデータの場所だけを残す", "作品名のフォルダに、元の場所を書いたテキストだけを置きます。"),
                 })
        {
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = name });
            text.Children.Add(new TextBlock { Text = note, FontSize = 12, Opacity = 0.8, TextWrapping = TextWrapping.Wrap });
            var radio = new RadioButton { Content = text, GroupName = "mode", IsChecked = mode == value, Margin = new Thickness(0, 0, 0, 8), VerticalContentAlignment = VerticalAlignment.Top };
            radio.Checked += (_, _) => { Mode = value; Update(); };
            panel.Children.Add(radio);
        }

        panel.Children.Add(new TextBlock { Text = "2. 保存先のフォルダ", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 8, 0, 6) });
        var pick = new Button { Content = "フォルダを選ぶ…", Padding = new Thickness(12, 4, 12, 4) };
        pick.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "セーブデータの控えの保存先フォルダを選んでください" };
            if (dlg.ShowDialog(this) != true) return;
            if (AutoBackup.CheckFolder(dlg.FolderName) is string problem)
            {
                MessageBox.Show(this, problem, "控えの保存先", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            Folder = dlg.FolderName;
            Update();
        };
        var row = new DockPanel();
        row.Children.Add(pick);
        row.Children.Add(place);
        panel.Children.Add(row);

        ok.Click += (_, _) => DialogResult = true;
        var buttons = new WrapPanel { Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        Content = panel;
        Update();
    }
}
