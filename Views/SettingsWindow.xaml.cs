using System.Windows.Controls;
using System.Windows.Input;
using ZasDictWin.Root;
using ZasDictWin.ViewModels;

namespace ZasDictWin.Views;

/// <summary>
/// 設定ポップアップ。中身はタブ束に混ぜず中央モーダルとして 1 枚だけ出す方針は変わらないが、
/// 器は本体（MainWindow）とは別の独立ウィンドウにしてある。閉じ方（キャンセル・適用・×・Esc）は
/// すべて Intent にして根へ上げ、実際に閉じるのは根の裁定（CloseFromRoot）。
/// </summary>
public partial class SettingsWindow : HostWindow
{
    public SettingsWindow(SettingsViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        PreviewKeyDown += OnPreviewKeyDown;
    }

    public override HostRole Role => HostRole.Settings;

    // ---- 入力 → Intent -----------------------------------------------------------

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        CommitFocusedInput();
        this.RaiseIntent(IntentKind.CancelRequested);
        e.Handled = true;
    }

    /// <summary>入力欄の値はフォーカスが外れたときに書き戻される。打った直後に Esc や × で閉じると
    /// 書き戻す前に「変更なし」と判断されて確認なしに閉じるので、閉じる合図の前に書き戻しておく。</summary>
    private static void CommitFocusedInput()
        => (Keyboard.FocusedElement as TextBox)?.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();

    protected override void RequestClose()
    {
        CommitFocusedInput();
        base.RequestClose();
    }
}
