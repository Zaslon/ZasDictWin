using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace ZasDictWin.Views;

/// <summary>
/// 高コントラストの間、ホバー中の部品に太さ 2 の枠を重ねる（ZasDesignSystem tokens.md「高コントラストモード」：ホバーは枠線を太くする）。
/// 高コントラストではホバーの面（RowHover・ButtonHover）が地と同じ色になり、面の色ではホバーを示せない。
/// 部品の BorderThickness を太くすると中身が押されて動くため、枠は AdornerLayer に描き、部品の大きさは変えない。
/// ホバーを持つ部品のスタイルで <c>v:HoverRing.IsOn</c> を立てる。
/// </summary>
public static class HoverRing
{
    public const double Thickness = 2;

    public static readonly DependencyProperty IsOnProperty = DependencyProperty.RegisterAttached(
        "IsOn", typeof(bool), typeof(HoverRing), new PropertyMetadata(false, OnIsOnChanged));

    private static readonly DependencyProperty AdornerProperty = DependencyProperty.RegisterAttached(
        "Adorner", typeof(RingAdorner), typeof(HoverRing));

    public static bool GetIsOn(DependencyObject d) => (bool)d.GetValue(IsOnProperty);
    public static void SetIsOn(DependencyObject d, bool value) => d.SetValue(IsOnProperty, value);

    private static readonly DependencyPropertyDescriptor CaptionState =
        DependencyPropertyDescriptor.FromProperty(SnapLayout.ButtonStateProperty, typeof(FrameworkElement));

    private static void OnIsOnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe) return;
        if (e.NewValue is true)
        {
            fe.MouseEnter += OnChanged;
            fe.MouseLeave += OnChanged;
            fe.IsEnabledChanged += OnEnabledChanged;
            fe.Unloaded += OnUnloaded;
            // 最大化ボタンはスナップレイアウトのため IsMouseOver が立たず、ホバーを SnapLayout.ButtonState で受ける。
            CaptionState.AddValueChanged(fe, OnChanged);
        }
        else
        {
            fe.MouseEnter -= OnChanged;
            fe.MouseLeave -= OnChanged;
            fe.IsEnabledChanged -= OnEnabledChanged;
            fe.Unloaded -= OnUnloaded;
            CaptionState.RemoveValueChanged(fe, OnChanged);
            Hide(fe);
        }
    }

    private static void OnChanged(object? sender, EventArgs e) { if (sender is FrameworkElement fe) Update(fe); }
    private static void OnEnabledChanged(object sender, DependencyPropertyChangedEventArgs e) => Update((FrameworkElement)sender);
    private static void OnUnloaded(object sender, RoutedEventArgs e) => Hide((FrameworkElement)sender);

    /// <summary>いま枠を出すべきか。テストからも使う。</summary>
    internal static bool ShouldShow(FrameworkElement fe)
        => ContrastState.Instance.IsHigh && fe.IsEnabled
           && (fe.IsMouseOver || SnapLayout.GetButtonState(fe) != CaptionButtonState.Normal);

    private static void Update(FrameworkElement fe)
    {
        if (ShouldShow(fe)) Show(fe);
        else Hide(fe);
    }

    private static void Show(FrameworkElement fe)
    {
        if (fe.GetValue(AdornerProperty) is RingAdorner shown) { shown.InvalidateVisual(); return; }
        if (AdornerLayer.GetAdornerLayer(fe) is not { } layer) return;
        var ring = new RingAdorner(fe);
        layer.Add(ring);
        fe.SetValue(AdornerProperty, ring);
    }

    private static void Hide(FrameworkElement fe)
    {
        if (fe.GetValue(AdornerProperty) is not RingAdorner ring) return;
        AdornerLayer.GetAdornerLayer(fe)?.Remove(ring);
        fe.ClearValue(AdornerProperty);
    }

    /// <summary>部品の角の形。部品自身か、テンプレートの根の SquircleBorder・Border の角に合わせる。</summary>
    internal static CornerRadius CornerOf(DependencyObject element)
    {
        switch (element)
        {
            case SquircleBorder s: return s.CornerRadius;
            case Border b: return b.CornerRadius;
        }
        for (DependencyObject? d = element; d is not null && VisualTreeHelper.GetChildrenCount(d) > 0;)
        {
            d = VisualTreeHelper.GetChild(d, 0);
            switch (d)
            {
                case SquircleBorder s: return s.CornerRadius;
                case Border b: return b.CornerRadius;
            }
        }
        return default;
    }

    private sealed class RingAdorner : Adorner
    {
        public RingAdorner(UIElement adorned) : base(adorned) => IsHitTestVisible = false;

        protected override void OnRender(DrawingContext dc)
        {
            var rect = new Rect(AdornedElement.RenderSize);
            if (rect.Width <= 0 || rect.Height <= 0) return;
            // 枠は部品の文字色で描く。選択中や塗りの部品では文字が地の色になり、図の色の面の上でも枠が見える。
            if (TextElement.GetForeground(AdornedElement) is not { } brush) return;
            var t = new System.Windows.Thickness(Thickness);
            dc.DrawGeometry(null, new Pen(brush, Thickness), SquircleBorder.Stroke(rect, CornerOf(AdornedElement), t));
        }
    }
}
