using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace ZasDictWin.Views;

/// <summary>
/// Panel で塗る器に付け、中の部品が DynamicResource で引く RowHover を段階 1 の面の上の値（RowHoverOnPanelColor）に差し替える。
/// 面と同じ色になってホバーが見えなくなるのを防ぐ（tokens.md の color-hover-background）。
/// Style.Resources に置いたブラシは同じスタイルの器すべてで 1 つを共有し、中の DynamicResource が配色の切り替えに追随しない。
/// そのため器ごとにブラシを作り、色は器の上の DynamicResource から Binding で受ける。
/// </summary>
public static class PanelHover
{
    public static readonly DependencyProperty IsOnProperty = DependencyProperty.RegisterAttached(
        "IsOn", typeof(bool), typeof(PanelHover), new PropertyMetadata(false, OnIsOnChanged));

    private static readonly DependencyProperty ColorProperty = DependencyProperty.RegisterAttached(
        "Color", typeof(Color), typeof(PanelHover), new PropertyMetadata(Colors.Transparent));

    public static bool GetIsOn(DependencyObject d) => (bool)d.GetValue(IsOnProperty);
    public static void SetIsOn(DependencyObject d, bool value) => d.SetValue(IsOnProperty, value);

    private static void OnIsOnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe) return;
        if (e.NewValue is not true)
        {
            fe.Resources.Remove("RowHover");
            fe.ClearValue(ColorProperty);
            return;
        }
        fe.SetResourceReference(ColorProperty, "RowHoverOnPanelColor");
        var brush = new SolidColorBrush();
        BindingOperations.SetBinding(brush, SolidColorBrush.ColorProperty, new Binding { Source = fe, Path = new PropertyPath(ColorProperty) });
        fe.Resources["RowHover"] = brush;
    }
}
