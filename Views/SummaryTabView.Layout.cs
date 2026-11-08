using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using NovelKeeper.Services;
using static NovelKeeper.Views.ViewHelpers;

namespace NovelKeeper.Views;

/// <summary>
/// レポート画面の配置。グラフ・カレンダー・作品の3つの欄を、それぞれ
/// メイン（左・中央）／右／下／別ウィンドウ に置け、隠すこともできる（詳細欄と同じ操作）。
/// 同じ置き場所の中の順番も、「⇄ 場所」のメニューか、ドラッグして欄の名前のあいだに落として決められる（PanelOrder）。
/// </summary>
public partial class SummaryTabView
{
    private const string SummaryDragFormat = "NovelKeeper.SummaryPanel";
    private static readonly string[] SummaryKeys = { "chart", "calendar", "games", "heat", "scatter", "cleared", "recap", "trend", "goal" };
    private const int SummaryBasicCount = 3; // 「並べ方」で並べ直すのは、最初の3つ（グラフ・カレンダー・作品）だけ
    private static readonly Dictionary<string, string> SummaryNames = new()
    {
        ["chart"] = "プレイ時間のグラフ", ["calendar"] = "カレンダー", ["games"] = "プレイした作品",
        ["heat"] = "時間帯ヒートマップ", ["scatter"] = "点数×プレイ時間", ["cleared"] = "クリアと積みゲー",
        ["recap"] = "年間・月間のまとめ", ["trend"] = "傾向（年別・ブランド・得点・ジャンル）", ["goal"] = "目標",
    };
    private static readonly Dictionary<string, string> SummaryShortNames = new()
    {
        ["heat"] = "ヒートマップ", ["scatter"] = "点数×時間", ["cleared"] = "クリア",
        ["recap"] = "まとめ", ["trend"] = "傾向", ["goal"] = "目標",
    };
    private readonly Dictionary<string, ToggleButton> _summaryToggles = new();

    private readonly Dictionary<string, Window> _summaryFloats = new(); // 「別ウィンドウ」にした欄
    private string _summaryStarZone = "Main"; // 上段で伸び縮みする置き場所
    private int _summaryLeftCol = -1, _summaryRightCol = -1; // 左・右の置き場所の列の番号（なければ -1）
    private Point _summaryDragStart;
    private bool _summaryDragging;
    private bool _summaryDragCanceled;

    private FrameworkElement SummaryFrame(string key) => key switch
    {
        "chart" => SummaryChartFrame,
        "calendar" => SummaryCalendarFrame,
        "games" => SummaryGamesFrame,
        _ => _summaryExtra[key].Frame,
    };

    private ToggleButton SummaryToggle(string key) => key switch
    {
        "chart" => SummaryChartToggle,
        "calendar" => SummaryCalendarToggle,
        "games" => SummaryGamesToggle,
        _ => _summaryToggles[key],
    };

    /// <summary>欄の状態（なければ、初期の置き場所で作る：作品は右、ほかはメイン）</summary>
    private SummaryPanelState SummaryPanel(string key)
    {
        if (!_cfg.SummaryPanels.TryGetValue(key, out var s))
            _cfg.SummaryPanels[key] = s = new SummaryPanelState
            {
                Position = key == "games" ? "Right" : "Main",
                Visible = Array.IndexOf(SummaryKeys, key) < SummaryBasicCount, // 追加欄は、表示ボタンで出す
            };
        return s;
    }

    private static void Detach(FrameworkElement e)
    {
        switch (LogicalTreeHelper.GetParent(e))
        {
            case Panel p: p.Children.Remove(e); break;
            case ContentControl c: c.Content = null; break;
        }
    }

    /// <summary>設定に合わせて、3つの欄を並べ直す</summary>
    internal void ApplySummaryLayout()
    {
        var onTab = _host.IsSummaryActive;

        foreach (var key in SummaryKeys) Detach(SummaryFrame(key));
        SummaryLeftStack.Children.Clear();
        SummaryRightStack.Children.Clear();
        SummaryBottomStack.Children.Clear();
        SummaryMainStack.Children.Clear();

        foreach (var key in PanelOrder.Ordered(SummaryKeys, k => SummaryPanel(k).Order)) // 同じ置き場所の中は、決めた順番で
        {
            var s = SummaryPanel(key);
            var frame = SummaryFrame(key);
            SummaryToggle(key).IsChecked = s.Visible;

            if (!s.Visible || s.Position == "Float")
            {
                if (s.Visible)
                {
                    // 別ウィンドウ：レポートのタブを開いている間だけ出す
                    ((ScrollViewer)EnsureSummaryFloat(key).Content).Content = frame;
                    if (onTab) ShowSummaryFloat(key); else _summaryFloats[key].Hide();
                }
                else if (_summaryFloats.TryGetValue(key, out var hidden)) hidden.Hide();
                continue;
            }

            if (_summaryFloats.TryGetValue(key, out var w)) w.Hide();
            var zone = s.Position switch
            {
                "Left" => (Panel)SummaryLeftStack,
                "Right" => SummaryRightStack,
                "Bottom" => SummaryBottomStack,
                _ => SummaryMainStack,
            };
            zone.Children.Add(frame);
        }

        // ---- 置き場所の並べ方：（左｜メイン｜右） の上段と、下段 ----
        var hasLeft = SummaryLeftStack.Children.Count > 0;
        var hasMain = SummaryMainStack.Children.Count > 0;
        var hasRight = SummaryRightStack.Children.Count > 0;
        var hasBottom = SummaryBottomStack.Children.Count > 0;
        var top = hasLeft || hasMain || hasRight;
        var grid = SummaryContentGrid;
        grid.RowDefinitions.Clear();
        grid.ColumnDefinitions.Clear();

        // 上段は左・メイン・右の最大3カラム。メインがあればメインが伸び縮みし、なければ右（右もなければ左）が伸び縮みする
        _summaryStarZone = hasMain ? "Main" : hasRight ? "Right" : "Left";
        _summaryLeftCol = _summaryRightCol = -1;
        void AddColumn(FrameworkElement zone, string name, double width, FrameworkElement? splitterBefore)
        {
            if (splitterBefore != null)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Grid.SetColumn(splitterBefore, grid.ColumnDefinitions.Count - 1);
            }
            var star = _summaryStarZone == name;
            grid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = star ? new GridLength(1, GridUnitType.Star) : new GridLength(width),
                MinWidth = star ? 260 : 200,
            });
            Grid.SetColumn(zone, grid.ColumnDefinitions.Count - 1);
        }
        if (hasLeft)
        {
            AddColumn(SummaryLeftBorder, "Left", _cfg.SummaryLeftWidth, null);
            _summaryLeftCol = grid.ColumnDefinitions.Count - 1;
        }
        if (hasMain) AddColumn(SummaryMainScroll, "Main", 0, hasLeft ? SummaryLSplitter : null);
        if (hasRight)
        {
            AddColumn(SummaryRightBorder, "Right", _cfg.SummaryRightWidth, hasLeft || hasMain ? SummaryVSplitter : null);
            _summaryRightCol = grid.ColumnDefinitions.Count - 1;
        }
        if (grid.ColumnDefinitions.Count == 0) grid.ColumnDefinitions.Add(new ColumnDefinition());
        var cols = grid.ColumnDefinitions.Count;

        if (top) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = hasBottom ? 120 : 0 });
        if (top && hasBottom)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(_cfg.SummaryBottomHeight), MinHeight = 90 });
        }
        else if (hasBottom) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        if (grid.RowDefinitions.Count == 0) grid.RowDefinitions.Add(new RowDefinition());

        SummaryLeftBorder.Visibility = hasLeft ? Visibility.Visible : Visibility.Collapsed;
        SummaryMainScroll.Visibility = hasMain ? Visibility.Visible : Visibility.Collapsed;
        SummaryRightBorder.Visibility = hasRight ? Visibility.Visible : Visibility.Collapsed;
        SummaryBottomBorder.Visibility = hasBottom ? Visibility.Visible : Visibility.Collapsed;
        SummaryLSplitter.Visibility = hasLeft && hasMain ? Visibility.Visible : Visibility.Collapsed;
        SummaryVSplitter.Visibility = hasRight && (hasLeft || hasMain) ? Visibility.Visible : Visibility.Collapsed;
        SummaryHSplitter.Visibility = top && hasBottom ? Visibility.Visible : Visibility.Collapsed;

        foreach (var e in new UIElement[] { SummaryLeftBorder, SummaryMainScroll, SummaryRightBorder, SummaryLSplitter, SummaryVSplitter })
            Grid.SetRow(e, 0);
        SummaryLeftBorder.BorderThickness = new Thickness(0, 0, hasMain || hasRight ? 1 : 0, 0);
        SummaryRightBorder.BorderThickness = new Thickness(hasLeft || hasMain ? 1 : 0, 0, 0, 0);
        foreach (var sp in new[] { SummaryLSplitter, SummaryVSplitter })
        {
            sp.Width = 6;
            sp.Height = double.NaN;
            sp.ResizeDirection = GridResizeDirection.Columns;
            sp.ResizeBehavior = GridResizeBehavior.PreviousAndNext;
            sp.Cursor = Cursors.SizeWE;
        }

        Grid.SetRow(SummaryHSplitter, 1);
        Grid.SetColumn(SummaryHSplitter, 0);
        Grid.SetColumnSpan(SummaryHSplitter, cols);
        SummaryHSplitter.Height = 6;
        SummaryHSplitter.Width = double.NaN;
        SummaryHSplitter.ResizeDirection = GridResizeDirection.Rows;
        SummaryHSplitter.ResizeBehavior = GridResizeBehavior.PreviousAndNext;
        SummaryHSplitter.Cursor = Cursors.SizeNS;
        Grid.SetRow(SummaryBottomBorder, top ? 2 : 0);
        Grid.SetColumn(SummaryBottomBorder, 0);
        Grid.SetColumnSpan(SummaryBottomBorder, cols);
        SummaryBottomBorder.BorderThickness = new Thickness(0, top ? 1 : 0, 0, 0);

        ShowSummaryGames(); // 作品は、置き場所によって並べ方を変える
        DrawSummaryChart();
        DrawSummaryExtras();
    }

    // ================================================================
    // 別ウィンドウ
    // ================================================================

    private Window EnsureSummaryFloat(string key)
    {
        if (_summaryFloats.TryGetValue(key, out var existing)) return existing;

        var s = SummaryPanel(key);
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        scroll.SizeChanged += (_, _) => DrawSummaryChart();
        var w = new Window
        {
            Title = SummaryNames[key],
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.ToolWindow,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Width = Math.Max(280, s.Width),
            Height = Math.Max(200, s.Height),
            Content = scroll,
        };
        // ×で閉じたら「隠す」にする（ウィンドウ自体は使い回す）
        w.Closing += (_, e) =>
        {
            if (_host.IsExiting) return;
            e.Cancel = true;
            s.Visible = false;
            SaveSummaryLayout();
        };
        w.LocationChanged += (_, _) => { if (w.IsVisible) { s.Left = w.Left; s.Top = w.Top; } };
        w.SizeChanged += (_, _) => { if (w.IsVisible) { s.Width = w.Width; s.Height = w.Height; } };
        _summaryFloats[key] = w;
        return w;
    }

    private void ShowSummaryFloat(string key)
    {
        var w = EnsureSummaryFloat(key);
        var s = SummaryPanel(key);

        // 位置が未設定、または画面の外（モニター構成が変わったなど）なら、画面の右寄りに少しずらして出す
        var left = s.Left ?? double.NaN;
        var top = s.Top ?? double.NaN;
        var onScreen = !double.IsNaN(left) && !double.IsNaN(top) &&
                       left > SystemParameters.VirtualScreenLeft - 50 &&
                       top > SystemParameters.VirtualScreenTop - 50 &&
                       left < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 100 &&
                       top < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 100;
        var owner = _host.Window;
        if (!onScreen)
        {
            var i = Array.IndexOf(SummaryKeys, key);
            left = owner.Left + Math.Max(0, owner.ActualWidth - w.Width - 40) - i * 30;
            top = owner.Top + 120 + i * 30;
        }
        w.Left = left;
        w.Top = top;
        if (w.Owner == null) w.Owner = owner;
        if (!w.IsVisible) w.Show();
    }

    internal void HideSummaryFloats()
    {
        foreach (var w in _summaryFloats.Values) w.Hide();
    }

    internal void CloseSummaryFloats()
    {
        foreach (var w in _summaryFloats.Values) w.Close();
    }

    // ================================================================
    // 操作
    // ================================================================

    private void SaveSummaryLayout()
    {
        _cfg.Save();
        ApplySummaryLayout();
    }

    private void SummaryPanelToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { Tag: string key } t) return;
        SummaryPanel(key).Visible = t.IsChecked == true;
        SaveSummaryLayout();
    }

    /// <summary>「並べ方」：3つの欄を、縦に3段／横に3列／初期配置にまとめて並べる</summary>
    private void SummaryArrange_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string layout }) return;
        var positions = layout switch
        {
            "Rows" => new[] { "Main", "Main", "Main" },      // 縦に3段（上から グラフ・カレンダー・作品）
            "Columns" => new[] { "Left", "Main", "Right" },  // 横に3列（左から グラフ・カレンダー・作品）
            _ => new[] { "Main", "Main", "Right" },          // 初期配置
        };
        for (var i = 0; i < SummaryBasicCount; i++)
        {
            var s = SummaryPanel(SummaryKeys[i]);
            s.Position = positions[i];
            s.Visible = true;
        }
        // 並べ直した3つは、それぞれの置き場所の先頭に、グラフ・カレンダー・作品の順で（ほかの欄は、その後ろに今の順で）
        foreach (var zone in SummaryKeys.Take(SummaryBasicCount).Select(k => SummaryPanel(k).Position).Distinct().ToList())
        {
            var members = ZoneMembers(zone);
            var basics = SummaryKeys.Take(SummaryBasicCount).Where(members.Contains);
            SetZoneOrder(basics.Concat(members.Where(k => Array.IndexOf(SummaryKeys, k) >= SummaryBasicCount)).ToList());
        }
        SaveSummaryLayout();
    }

    private void SummaryPanelHide_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string key }) return;
        SummaryPanel(key).Visible = false;
        SaveSummaryLayout();
    }

    /// <summary>「⇄ 場所」：置き場所を選ぶメニュー</summary>
    private void SummaryPanelMove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string key } button) return;
        var current = SummaryPanel(key).Position;
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
        foreach (var (position, label) in new[] { ("Main", "メイン（中央）"), ("Left", "左に縦長"), ("Right", "右に縦長"), ("Bottom", "下に横長"), ("Float", "別ウィンドウ") })
        {
            var item = new MenuItem { Header = label, IsCheckable = false, IsChecked = position == current };
            item.Click += (_, _) =>
            {
                var s = SummaryPanel(key);
                if (position == current) { s.Visible = true; SaveSummaryLayout(); return; } // 同じ場所：順番はそのまま
                if (position == "Float") { s.Position = position; s.Visible = true; s.Left = null; s.Top = null; } // 画面の右寄りに出す
                else PlaceInZone(key, position, null); // ほかの置き場所へ：その場所の最後に
                SaveSummaryLayout();
            };
            menu.Items.Add(item);
        }

        // 同じ置き場所の中の順番（表示している欄が2つ以上あるときだけ）
        var shown = ShownInZone(current);
        if (current != "Float" && shown.Count >= 2 && shown.Contains(key))
        {
            menu.Items.Add(new Separator());
            var across = current == "Bottom"; // 下は横に並ぶ
            foreach (var (step, label) in new[]
            {
                (int.MinValue, across ? "いちばん左へ" : "いちばん上へ"), (-1, across ? "1つ左へ" : "1つ上へ"),
                (1, across ? "1つ右へ" : "1つ下へ"), (int.MaxValue, across ? "いちばん右へ" : "いちばん下へ"),
            })
            {
                var item = new MenuItem { Header = label, IsEnabled = PanelOrder.CanStep(shown, key, Math.Sign(step)) };
                item.Click += (_, _) =>
                {
                    PlaceInZone(key, current, PanelOrder.StepTarget(ShownInZone(current), key, step));
                    SaveSummaryLayout();
                };
                menu.Items.Add(item);
            }
        }
        menu.IsOpen = true;
    }

    // ---- 同じ置き場所の中の順番 ----

    /// <summary>その置き場所の欄（隠している欄も含む）を、今の順番で</summary>
    private List<string> ZoneMembers(string position) =>
        PanelOrder.Ordered(SummaryKeys.Where(k => SummaryPanel(k).Position == position), k => SummaryPanel(k).Order);

    /// <summary>その置き場所に表示している欄を、今の順番で</summary>
    private List<string> ShownInZone(string position) => ZoneMembers(position).Where(k => SummaryPanel(k).Visible).ToList();

    private void SetZoneOrder(IReadOnlyList<string> ordered)
    {
        for (var i = 0; i < ordered.Count; i++) SummaryPanel(ordered[i]).Order = i;
    }

    /// <summary>欄を置き場所に置いて表示する。before の欄の前に入れる（null なら最後）</summary>
    private void PlaceInZone(string key, string position, string? before)
    {
        var members = ZoneMembers(position);
        var s = SummaryPanel(key);
        s.Position = position;
        s.Visible = true;
        SetZoneOrder(PanelOrder.MoveBefore(members, key, before));
    }

    /// <summary>境目をドラッグして大きさを変えたら、その大きさを覚えておく</summary>
    private void SummarySplitter_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        var cols = SummaryContentGrid.ColumnDefinitions;
        if (ReferenceEquals(sender, SummaryHSplitter) && SummaryContentGrid.RowDefinitions.Count == 3)
            _cfg.SummaryBottomHeight = Math.Round(SummaryContentGrid.RowDefinitions[2].ActualHeight);
        else if (!ReferenceEquals(sender, SummaryHSplitter))
        {
            // 固定の幅の置き場所（伸び縮みしない側）の幅だけ覚える
            if (_summaryLeftCol >= 0 && _summaryStarZone != "Left")
                _cfg.SummaryLeftWidth = Math.Round(cols[_summaryLeftCol].ActualWidth);
            if (_summaryRightCol >= 0 && _summaryStarZone != "Right")
                _cfg.SummaryRightWidth = Math.Round(cols[_summaryRightCol].ActualWidth);
        }
        _cfg.Save();
    }

    private void SummaryFrame_SizeChanged(object sender, SizeChangedEventArgs e) => DrawSummaryChart();

    // ---- 見出しのドラッグで移動 ----

    private void SummaryHeader_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _summaryDragStart = e.GetPosition(this);
    }

    private void SummaryHeader_MouseMove(object sender, MouseEventArgs e)
    {
        if (_summaryDragging || e.LeftButton != MouseButtonState.Pressed || sender is not Border { Tag: string key } header) return;

        // 見出しの中のボタンを押しているときはドラッグしない
        for (var d = e.OriginalSource as DependencyObject; d != null && d != header; d = ParentOf(d))
            if (d is ButtonBase) return;

        var pos = e.GetPosition(this);
        if (Math.Abs(pos.X - _summaryDragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(pos.Y - _summaryDragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        _summaryDragging = true;
        _summaryDragCanceled = false;
        BuildDropLists(key);
        SummaryDropOverlay.Visibility = Visibility.Visible;
        DragDropEffects result;
        try
        {
            result = DragDrop.DoDragDrop(header, new DataObject(SummaryDragFormat, key), DragDropEffects.Move);
        }
        finally
        {
            SummaryDropOverlay.Visibility = Visibility.Collapsed;
            SetZoneHighlight(SummaryDropLeft, false);
            SetZoneHighlight(SummaryDropMain, false);
            SetZoneHighlight(SummaryDropRight, false);
            SetZoneHighlight(SummaryDropBottom, false);
            _summaryDragging = false;
        }

        // 置き場所以外で離した → 別ウィンドウにして、その位置に置く（Esc で取り消したときは何もしない）
        if (result == DragDropEffects.None && !_summaryDragCanceled)
        {
            var cursor = CursorPositionInDip(this);
            var s = SummaryPanel(key);
            s.Position = "Float";
            s.Visible = true;
            s.Left = cursor.X - 60;
            s.Top = cursor.Y - 15;
            SaveSummaryLayout();
        }
    }

    private void SummaryHeader_QueryContinueDrag(object sender, QueryContinueDragEventArgs e)
    {
        if (e.EscapePressed) _summaryDragCanceled = true;
    }

    private void SummaryDropZone_DragEnter(object sender, DragEventArgs e)
    {
        if (sender is Border zone && e.Data.GetDataPresent(SummaryDragFormat)) SetZoneHighlight(zone, true);
    }

    private void SummaryDropZone_DragLeave(object sender, DragEventArgs e)
    {
        if (sender is not Border zone) return;
        SetZoneHighlight(zone, false);
        if (zone.Tag is string position) MarkDropTarget(DropList(position), null, false);
    }

    private void SummaryDropZone_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(SummaryDragFormat) ? DragDropEffects.Move : DragDropEffects.None;
        if (sender is Border { Tag: string position } && e.Effects == DragDropEffects.Move)
        {
            var list = DropList(position);
            MarkDropTarget(list, DropTargetAt(list, position, e), true);
        }
        e.Handled = true;
    }

    private void SummaryDropZone_Drop(object sender, DragEventArgs e)
    {
        if (sender is not Border { Tag: string position } || e.Data.GetData(SummaryDragFormat) is not string key) return;
        PlaceInZone(key, position, DropTargetAt(DropList(position), position, e));
        e.Effects = DragDropEffects.Move; // 置き場所に置いた（別ウィンドウにはしない）
        e.Handled = true;
        Dispatcher.InvokeAsync(SaveSummaryLayout); // ドラッグが終わってから並べ直す
    }

    // ---- ドラッグ中に、置き場所の中に今の欄の名前を並べ、落とす位置（順番）を選べるようにする ----

    private StackPanel DropList(string position) => position switch
    {
        "Left" => SummaryDropLeftList,
        "Right" => SummaryDropRightList,
        "Bottom" => SummaryDropBottomList,
        _ => SummaryDropMainList,
    };

    private static readonly System.Windows.Media.Brush DropChipBrush = Frozen(System.Windows.Media.Color.FromArgb(0x50, 0x80, 0x80, 0x80));
    private static readonly System.Windows.Media.Brush DropMarkBrush = Frozen(System.Windows.Media.Color.FromRgb(0x4A, 0x90, 0xE2));

    private static System.Windows.Media.Brush Frozen(System.Windows.Media.Color c)
    {
        var b = new System.Windows.Media.SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    /// <summary>置き場所ごとに、表示している欄（ドラッグしている欄を除く）の名前を、今の順番で並べる</summary>
    private void BuildDropLists(string dragged)
    {
        foreach (var position in new[] { "Left", "Main", "Right", "Bottom" })
        {
            var list = DropList(position);
            list.Children.Clear();
            foreach (var k in ShownInZone(position).Where(k => k != dragged))
                list.Children.Add(new Border
                {
                    Tag = k, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(3), CornerRadius = new CornerRadius(4),
                    Background = DropChipBrush, BorderBrush = DropMarkBrush, BorderThickness = new Thickness(0),
                    Child = new TextBlock { Text = SummaryShortNames.GetValueOrDefault(k, SummaryNames[k]), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center },
                });
        }
    }

    /// <summary>落とした位置から、「この欄の前に入れる」欄を決める（null なら最後）。下は横に、ほかは縦に並ぶ</summary>
    private static string? DropTargetAt(StackPanel list, string position, DragEventArgs e)
    {
        var across = position == "Bottom";
        var cursor = e.GetPosition(list);
        var panels = list.Children.OfType<Border>().Select(b =>
        {
            var p = b.TranslatePoint(new Point(0, 0), list);
            return ((string)b.Tag, across ? p.X + b.ActualWidth / 2 : p.Y + b.ActualHeight / 2);
        }).ToList();
        return PanelOrder.DropTarget(panels, across ? cursor.X : cursor.Y);
    }

    /// <summary>入る位置に、青い線を引く（target の欄の前。null なら最後の欄の後ろ）</summary>
    private static void MarkDropTarget(StackPanel list, string? target, bool on)
    {
        var across = list.Orientation == Orientation.Horizontal;
        var chips = list.Children.OfType<Border>().ToList();
        foreach (var b in chips) b.BorderThickness = new Thickness(0);
        if (!on || chips.Count == 0) return;
        var hit = chips.FirstOrDefault(b => (string)b.Tag == target);
        if (hit != null) hit.BorderThickness = across ? new Thickness(3, 0, 0, 0) : new Thickness(0, 3, 0, 0);
        else chips[^1].BorderThickness = across ? new Thickness(0, 0, 3, 0) : new Thickness(0, 0, 0, 3);
    }
}
