using System.Windows;
using System.Windows.Media;
using NovelKeeper.Models;
using NovelKeeper.Services;

namespace NovelKeeper.Views;

/// <summary>カードの絵の部分。画像は切り抜かずに全体を収め、余白には同じ画像をぼかして敷く。読み終わるまでは何も描かない</summary>
internal sealed class CardCover : FrameworkElement
{
    private const double Radius = 6;
    private static readonly Brush Shade = Frozen(Color.FromArgb(0x50, 0, 0, 0)); // 余白を少し暗くして、手前の絵を目立たせる

    public static readonly DependencyProperty GameProperty = DependencyProperty.Register(
        nameof(Game), typeof(Game), typeof(CardCover), new PropertyMetadata(null, (d, _) => ((CardCover)d).Reload()));

    private static readonly DependencyPropertyKey HasPictureKey = DependencyProperty.RegisterReadOnly(
        nameof(HasPicture), typeof(bool), typeof(CardCover), new PropertyMetadata(false));
    public static readonly DependencyProperty HasPictureProperty = HasPictureKey.DependencyProperty;

    private CardPicture? _picture;
    private (int EgsId, int Width) _shown;
    private CancellationTokenSource? _loading;

    public CardCover()
    {
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        Loaded += (_, _) => Reload();
        Unloaded += (_, _) => _loading?.Cancel(); // 画面から外れた分は、読むのをやめる
    }

    public Game? Game { get => (Game?)GetValue(GameProperty); set => SetValue(GameProperty, value); }

    /// <summary>絵を出しているか（出していなければ、作品名の枠を見せる）</summary>
    public bool HasPicture => (bool)GetValue(HasPictureProperty);

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        Reload();
    }

    /// <summary>今の作品と大きさに合う絵を出す。まだ読んでいなければ、読み始める</summary>
    public async void Reload()
    {
        _loading?.Cancel();
        _loading = null;
        if (Game?.EgsId is not int egsId) { Show(null, default); return; }
        if (ActualWidth <= 0 || !IsLoaded) return;

        var key = (egsId, CardImages.StepFor(ActualWidth * ScreenScale()));
        if (CardImages.TryGet(egsId, key.Item2, out var ready)) { Show(ready, key); return; }
        if (_shown.EgsId != egsId) Show(null, default); // 使い回した部品に、前の作品の絵を残さない

        var cts = _loading = new CancellationTokenSource();
        try
        {
            var picture = await CardImages.LoadAsync(egsId, key.Item2, cts.Token);
            if (!cts.IsCancellationRequested) Show(picture, key);
        }
        catch (OperationCanceledException) { /* 別の作品に変わった・画面から外れた */ }
        catch (Exception ex) { Log.Warn("カードの画像を出せなかった", ex); }
    }

    private void Show(CardPicture? picture, (int, int) key)
    {
        _shown = key;
        if (ReferenceEquals(_picture, picture)) return;
        _picture = picture;
        SetValue(HasPictureKey, picture != null);
        InvalidateVisual();
    }

    /// <summary>画面の倍率（Windows の拡大表示と、アプリの表示倍率）</summary>
    private double ScreenScale()
    {
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (Window.GetWindow(this) is { } window && window.IsAncestorOf(this) &&
            TransformToAncestor(window).TransformBounds(new Rect(0, 0, 1, 1)) is { Width: > 0 } unit) scale *= unit.Width;
        return scale;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_picture is not { } p || ActualWidth <= 0) return;
        dc.PushClip(new RectangleGeometry(new Rect(RenderSize), Radius, Radius));
        dc.DrawImage(p.Back, Fit(p.Front.PixelWidth, p.Front.PixelHeight, fill: true));
        dc.DrawRectangle(Shade, null, new Rect(RenderSize));
        dc.DrawImage(p.Front, Fit(p.Front.PixelWidth, p.Front.PixelHeight, fill: false));
        dc.Pop();
    }

    private Rect Fit(double w, double h, bool fill)
    {
        var (sx, sy) = (ActualWidth / w, ActualHeight / h);
        var s = fill ? Math.Max(sx, sy) : Math.Min(sx, sy);
        return new Rect((ActualWidth - w * s) / 2, (ActualHeight - h * s) / 2, w * s, h * s);
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
