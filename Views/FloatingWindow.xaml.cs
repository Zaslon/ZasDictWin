using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ZasDictWin.Root;
using ZasDictWin.ViewModels;

namespace ZasDictWin.Views;

/// <summary>
/// 本体の窓から持ち出したタブを入れる独立ウィンドウ。中身は本体と同じ割り付けなので、
/// この窓のタブも掴んで本体へ運び戻せる（<see cref="OverlayDrag"/>）。
/// 窓の開け閉めは根の裁定（HostCommand）で行い、ここは位置・大きさの適用と、本体と同じ入力を Intent にして上げるだけ。
/// </summary>
public partial class FloatingWindow : HostWindow
{
    /// <summary>窓の端がこれだけ画面に残るように置き直す。画面構成が変わっても掴めなくならないように。</summary>
    private const double MinVisible = 80;

    private readonly DockFloat _host;

    public FloatingWindow(DockFloat host)
    {
        InitializeComponent();
        _host = host;
        DataContext = host;
        ApplyBounds();

        LocationChanged += (_, _) => RaiseBounds();
        SizeChanged += (_, _) => RaiseBounds();
        PreviewKeyDown += OnPreviewKeyDown;
        StateChanged += (_, _) => UpdateMaximizeRestoreIcon();
        UpdateMaximizeRestoreIcon();
    }

    public override Guid HostId => _host.Id;

    public override HostRole Role => HostRole.Floating;

    protected override Button MaximizeButton => MaximizeRestoreButton;

    // ---- 描画パラメータの適用 -------------------------------------------------------

    private void ApplyBounds()
    {
        var bounds = _host.Bounds;
        Width = Math.Max(bounds.Width, MinWidth);
        Height = Math.Max(bounds.Height, MinHeight);

        // 位置を決めていない窓（メニューから開いたツールなど）は本体の中央に出す。
        if (double.IsNaN(bounds.X) || double.IsNaN(bounds.Y))
        {
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            return;
        }

        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = Math.Clamp(bounds.X,
            SystemParameters.VirtualScreenLeft - Width + MinVisible,
            SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - MinVisible);
        Top = Math.Clamp(bounds.Y,
            SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - MinVisible);
    }

    // ---- 入力 → Intent -----------------------------------------------------------

    // 最大化・最小化中の値は画面いっぱい（あるいは無意味な位置）なので、通常時だけ知らせる。
    private void RaiseBounds()
    {
        if (WindowState != WindowState.Normal) return;
        this.RaiseIntent(IntentKind.WindowBoundsChanged, new Rect(Left, Top, Width, Height));
    }

    // Esc の行き先は根が決める（この窓ではその窓に出ているタブを閉じる）。
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        this.RaiseIntent(IntentKind.CancelRequested);
        e.Handled = true;
    }
}
