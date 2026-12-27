using System.Windows;
using System.Windows.Controls;

namespace NovelKeeper.Views;

/// <summary>保存していない変更を、どうするか</summary>
internal enum UnsavedChoice { Save, Discard, Back }

/// <summary>詳細欄に保存していない変更があるときの確認（保存／破棄／戻る）。×や Esc で閉じたときは「戻る」</summary>
internal sealed class UnsavedDialog : Window
{
    private UnsavedChoice _choice = UnsavedChoice.Back;

    private UnsavedDialog(string gameTitle)
    {
        Title = "未保存の変更";
        SizeToContent = SizeToContent.WidthAndHeight;
        MaxWidth = 560;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        Button Add(string text, UnsavedChoice choice)
        {
            var button = new Button { Content = text, Padding = new Thickness(16, 6, 16, 6), MinWidth = 88 };
            button.Click += (_, _) => { _choice = choice; Close(); };
            buttons.Children.Add(button);
            return button;
        }
        Add("保存", UnsavedChoice.Save);
        Add("破棄", UnsavedChoice.Discard);
        var back = Add("戻る", UnsavedChoice.Back);
        back.IsDefault = true;
        back.IsCancel = true;
        Loaded += (_, _) => back.Focus();

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = $"「{gameTitle}」に、保存していない変更があります。", TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(buttons);
        Content = panel;
    }

    public static UnsavedChoice Ask(Window owner, string gameTitle)
    {
        var dialog = new UnsavedDialog(gameTitle) { Owner = owner };
        dialog.ShowDialog();
        return dialog._choice;
    }
}
