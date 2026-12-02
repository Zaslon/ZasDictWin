using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ZasDictWin.Root;
using ZasDictWin.ViewModels;
using ZasDictWin.Views;

namespace ZasDictWin.Tests;

/// <summary>掴みの取っ手（枠の四隅・タブの見出し）に届いたマウスの入力が、どの Intent になるか。</summary>
public class DragGripTests
{
    public static TheoryData<bool> Grips => new() { true, false };

    private static void Run(bool area, Action<FrameworkElement, List<IntentKind>> body) => Sta.Run(() =>
    {
        var grip = new Border { Width = 50, Height = 50, Background = Brushes.Gray, DataContext = new IpaToolViewModel() };
        SetGrip(area, grip, true);
        var window = new Window
        {
            Content = grip, Width = 200, Height = 200, Left = -10000, Top = -10000,
            WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false,
        };
        var intents = new List<IntentKind>();
        window.AddIntentHandler((_, e) => intents.Add(e.Kind));
        window.Show();
        SetLeftButton(pressed: false);
        try { body(grip, intents); }
        finally { window.Close(); }
    });

    // WPF は左ボタンの状態を、スレッドごとのキー状態から読む。テスト中に利用者がボタンを押していると、
    // 掴んだ時点で PointerMoved が混ざる。変わるのはこのスレッドの状態だけで、利用者の操作には影響しない。
    private static void SetLeftButton(bool pressed)
    {
        var keys = new byte[256];
        if (pressed) keys[VK_LBUTTON] = 0x80;
        if (!SetKeyboardState(keys)) throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    private const int VK_LBUTTON = 0x01;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetKeyboardState(byte[] state);

    private static void SetGrip(bool area, FrameworkElement element, bool value)
    {
        if (area) AreaDrag.SetIsGrip(element, value);
        else OverlayDrag.SetIsGrip(element, value);
    }

    private static void Press(UIElement element, RoutedEvent routed)
        => element.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = routed });

    private static void Move(UIElement element)
        => element.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseMoveEvent });

    private static IntentKind Pressed(bool area) => area ? IntentKind.AreaGripPressed : IntentKind.TabGripPressed;

    [Theory, MemberData(nameof(Grips))]
    public void Release_IsNotReportedAsCancel(bool area) => Run(area, (grip, intents) =>
    {
        Press(grip, UIElement.MouseLeftButtonDownEvent);
        Assert.True(grip.IsMouseCaptured);
        Press(grip, UIElement.MouseLeftButtonUpEvent);

        Assert.False(grip.IsMouseCaptured);
        Assert.Equal(new[] { Pressed(area), IntentKind.PointerReleased }, intents);
    });

    [Theory, MemberData(nameof(Grips))]
    public void LosingCapture_IsReportedAsCancel(bool area) => Run(area, (grip, intents) =>
    {
        Press(grip, UIElement.MouseLeftButtonDownEvent);
        grip.ReleaseMouseCapture();

        Assert.Equal(new[] { Pressed(area), IntentKind.PointerCaptureLost }, intents);
    });

    [Theory, MemberData(nameof(Grips))]
    public void Move_IsReportedOnlyWhileGrippedWithTheButtonDown(bool area) => Run(area, (grip, intents) =>
    {
        SetLeftButton(pressed: true);
        // 窓のどこかがマウスを掴んでいないと、WPF は左ボタンを常に離した状態と答える。
        Mouse.Capture(Window.GetWindow(grip));
        Assert.Equal(MouseButtonState.Pressed, Mouse.LeftButton);
        Move(grip);
        Assert.Empty(intents);

        Press(grip, UIElement.MouseLeftButtonDownEvent);
        // 掴んだ時点でも WPF が移動を知らせてくることがある。確かめたいのは、この後の移動が届くこと。
        intents.Clear();
        Move(grip);
        Assert.Equal(new[] { IntentKind.PointerMoved }, intents);

        intents.Clear();
        SetLeftButton(pressed: false);
        Move(grip);
        Assert.Empty(intents);
    });

    [Theory, MemberData(nameof(Grips))]
    public void TurnedOff_RaisesNothing(bool area) => Run(area, (grip, intents) =>
    {
        SetGrip(area, grip, false);
        Press(grip, UIElement.MouseLeftButtonDownEvent);
        Press(grip, UIElement.MouseLeftButtonUpEvent);

        Assert.Empty(intents);
    });
}
