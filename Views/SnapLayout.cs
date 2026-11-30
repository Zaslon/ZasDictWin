using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace ZasDictWin.Views;

/// <summary>窓の最大化ボタンの見た目の状態。<see cref="SnapLayout"/> が非クライアントのメッセージから決める。</summary>
public enum CaptionButtonState { Normal, Hover, Pressed }

/// <summary>
/// 自前の最大化ボタンに乗せたときに、Windows 11 のスナップレイアウトを出す。
/// Windows は WM_NCHITTEST に HTMAXBUTTON と答えた場所を最大化ボタンとみなして一覧を出すので、ボタンの上ではそう答える。
/// その場所は非クライアント領域になり、WPF にマウスの入力が届かない（Click・IsMouseOver・IsPressed・ToolTip が動かない）。
/// そこでホバーと押下は非クライアントのメッセージから <see cref="ButtonStateProperty"/> に起こし（スタイルのトリガーが読む）、
/// 離したときにボタンの Click を上げる。キーボードと UI オートメーションは、Button の Click をそのまま通る。
/// </summary>
public sealed class SnapLayout
{
    private const int WM_SETCURSOR = 0x0020;
    private const int WM_NCHITTEST = 0x0084;
    private const int WM_NCMOUSEMOVE = 0x00A0;
    private const int WM_NCLBUTTONDOWN = 0x00A1;
    private const int WM_NCLBUTTONUP = 0x00A2;
    private const int WM_NCLBUTTONDBLCLK = 0x00A3;
    private const int WM_MOUSEMOVE = 0x0200;
    private const int WM_NCMOUSELEAVE = 0x02A2;
    private const int HTMAXBUTTON = 9;
    private const uint TME_LEAVE = 0x2;
    private const uint TME_NONCLIENT = 0x10;
    private const int IDC_HAND = 32649;

    public static readonly DependencyProperty ButtonStateProperty = DependencyProperty.RegisterAttached(
        "ButtonState", typeof(CaptionButtonState), typeof(SnapLayout), new PropertyMetadata(CaptionButtonState.Normal));

    public static CaptionButtonState GetButtonState(DependencyObject element) => (CaptionButtonState)element.GetValue(ButtonStateProperty);

    public static void SetButtonState(DependencyObject element, CaptionButtonState value) => element.SetValue(ButtonStateProperty, value);

    private readonly HwndSource _source;
    private readonly ButtonBase _button;

    private SnapLayout(HwndSource source, ButtonBase button)
    {
        _source = source;
        _button = button;
    }

    /// <summary>
    /// 窓の手続きに割り込む。WindowChrome も WM_NCHITTEST に答えて止めてしまい、後から足した手続きほど先に呼ばれるので、
    /// 窓では WindowChrome が割り込む base.OnSourceInitialized の後に呼ぶ。
    /// </summary>
    public static void Attach(HwndSource source, ButtonBase button) => source.AddHook(new SnapLayout(source, button).WndProc);

    private CaptionButtonState State
    {
        get => GetButtonState(_button);
        set => SetButtonState(_button, value);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_NCHITTEST when IsOverButton(lParam):
                handled = true;
                return HTMAXBUTTON;

            // WPF は非クライアント領域のカーソルを決めず、DefWindowProc は矢印にする。他のボタンと同じ手の形にそろえる。
            case WM_SETCURSOR when (lParam & 0xFFFF) == HTMAXBUTTON:
                SetCursor(LoadCursorW(IntPtr.Zero, IDC_HAND));
                handled = true;
                return 1;

            case WM_NCMOUSEMOVE when wParam == HTMAXBUTTON:
                if (State == CaptionButtonState.Normal) Hover(hwnd);
                break;

            case WM_NCMOUSEMOVE or WM_NCMOUSELEAVE or WM_MOUSEMOVE:
                State = CaptionButtonState.Normal;
                break;

            // DefWindowProc に渡すと、旧来の最大化ボタンを描いて押し込み、離したときに自分で最大化する。
            // ダブルクリックの 2 度目の押下は WM_NCLBUTTONDBLCLK で来るので、押下として受ける（Button と同じく 2 度目の Click になる）。
            case WM_NCLBUTTONDOWN or WM_NCLBUTTONDBLCLK when wParam == HTMAXBUTTON:
                State = CaptionButtonState.Pressed;
                handled = true;
                break;

            // 押してから離すまでボタンの上にいたときだけ押したことにする。途中で離れると Normal に戻っている。
            case WM_NCLBUTTONUP when wParam == HTMAXBUTTON:
                if (State == CaptionButtonState.Pressed)
                {
                    Hover(hwnd);
                    _button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, _button));
                }
                handled = true;
                break;
        }
        return IntPtr.Zero;
    }

    /// <summary>いちばん上にある有効な要素で判定するので、隠れた・無効の・上に何か（確認ダイアログの層など）が重なったボタンには当たらない。
    /// 画面の DPI と UI 倍率（根の LayoutTransform）は PointFromScreen と InputHitTest が勘定に入れる。</summary>
    private bool IsOverButton(IntPtr lParam)
    {
        if (_source.RootVisual is not UIElement root) return false;
        var point = root.PointFromScreen(new Point((short)(lParam & 0xFFFF), (short)((lParam >> 16) & 0xFFFF)));
        return !OnResizeBorder(root, point) && root.InputHitTest(point) is Visual hit && _button.IsAncestorOf(hit);
    }

    // WindowChrome は窓の縁の帯を、上に何があっても大きさを変えるつまみにする。ボタンが帯に掛かる所はつまみのまま残す。
    private static bool OnResizeBorder(UIElement root, Point point)
    {
        if (root is not Window window || WindowChrome.GetWindowChrome(window) is not { } chrome) return false;
        var edge = chrome.ResizeBorderThickness;
        return point.X < edge.Left || point.Y < edge.Top
            || point.X >= window.ActualWidth - edge.Right || point.Y >= window.ActualHeight - edge.Bottom;
    }

    private void Hover(IntPtr hwnd)
    {
        // ボタンから窓の外へ一気に抜けると WM_NCMOUSEMOVE は来ないので、離れたことを WM_NCMOUSELEAVE で知らせてもらう。
        // この頼みは 1 度知らせると切れるので、乗るたびに頼み直す。
        var track = new TRACKMOUSEEVENT
        {
            cbSize = Marshal.SizeOf<TRACKMOUSEEVENT>(),
            dwFlags = TME_LEAVE | TME_NONCLIENT,
            hwndTrack = hwnd,
        };
        TrackMouseEvent(ref track);
        State = CaptionButtonState.Hover;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TRACKMOUSEEVENT
    {
        public int cbSize;
        public uint dwFlags;
        public IntPtr hwndTrack;
        public uint dwHoverTime;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TrackMouseEvent(ref TRACKMOUSEEVENT eventTrack);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadCursorW(IntPtr instance, IntPtr cursorName);

    [DllImport("user32.dll")]
    private static extern IntPtr SetCursor(IntPtr cursor);
}
