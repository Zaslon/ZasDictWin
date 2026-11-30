using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ZasDictWin.Views;

namespace ZasDictWin.Tests;

/// <summary>
/// 最大化ボタンの割り込みを、Windows が使うのと同じ窓のメッセージで確かめる。
/// 当たり判定の InputHitTest は PresentationSource に載っていない要素を見えないものとして扱うので、
/// 画面に出さない本物の窓（HwndSource）にタイトル行を載せる。メッセージは同じスレッドから SendMessage で送り、同期で処理させる。
/// </summary>
public class SnapLayoutTests
{
    private const int WM_NCHITTEST = 0x0084;
    private const int WM_NCMOUSEMOVE = 0x00A0;
    private const int WM_NCLBUTTONDOWN = 0x00A1;
    private const int WM_NCLBUTTONUP = 0x00A2;
    private const int WM_NCLBUTTONDBLCLK = 0x00A3;
    private const int WM_MOUSEMOVE = 0x0200;
    private const int WM_NCMOUSELEAVE = 0x02A2;
    private const int HTCAPTION = 2;
    private const int HTMAXBUTTON = 9;

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    /// <summary>幅 200・高さ 30 のタイトル行。左から最大化ボタン（0〜40）、閉じるボタン（40〜80）、残りは地の色の余白。</summary>
    private sealed class Rig : IDisposable
    {
        public HwndSource Source { get; }
        public Grid Root { get; } = new() { Width = 200, Height = 30 };
        public Button Maximize { get; } = new() { Width = 40, Height = 30 };
        public Button Close { get; } = new() { Width = 40, Height = 30 };
        public int Clicks { get; private set; }

        public Rig()
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.White };
            row.Children.Add(Maximize);
            row.Children.Add(Close);
            Root.Children.Add(row);
            Maximize.Click += (_, _) => Clicks++;
            // WS_POPUP だけで WS_VISIBLE を付けないので、窓全体がクライアント領域で、画面には出ない。
            Source = new HwndSource(new HwndSourceParameters(nameof(SnapLayoutTests))
            {
                WindowStyle = unchecked((int)0x80000000),
                PositionX = 100,
                PositionY = 100,
                Width = 200,
                Height = 30,
            })
            { RootVisual = Root };
            Relayout();
            SnapLayout.Attach(Source, Maximize);
        }

        public void Relayout()
        {
            Root.Measure(new Size(200, 30));
            Root.Arrange(new Rect(0, 0, 200, 30));
            Root.UpdateLayout();
        }

        public CaptionButtonState State => SnapLayout.GetButtonState(Maximize);

        public int HitTest(double x, double y)
        {
            var screen = Root.PointToScreen(new Point(x, y));
            return (int)Send(WM_NCHITTEST, 0, ((int)screen.Y << 16) | ((int)screen.X & 0xFFFF));
        }

        public IntPtr Send(int msg, int wParam = 0, int lParam = 0) => SendMessage(Source.Handle, msg, wParam, lParam);

        public void Dispose() => Source.Dispose();
    }

    [Fact]
    public void HitTest_AnswersMaximizeButtonOnlyOverIt() => Sta.Run(() =>
    {
        using var rig = new Rig();
        Assert.Equal(HTMAXBUTTON, rig.HitTest(3, 15));
        Assert.Equal(HTMAXBUTTON, rig.HitTest(20, 15));
        Assert.Equal(HTMAXBUTTON, rig.HitTest(37, 15));
        Assert.NotEqual(HTMAXBUTTON, rig.HitTest(43, 15));   // 閉じるボタン
        Assert.NotEqual(HTMAXBUTTON, rig.HitTest(150, 15));  // タイトル行の余白
    });

    // 無効のボタンは押せないので、スナップレイアウトも出さず、下の要素（タイトル行）に任せる。
    [Fact]
    public void HitTest_NotOverADisabledButton() => Sta.Run(() =>
    {
        using var rig = new Rig();
        rig.Maximize.IsEnabled = false;
        rig.Relayout();
        Assert.NotEqual(HTMAXBUTTON, rig.HitTest(20, 15));
    });

    [Fact]
    public void HitTest_NotOverAHiddenButton() => Sta.Run(() =>
    {
        using var rig = new Rig();
        rig.Maximize.Visibility = Visibility.Collapsed;
        rig.Relayout();
        Assert.NotEqual(HTMAXBUTTON, rig.HitTest(20, 15));
    });

    // 確認ダイアログの層が窓を覆っている間は、ボタンを押せないのでボタンとして答えない。
    [Fact]
    public void HitTest_NotOverACoveredButton() => Sta.Run(() =>
    {
        using var rig = new Rig();
        rig.Root.Children.Add(new Border { Background = Brushes.Black });
        rig.Relayout();
        Assert.NotEqual(HTMAXBUTTON, rig.HitTest(20, 15));
    });

    [Fact]
    public void HoverThenLeave_ReturnsToNormal() => Sta.Run(() =>
    {
        using var rig = new Rig();
        rig.Send(WM_NCMOUSEMOVE, HTMAXBUTTON);
        Assert.Equal(CaptionButtonState.Hover, rig.State);
        rig.Send(WM_NCMOUSELEAVE);
        Assert.Equal(CaptionButtonState.Normal, rig.State);
    });

    // ボタンから窓の外へ一気に抜けると WM_NCMOUSEMOVE は来ない。乗ったときに頼んだ追跡が WM_NCMOUSELEAVE を届け、ホバーが残らない。
    // 画面に出ていないこの窓の上には本物のカーソルが無いので、Windows はすぐに離れたと知らせてくる。
    [Fact]
    public void Hover_AsksWindowsToReportTheLeave() => Sta.Run(() =>
    {
        using var rig = new Rig();
        rig.Send(WM_NCMOUSEMOVE, HTMAXBUTTON);
        Assert.Equal(CaptionButtonState.Hover, rig.State);
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.Equal(CaptionButtonState.Normal, rig.State);
    });

    [Fact]
    public void MovingIntoTheContentOrOtherFrameParts_ReturnsToNormal() => Sta.Run(() =>
    {
        using var rig = new Rig();
        rig.Send(WM_NCMOUSEMOVE, HTMAXBUTTON);
        rig.Send(WM_MOUSEMOVE);
        Assert.Equal(CaptionButtonState.Normal, rig.State);

        rig.Send(WM_NCMOUSEMOVE, HTMAXBUTTON);
        rig.Send(WM_NCMOUSEMOVE, HTCAPTION);
        Assert.Equal(CaptionButtonState.Normal, rig.State);
    });

    [Fact]
    public void PressAndRelease_ClicksOnceOnRelease() => Sta.Run(() =>
    {
        using var rig = new Rig();
        rig.Send(WM_NCMOUSEMOVE, HTMAXBUTTON);
        rig.Send(WM_NCLBUTTONDOWN, HTMAXBUTTON);
        Assert.Equal(CaptionButtonState.Pressed, rig.State);
        Assert.Equal(0, rig.Clicks);

        rig.Send(WM_NCLBUTTONUP, HTMAXBUTTON);
        Assert.Equal(1, rig.Clicks);
        Assert.Equal(CaptionButtonState.Hover, rig.State);
    });

    // 押したまま動かしても、ボタンの上にいる間は押下のまま。
    [Fact]
    public void MovingWhilePressedOverTheButton_KeepsPressed() => Sta.Run(() =>
    {
        using var rig = new Rig();
        rig.Send(WM_NCMOUSEMOVE, HTMAXBUTTON);
        rig.Send(WM_NCLBUTTONDOWN, HTMAXBUTTON);
        rig.Send(WM_NCMOUSEMOVE, HTMAXBUTTON);
        Assert.Equal(CaptionButtonState.Pressed, rig.State);
    });

    // 押してからボタンを離れたら、戻って離しても押したことにならない。
    [Fact]
    public void LeavingWhilePressed_CancelsTheClick() => Sta.Run(() =>
    {
        using var rig = new Rig();
        rig.Send(WM_NCMOUSEMOVE, HTMAXBUTTON);
        rig.Send(WM_NCLBUTTONDOWN, HTMAXBUTTON);
        rig.Send(WM_NCMOUSELEAVE);
        rig.Send(WM_NCMOUSEMOVE, HTMAXBUTTON);
        rig.Send(WM_NCLBUTTONUP, HTMAXBUTTON);
        Assert.Equal(0, rig.Clicks);
    });

    // 別の場所で押してボタンの上で離しただけでは押したことにならない。
    [Fact]
    public void ReleaseWithoutPress_DoesNotClick() => Sta.Run(() =>
    {
        using var rig = new Rig();
        rig.Send(WM_NCMOUSEMOVE, HTMAXBUTTON);
        rig.Send(WM_NCLBUTTONUP, HTMAXBUTTON);
        Assert.Equal(0, rig.Clicks);
    });

    // 最大化ボタンの上では、マウスで IsMouseOver・IsPressed が立たない。ButtonState のホバー・押下が、
    // 隣の最小化ボタン（IconButton）のマウスでのホバー・押下と同じ塗りになることを、IconButton の側のトリガーと突き合わせる。
    [Theory]
    [InlineData(CaptionButtonState.Hover, "IsMouseOver")]
    [InlineData(CaptionButtonState.Pressed, "IsPressed")]
    public void MaximizeButtonState_PaintsLikeTheMouseOnOtherCaptionButtons(CaptionButtonState state, string mouseProperty) => AppThread.Run(() =>
    {
        var button = new Button { Style = (Style)Application.Current.FindResource("MaximizeIconButton") };
        SnapLayout.SetButtonState(button, state);
        var expected = MouseSetters((Style)Application.Current.FindResource("IconButton"), mouseProperty);
        Assert.NotEmpty(expected);
        foreach (var (property, value) in expected)
            Assert.Equal((property.Name, Paint(button, value)), (property.Name, Paint(button, button.GetValue(property))));
    });

    /// <summary>スタイルとその元のスタイルで、マウスのトリガーが立ったときに効く値。後のスタイル・後のトリガーが勝つ。</summary>
    private static Dictionary<DependencyProperty, object> MouseSetters(Style style, string mouseProperty)
    {
        var chain = new List<Style>();
        for (var s = style; s is not null; s = s.BasedOn) chain.Insert(0, s);
        var values = new Dictionary<DependencyProperty, object>();
        var triggers = chain.SelectMany(s => s.Triggers).OfType<Trigger>()
            .Where(t => t.Property.Name == mouseProperty && Equals(t.Value, true));
        foreach (var setter in triggers.SelectMany(t => t.Setters).OfType<Setter>())
            values[setter.Property] = setter.Value;
        return values;
    }

    private static string Paint(FrameworkElement element, object value)
        => (value is DynamicResourceExtension dynamic ? element.FindResource(dynamic.ResourceKey) : value)?.ToString() ?? "null";

    // ダブルクリックは 2 度の押下と同じく 2 回の Click になり、WM_NCLBUTTONDBLCLK そのものでは押したことにならない。
    [Fact]
    public void DoubleClick_ClicksOncePerRelease() => Sta.Run(() =>
    {
        using var rig = new Rig();
        rig.Send(WM_NCMOUSEMOVE, HTMAXBUTTON);
        rig.Send(WM_NCLBUTTONDOWN, HTMAXBUTTON);
        rig.Send(WM_NCLBUTTONUP, HTMAXBUTTON);
        rig.Send(WM_NCLBUTTONDBLCLK, HTMAXBUTTON);
        Assert.Equal(1, rig.Clicks);
        Assert.Equal(CaptionButtonState.Pressed, rig.State);
        rig.Send(WM_NCLBUTTONUP, HTMAXBUTTON);
        Assert.Equal(2, rig.Clicks);
    });
}
