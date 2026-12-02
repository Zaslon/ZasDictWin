using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ZasDictWin.Tests;

/// <summary>
/// 窓を Windows には表示中として扱わせたまま、画面には描かせず、最前面も奪わせない。矩形・割り付け・当たり判定は本物のまま測れる。
/// 失敗を目で追いたいときは <see cref="AppThread"/> の HideWindows の呼び出しを一時的に外す。
/// </summary>
internal static class HiddenWindow
{
    public static readonly DependencyProperty IsHiddenProperty = DependencyProperty.RegisterAttached(
        "IsHidden", typeof(bool), typeof(HiddenWindow), new PropertyMetadata(false, OnIsHiddenChanged));

    // HWND ができてから表示されるまでの間に掛けないと、一瞬描かれる。
    private static void OnIsHiddenChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((Window)d).SourceInitialized += (sender, _) =>
        {
            var hwnd = new WindowInteropHelper((Window)sender!).Handle;
            var on = 1;
            Marshal.ThrowExceptionForHR(DwmSetWindowAttribute(hwnd, DWMWA_CLOAK, ref on, sizeof(int)));
            // 見えない窓が最前面を奪うと、テスト中に打った文字がそこへ入る。
            // ShowActivated = false は最初の表示にしか効かず、最大化が窓を活性化するのを止められない。
            SetWindowLongW(hwnd, GWL_EXSTYLE, GetWindowLongW(hwnd, GWL_EXSTYLE) | WS_EX_NOACTIVATE);
        };

    private const int DWMWA_CLOAK = 13;
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern int GetWindowLongW(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLongW(IntPtr hwnd, int index, int value);
}
