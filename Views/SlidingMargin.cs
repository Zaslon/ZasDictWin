using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace ZasDictWin.Views;

/// <summary>
/// 予告の着色を、余白（<see cref="Thickness"/>）の目標へ動かす。目標が null なら隠す。
/// 形（全体か、どの向きのどちら側か）が変わるときだけ滑らせ、同じ形のまま大きさが変わるとき
/// （角を引いて割る位置を動かしている間）はマウスに遅れないよう即座に合わせる。
/// 隠れていたところへ出すときはその場に置く。
/// </summary>
public static class SlidingMargin
{
    // Obsidian の予告の動きを録画から測って合わせた値。四辺とも同じ割合で、出だしと止まりの両方を緩める。
    private static readonly TimeSpan SlideDuration = TimeSpan.FromMilliseconds(100);
    private static readonly IEasingFunction SlideEase = new SineEase { EasingMode = EasingMode.EaseInOut };

    public static readonly DependencyProperty TargetProperty = DependencyProperty.RegisterAttached(
        "Target", typeof(object), typeof(SlidingMargin), new PropertyMetadata(null, OnTargetChanged));

    private static readonly DependencyProperty PendingProperty = DependencyProperty.RegisterAttached(
        "Pending", typeof(bool), typeof(SlidingMargin), new PropertyMetadata(false));

    private static readonly DependencyProperty SlideEndProperty = DependencyProperty.RegisterAttached(
        "SlideEnd", typeof(DateTime), typeof(SlidingMargin), new PropertyMetadata(DateTime.MinValue));

    // 前回の目標の形。いまの Margin は動いている途中の値で、切り替えの最中は削る辺が混ざるので比べられない。
    private static readonly DependencyProperty ShapeProperty = DependencyProperty.RegisterAttached(
        "Shape", typeof(int), typeof(SlidingMargin), new PropertyMetadata(0));

    public static object? GetTarget(DependencyObject d) => d.GetValue(TargetProperty);
    public static void SetTarget(DependencyObject d, object? value) => d.SetValue(TargetProperty, value);

    // 全体から半分へ移るとき、裁定側は「全体を消す」「半分を出す」を続けて出すので、目標は一瞬 null を通る。
    // その場で反映すると着色が消えて出直すだけになり滑らないため、描画の直前まで待って最後の目標だけを使う。
    private static void OnTargetChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element || (bool)element.GetValue(PendingProperty)) return;
        element.SetValue(PendingProperty, true);
        element.Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
        {
            element.SetValue(PendingProperty, false);
            Apply(element, GetTarget(element) as Thickness?);
        });
    }

    private static void Apply(FrameworkElement element, Thickness? target)
    {
        if (target is not { } to)
        {
            element.Visibility = Visibility.Collapsed;
            return;
        }

        var shown = element.Visibility == Visibility.Visible;
        var now = DateTime.UtcNow;
        TimeSpan duration;
        if (!shown || !SystemParameters.ClientAreaAnimation)
            duration = TimeSpan.Zero;
        else if ((int)element.GetValue(ShapeProperty) != Shape(to))
            duration = SlideDuration;
        else
            // 形が同じでも、形の切り替えを滑らせている途中なら残り時間で向け直す。即座に合わせると
            // 切り替えた直後のマウスの動きで、切り替えの動きそのものが打ち切られてしまう。
            duration = (DateTime)element.GetValue(SlideEndProperty) - now;
        element.SetValue(ShapeProperty, Shape(to));

        if (duration <= TimeSpan.Zero)
        {
            element.BeginAnimation(FrameworkElement.MarginProperty, null);
            element.Margin = to;
            element.Visibility = Visibility.Visible;
            return;
        }

        element.SetValue(SlideEndProperty, now + duration);
        // From を省くと、動いている途中の値から次の目標へ向かう（素早く行き来しても跳ばない）。
        var slide = new ThicknessAnimation(to, duration) { EasingFunction = SlideEase };
        element.BeginAnimation(FrameworkElement.MarginProperty, slide);
    }

    // どの辺を削っているか。全体なら 0、半分ならそれぞれの向き・側ごとに別の値になる。
    private static int Shape(Thickness t)
        => (t.Left > 0 ? 1 : 0) | (t.Top > 0 ? 2 : 0) | (t.Right > 0 ? 4 : 0) | (t.Bottom > 0 ? 8 : 0);
}
