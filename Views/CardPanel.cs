using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using NovelKeeper.Services;

namespace NovelKeeper.Views;

/// <summary>
/// カードを格子に並べる部品。見えている行と、その前後1行の分だけ部品を作り、外れた分は使い回す
/// （WPF の標準には、折り返して並べながらこれをする部品がない）。並べ方の計算は PackageLayout
/// </summary>
internal sealed class CardPanel : VirtualizingPanel, IScrollInfo
{
    public static readonly DependencyProperty CardWidthProperty = DependencyProperty.Register(
        nameof(CardWidth), typeof(double), typeof(CardPanel),
        new FrameworkPropertyMetadata(PackageLayout.DefaultWidth, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double CardWidth { get => (double)GetValue(CardWidthProperty); set => SetValue(CardWidthProperty, value); }

    private PackageLayout.Shape _shape;
    private Size _view;
    private double _offset, _extent;
    private int? _bring; // 次に配置するときに、見える位置へ動かす作品

    public int Columns => Math.Max(1, _shape.Columns);

    /// <summary>1画面に入る行の数（PageUp / PageDown 用）</summary>
    public int PageRows => _shape.RowHeight > 0 ? Math.Max(1, (int)(_view.Height / _shape.RowHeight)) : 1;

    /// <summary>その番号の作品が見えるように、必要な分だけ動かす</summary>
    public void BringIndex(int index)
    {
        if (index < 0) return;
        _bring = index;
        InvalidateMeasure();
    }

    protected override void BringIndexIntoView(int index) => BringIndex(index);

    protected override Size MeasureOverride(Size available)
    {
        var children = InternalChildren; // 先に触れておかないと、部品を作る仕組みが使えない
        var count = ItemsControl.GetItemsOwner(this)?.Items.Count ?? 0;
        var view = new Size(double.IsFinite(available.Width) ? available.Width : 800, double.IsFinite(available.Height) ? available.Height : 600);
        var shape = PackageLayout.Arrange(view.Width, CardWidth, count);

        // 大きさや列の数が変わっても、上に見えていた作品のあたりを保つ
        if (_shape.Columns > 0 && _offset > 0 && (shape.Columns != _shape.Columns || shape.RowHeight != _shape.RowHeight))
        {
            var row = Math.Floor(_offset / _shape.RowHeight);
            var within = _offset / _shape.RowHeight - row;
            _offset = (Math.Floor(row * _shape.Columns / shape.Columns) + within) * shape.RowHeight;
        }
        (_shape, _view) = (shape, view);
        _extent = count == 0 ? 0 : shape.Rows * shape.RowHeight + PackageLayout.Gap;

        if (_bring is int bring && bring < count)
        {
            var top = bring / shape.Columns * shape.RowHeight;
            if (top < _offset) _offset = top;
            else if (top + shape.RowHeight + PackageLayout.Gap > _offset + view.Height)
                _offset = Math.Min(top, top + shape.RowHeight + PackageLayout.Gap - view.Height);
        }
        _bring = null;
        _offset = Math.Clamp(_offset, 0, Math.Max(0, _extent - view.Height));

        var (first, last) = PackageLayout.Visible(shape, _offset, view.Height, count);
        var generator = (IRecyclingItemContainerGenerator)ItemContainerGenerator;
        for (var i = children.Count - 1; i >= 0; i--)
        {
            var position = new GeneratorPosition(i, 0);
            var index = generator.IndexFromGeneratorPosition(position);
            if (index >= first && index <= last) continue;
            generator.Recycle(position, 1);
            RemoveInternalChildRange(i, 1);
        }

        if (last >= first)
        {
            var size = new Size(CardWidth, PackageLayout.CardHeight(CardWidth));
            var start = generator.GeneratorPositionFromIndex(first);
            var at = start.Offset == 0 ? start.Index : start.Index + 1;
            using (generator.StartAt(start, GeneratorDirection.Forward, true))
            {
                for (var i = first; i <= last; i++, at++)
                {
                    var child = (UIElement)generator.GenerateNext(out _);
                    if (at >= children.Count || !ReferenceEquals(children[at], child)) // 新しく作ったか、使い回すもの
                    {
                        if (at >= children.Count) AddInternalChild(child);
                        else InsertInternalChild(at, child);
                        generator.PrepareItemContainer(child);
                    }
                    child.Measure(size);
                }
            }
        }
        ScrollOwner?.InvalidateScrollInfo();
        return view;
    }

    protected override Size ArrangeOverride(Size final)
    {
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var index = ((IItemContainerGenerator)ItemContainerGenerator).IndexFromGeneratorPosition(new GeneratorPosition(i, 0));
            if (index < 0) continue;
            InternalChildren[i].Arrange(new Rect(
                _shape.Left + index % _shape.Columns * _shape.Pitch,
                PackageLayout.Gap + index / _shape.Columns * _shape.RowHeight - _offset,
                CardWidth, PackageLayout.CardHeight(CardWidth)));
        }
        return final;
    }

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        if (args.Action is System.Collections.Specialized.NotifyCollectionChangedAction.Remove
            or System.Collections.Specialized.NotifyCollectionChangedAction.Replace
            or System.Collections.Specialized.NotifyCollectionChangedAction.Move && args.ItemUICount > 0)
            RemoveInternalChildRange(args.Position.Index, args.ItemUICount);
        InvalidateMeasure();
    }

    // ---- スクロール（縦だけ） ----

    public ScrollViewer? ScrollOwner { get; set; }
    public bool CanVerticallyScroll { get; set; }
    public bool CanHorizontallyScroll { get; set; }
    public double ExtentWidth => _view.Width;
    public double ExtentHeight => _extent;
    public double ViewportWidth => _view.Width;
    public double ViewportHeight => _view.Height;
    public double HorizontalOffset => 0;
    public double VerticalOffset => _offset;

    public void SetHorizontalOffset(double offset) { }

    public void SetVerticalOffset(double offset)
    {
        offset = double.IsNaN(offset) ? 0 : Math.Clamp(offset, 0, Math.Max(0, _extent - _view.Height));
        if (offset == _offset) return;
        _offset = offset;
        InvalidateMeasure();
    }

    public void LineUp() => SetVerticalOffset(_offset - 60);
    public void LineDown() => SetVerticalOffset(_offset + 60);
    public void PageUp() => SetVerticalOffset(_offset - _view.Height * 0.9);
    public void PageDown() => SetVerticalOffset(_offset + _view.Height * 0.9);
    public void MouseWheelUp() => SetVerticalOffset(_offset - 120);
    public void MouseWheelDown() => SetVerticalOffset(_offset + 120);
    public void LineLeft() { }
    public void LineRight() { }
    public void PageLeft() { }
    public void PageRight() { }
    public void MouseWheelLeft() { }
    public void MouseWheelRight() { }

    public Rect MakeVisible(Visual visual, Rect rectangle) => rectangle;
}
