using ZasDictWin.ViewModels;

namespace ZasDictWin.Views;

/// <summary>
/// いま高コントラストで表示しているか。ThemePalette が配色を読み込むたびに書き換える。
/// 配色の値だけでは表せない見た目（ホバーの枠、ステータスバーの反転）を、{x:Static} 経由のバインドで切り替えるために置く。
/// </summary>
public sealed class ContrastState : ViewModelBase
{
    public static ContrastState Instance { get; } = new();

    private bool _isHigh;
    private bool _followsSystem;

    /// <summary>高コントラストの配色で表示している（アプリの設定か、Windows のハイコントラスト）。</summary>
    public bool IsHigh { get => _isHigh; internal set => Set(ref _isHigh, value); }

    /// <summary>Windows のハイコントラストがオンで、その色で表示している。この間はアプリの配色と高コントラストの設定を使わない。</summary>
    public bool FollowsSystem
    {
        get => _followsSystem;
        internal set { if (Set(ref _followsSystem, value)) Raise(nameof(AppChoiceEnabled)); }
    }

    /// <summary>設定画面の配色と高コントラストの選択肢を選べるか。</summary>
    public bool AppChoiceEnabled => !_followsSystem;
}
