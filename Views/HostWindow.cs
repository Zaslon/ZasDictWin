using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using ZasDictWin.Resources;
using ZasDictWin.Root;

namespace ZasDictWin.Views;

/// <summary>
/// Root の子（IUiHost）になる窓の共通部分。標準の枠を持たない窓の操作（移動・最大化・閉じる）と、
/// 利用者の閉じる操作を根の裁定に回す受け渡しを持つ。
/// </summary>
public abstract class HostWindow : Window, IUiHost
{
    /// <summary>根の裁定で閉じるところか。利用者の閉じる操作はいったん止めて裁定に回す
    /// （未保存の確認や、中のタブの始末があるため）。</summary>
    private bool _closingFromRoot;

    /// <summary>自分の OnClosing から閉じたい合図を上げている最中か。</summary>
    private bool _requestingClose;

    protected HostWindow()
    {
        PreviewMouseWheel += OnPreviewMouseWheel;

        // 一覧（DropDown / MenuButton）は窓の最上段の AdornerDecorator に描かれ、中身の木（Root）の外にある。
        // そこから上がる Intent も拾えるよう、受け口は窓そのものにする。
        AppRoot.Current.Attach(this, this);
        Closed += (_, _) => AppRoot.Current.Detach(this);
    }

    // ---- IUiHost ----------------------------------------------------------------

    public virtual Guid HostId { get; } = Guid.NewGuid();

    public abstract HostRole Role { get; }

    public bool IsActiveHost => IsActive;

    public void CloseFromRoot()
    {
        _closingFromRoot = true;
        // 合図の裁定が同期で閉じると決めた場合は、進行中の Close をそのまま通す
        // （Closing の最中に Close() を呼ぶと WPF が InvalidOperationException を投げる）。
        if (!_requestingClose) Close();
    }

    public void FocusFromRoot() => Activate();

    public bool TryHitLeaf(Point screen, out int leafId, out Size leafSize, out Point leafLocal, out double tabStripHeight, out int tabSlot)
        => WindowHitTest.TryHitLeaf(this, screen, out leafId, out leafSize, out leafLocal, out tabStripHeight, out tabSlot);

    public bool ContainsScreenPoint(Point screen) => WindowHitTest.Contains(this, screen);

    // ---- 窓の枠の操作 -------------------------------------------------------------

    /// <summary>最大化ボタン。最大化の切り替えを持たない窓は null。</summary>
    protected virtual Button? MaximizeButton => null;

    /// <summary>閉じたいという合図を上げる。閉じてよいかは根が決め、閉じるときは CloseFromRoot で戻ってくる。</summary>
    protected virtual void RequestClose() => this.RaiseIntent(IntentKind.WindowCloseRequested);

    // 標準の枠が無いので、ヘッダの余白（ボタンの無い部分）をドラッグでの移動とダブルクリックでの
    // 最大化トグルに使う。ボタンは ButtonBase が MouseLeftButtonDown を Handled 済みにするので、
    // ここまでは届かず衝突しない。
    protected void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && MaximizeButton is not null)
        {
            ToggleMaximizeRestore();
            return;
        }
        if (WindowState == WindowState.Maximized && !RestoreUnderDraggingCursor(e.GetPosition(this))) return;
        DragMove();
    }

    /// <summary>最大化中に掴んだ窓を、動かし始めたところで元の大きさに戻し、カーソルの下へ置く。
    /// 動かさずに離したら何もせず false。</summary>
    // 最大化した窓をドラッグで戻すのは Windows の仕事だが、標準の枠（WS_CAPTION）の無い窓には働かない。
    private bool RestoreUnderDraggingCursor(Point grip)
    {
        var start = PointToScreen(grip);
        // 押しただけで戻すと、ダブルクリックの 1 度目で戻り、2 度目でまた最大化してしまう。
        if (!DragDetect(new WindowInteropHelper(this).Handle, new POINT { X = (int)start.X, Y = (int)start.Y })) return false;

        GetCursorPos(out var now);
        var cursor = PresentationSource.FromVisual(this)!.CompositionTarget!.TransformFromDevice.Transform(new Point(now.X, now.Y));
        // 最大化中に入れた Left・Top は元に戻したときの位置になる。戻してから入れると、前の位置に一瞬出る。
        Left = cursor.X - RestoreBounds.Width * grip.X / ActualWidth;
        Top = cursor.Y - grip.Y;
        WindowState = WindowState.Normal;
        // 戻している間にボタンが離されていると、DragMove が例外を投げる。
        return Mouse.LeftButton == MouseButtonState.Pressed;
    }

    protected void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    protected void MaximizeRestore_Click(object sender, RoutedEventArgs e) => ToggleMaximizeRestore();

    protected void Close_Click(object sender, RoutedEventArgs e) => RequestClose();

    private void ToggleMaximizeRestore()
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    protected void UpdateMaximizeRestoreIcon()
    {
        if (MaximizeButton is not { } button) return;
        var maximized = WindowState == WindowState.Maximized;
        var label = maximized ? Strings.Common_Restore : Strings.Common_Maximize;
        button.Content = FindResource(maximized ? "Icon_filter_none" : "Icon_crop_square");
        button.ToolTip = label;
        AutomationProperties.SetName(button, label);
    }

    // 文字サイズ倍率はアプリ全体で 1 つなので、どの窓で回しても同じ値を動かす。
    // Preview（＝ウィンドウが最初に見る段）で拾って畳むので、
    // ホイールを食う一覧・本文（ScrollViewer や選択できる本文）の上でも同じように効く。
    // ブラウザのタブ（WebView2）は別 HWND なのでここには届かず、WebView2 自身の拡大縮小が働く。
    private void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control || e.Delta == 0) return;
        // 目盛りの大きさ（Delta）は機種差があるので、向きだけを見て 1 段ずつ動かす。
        this.RaiseIntent(IntentKind.ZoomFontRequested, Math.Sign(e.Delta));
        e.Handled = true;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        // 最大化ボタンの無い窓も、Win+↑ や画面の上端へのドラッグで最大化できる。
        MaximizedBounds.Attach(source);
        // 後から足した手続きほど先に呼ばれる。MaximizedBounds は最大化中の WM_NCHITTEST にすべて答えるので、SnapLayout を後に足す。
        if (MaximizeButton is { } button) SnapLayout.Attach(source, button);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_closingFromRoot)
        {
            e.Cancel = true;
            _requestingClose = true;
            try { RequestClose(); }
            finally { _requestingClose = false; }
            if (!_closingFromRoot) return;
            e.Cancel = false;
        }
        base.OnClosing(e);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DragDetect(IntPtr hwnd, POINT point);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT point);
}
