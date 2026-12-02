using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using ZasDictWin.Mediator;
using ZasDictWin.Root;
using ZasDictWin.ViewModels;
using ZasDictWin.Views;

namespace ZasDictWin.Tests;

/// <summary>
/// 最大化した窓が作業領域にちょうど収まること。大きさは Windows と WindowChrome と WPF の 3 者で決まるので、
/// 本物の窓をつないであるモニタごとに最大化して測る。
/// </summary>
public class MaximizedBoundsTests
{
    [Theory]
    [InlineData(nameof(MainWindow))]
    [InlineData(nameof(FloatingWindow))]
    [InlineData(nameof(SettingsWindow))]
    public void MaximizedWindow_FillsExactlyTheWorkArea(string kind) => AppThread.Run(() =>
    {
        var services = new StubServices();
        var state = new MainViewModel(services.Settings, () => { });
        AppRoot.Initialize(new AppMediator(services, state, state.Layout));

        foreach (var work in WorkAreas())
        {
            Window window = kind switch
            {
                nameof(MainWindow) => new MainWindow(state),
                nameof(FloatingWindow) => new FloatingWindow(new DockFloat(new DockLeaf(99), new Rect(100, 100, 500, 400))),
                _ => new SettingsWindow(new SettingsViewModel(services.Settings, null, new Dictionary<string, string>(), false)),
            };
            window.ShowInTaskbar = false;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            try
            {
                window.Show();
                var hwnd = new WindowInteropHelper(window).Handle;
                SetWindowPos(hwnd, IntPtr.Zero, work.Left + 50, work.Top + 50, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
                GetWindowRect(hwnd, out var normal);

                window.WindowState = WindowState.Maximized;
                window.UpdateLayout();
                GetWindowRect(hwnd, out var maximized);
                Assert.Equal(work, maximized);

                // 窓の矩形だけ合って中身の割り付けがずれていないか（最大化中は外周の線が無く、中身が窓の端まで届く）。
                var content = (FrameworkElement)window.Content;
                var topLeft = content.PointToScreen(new Point(0, 0));
                var bottomRight = content.PointToScreen(new Point(content.ActualWidth, content.ActualHeight));
                Assert.Equal(0, topLeft.X - work.Left, 0.01);
                Assert.Equal(0, topLeft.Y - work.Top, 0.01);
                Assert.Equal(0, work.Right - bottomRight.X, 0.01);
                Assert.Equal(0, work.Bottom - bottomRight.Y, 0.01);

                // 画面の上端でもヘッダを掴め、最大化ボタンの上ではスナップレイアウトが出る。
                Assert.Equal(HTCLIENT, HitTest(hwnd, new Point((work.Left + work.Right) / 2, work.Top)));
                if (window.FindName("MaximizeRestoreButton") is FrameworkElement button)
                    Assert.Equal(HTMAXBUTTON, HitTest(hwnd, button.PointToScreen(new Point(button.ActualWidth / 2, button.ActualHeight / 2))));

                window.WindowState = WindowState.Normal;
                GetWindowRect(hwnd, out var restored);
                Assert.Equal(normal, restored);
                Assert.Equal(new Thickness(1), window.BorderThickness);
                Assert.Equal(HTTOP, HitTest(hwnd, new Point((restored.Left + restored.Right) / 2, restored.Top)));
            }
            finally
            {
                ((IUiHost)window).CloseFromRoot();
            }
        }
    });

    private static List<RECT> WorkAreas()
    {
        var areas = new List<RECT>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr monitor, IntPtr _, ref RECT _, IntPtr _) =>
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            GetMonitorInfoW(monitor, ref info);
            areas.Add(info.rcWork);
            return true;
        }, IntPtr.Zero);
        Assert.NotEmpty(areas);
        return areas;
    }

    private static int HitTest(IntPtr hwnd, Point screen)
        => (int)SendMessageW(hwnd, WM_NCHITTEST, IntPtr.Zero, ((int)screen.Y << 16) | ((int)screen.X & 0xFFFF));

    private const int WM_NCHITTEST = 0x0084;
    private const int HTCLIENT = 1;
    private const int HTMAXBUTTON = 9;
    private const int HTTOP = 12;
    private const uint SWP_NOSIZE = 0x1;
    private const uint SWP_NOZORDER = 0x4;
    private const uint SWP_NOACTIVATE = 0x10;

    private record struct RECT(int Left, int Top, int Right, int Bottom);

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, ref RECT rect, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfoW(IntPtr monitor, ref MONITORINFO info);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageW(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
