using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace ZasDictWin.Views;

/// <summary>
/// 最大化した窓を、行き先のモニタの作業領域にちょうど合わせる。
/// WindowStyle="None" で大きさを変えられる窓を、Windows はモニタ全体より枠の太さだけ四方に大きく最大化する。
/// 標準の窓なら枠が画面の外に隠れるだけだが、WindowChrome は枠の所まで中身を描かせるので、中身の端が欠け、下端はタスクバーに隠れる。
/// 最大化中は、窓の縁の大きさを変える帯も中身として扱う。
/// </summary>
public static class MaximizedBounds
{
    private const int WM_WINDOWPOSCHANGING = 0x0046;
    private const int WM_NCHITTEST = 0x0084;
    private const int HTCLIENT = 1;
    private const uint SWP_NOSIZE = 0x1;
    private const uint SWP_NOMOVE = 0x2;
    private const uint MONITOR_DEFAULTTONEAREST = 2;

    public static void Attach(HwndSource source) => source.AddHook(WndProc);

    // WM_GETMINMAXINFO では直さない。ptMaxSize はプライマリモニタでの大きさとして扱われ、
    // それより大きい別のモニタでは Windows が差を足し直すため、作業領域を答えてもはみ出す。
    private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg is not (WM_WINDOWPOSCHANGING or WM_NCHITTEST) || !IsZoomed(hwnd)) return IntPtr.Zero;

        // WindowChrome は最大化中も縁を大きさを変える帯と答え、画面の上端に当てたカーソルの入力がヘッダに届かない。
        if (msg == WM_NCHITTEST)
        {
            handled = true;
            return HTCLIENT;
        }

        var pos = Marshal.PtrToStructure<WINDOWPOS>(lParam);
        if ((pos.flags & (SWP_NOSIZE | SWP_NOMOVE)) != 0) return IntPtr.Zero;

        // 別のモニタへ移る途中では窓はまだ元のモニタにあるので、窓ではなく行き先の矩形から引く。
        var target = new RECT { Left = pos.x, Top = pos.y, Right = pos.x + pos.cx, Bottom = pos.y + pos.cy };
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfoW(MonitorFromRect(ref target, MONITOR_DEFAULTTONEAREST), ref info)) return IntPtr.Zero;

        pos.x = info.rcWork.Left;
        pos.y = info.rcWork.Top;
        pos.cx = info.rcWork.Right - info.rcWork.Left;
        pos.cy = info.rcWork.Bottom - info.rcWork.Top;
        Marshal.StructureToPtr(pos, lParam, false);
        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPOS
    {
        public IntPtr hwnd;
        public IntPtr hwndInsertAfter;
        public int x;
        public int y;
        public int cx;
        public int cy;
        public uint flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromRect(ref RECT rect, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(IntPtr monitor, ref MONITORINFO info);
}
