using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using ZasDictWin.Services;

namespace ZasDictWin.Views;

/// <summary>読み込む配色の種類。</summary>
public enum PaletteKind { Light, Dark, HighContrastLight, HighContrastDark, SystemHighContrast }

/// <summary>
/// 配色を決めて、配色の辞書、アイコンの辞書（Themes/Icons.xaml）、外見の辞書（Themes/Theme.xaml）をこの順でアプリに読み込む。
/// 外見はアイコンを StaticResource で引くので、アイコンを先に読む。
/// 配色のキーはどこからでも DynamicResource で引く約束なので、配色を選び直すときは配色の辞書だけを入れ替えればよい。
/// </summary>
/// <remarks>
/// 高コントラストの配色は Themes/HighContrast.xaml（地が白・図が黒）1 つだけをファイルで持ち、残りはその色を置き換えて作る。
/// 地が黒の組は白と黒を入れ替え、Windows のハイコントラストの間は OS の色（SystemColors）に置き換える。
/// 置き換えは色の値で判断するので、HighContrast.xaml には白（地）・黒（図）・gray-536（無効）以外の色を書かない。
/// </remarks>
public static class ThemePalette
{
    internal static readonly Uri ThemeUri = new("/ZasDictWin;component/Themes/Theme.xaml", UriKind.Relative);
    internal static readonly Uri IconsUri = new("/ZasDictWin;component/Themes/Icons.xaml", UriKind.Relative);
    internal static readonly Uri DarkUri = new("/ZasDictWin;component/Themes/Dark.xaml", UriKind.Relative);
    internal static readonly Uri LightUri = new("/ZasDictWin;component/Themes/Light.xaml", UriKind.Relative);
    internal static readonly Uri HighContrastUri = new("/ZasDictWin;component/Themes/HighContrast.xaml", UriKind.Relative);

    internal static readonly Color Ground = Colors.White;
    internal static readonly Color Figure = Colors.Black;
    /// <summary>gray-536。高コントラストでも無効要素だけはこの灰色で示す（tokens.md「高コントラストモード」）。</summary>
    internal static readonly Color DisabledGray = Color.FromRgb(0x76, 0x76, 0x76);

    private static ResourceDictionary? _palette;
    private static readonly List<ResourceDictionary> Fixed = new();
    private static (Application App, AppTheme Theme, bool HighContrast)? _last;
    private static bool _watching;

    /// <summary>
    /// 配色を選んで読み込む。窓を 1 つも作る前に一度呼ぶ。
    /// Windows のハイコントラストがオンならそれに従い、<paramref name="theme"/> と <paramref name="highContrast"/> は使わない。
    /// 外見・アイコンの辞書は配色に依存しないので最初の 1 回だけ読み、2 回目からは配色の辞書だけを同じ位置で入れ替える。
    /// 外見を読み直さないので、画面がスタイルを StaticResource で引いても古いスタイルは残らない。
    /// </summary>
    public static void Load(Application app, AppTheme theme, bool highContrast)
        => Load(app, theme, highContrast, SystemParameters.HighContrast);

    internal static void Load(Application app, AppTheme theme, bool highContrast, bool systemHighContrast)
    {
        _last = (app, theme, highContrast);
        WatchSystem();

        var kind = Select(theme, highContrast, systemHighContrast);
        var palette = Build(kind);
        var merged = app.Resources.MergedDictionaries;
        var at = _palette is null ? -1 : merged.IndexOf(_palette);
        if (at >= 0 && Fixed.All(merged.Contains))
        {
            merged[at] = palette;
        }
        else
        {
            // 初回か、テストなどで辞書が外から片付けられたとき。
            if (_palette is not null) merged.Remove(_palette);
            foreach (var old in Fixed) merged.Remove(old);
            Fixed.Clear();
            merged.Add(palette);
            foreach (var uri in new[] { IconsUri, ThemeUri })
            {
                var dict = (ResourceDictionary)Application.LoadComponent(uri);
                Fixed.Add(dict);
                merged.Add(dict);
            }
        }
        _palette = palette;
        ContrastState.Instance.FollowsSystem = kind == PaletteKind.SystemHighContrast;
        ContrastState.Instance.IsHigh = kind is PaletteKind.HighContrastLight or PaletteKind.HighContrastDark or PaletteKind.SystemHighContrast;
    }

    /// <summary>
    /// 読み込む配色を決める。ZasDesignSystem rules.md「高コントラストモード」のとおり、OS に設定があればそれに従い、
    /// 無ければアプリの設定に従う。アプリの高コントラストの地の色（白・黒）は、配色の選択（ライト・ダーク）で決める。
    /// </summary>
    public static PaletteKind Select(AppTheme theme, bool highContrast, bool systemHighContrast)
    {
        if (systemHighContrast) return PaletteKind.SystemHighContrast;
        var light = Resolve(theme) == AppTheme.Light;
        return highContrast
            ? light ? PaletteKind.HighContrastLight : PaletteKind.HighContrastDark
            : light ? PaletteKind.Light : PaletteKind.Dark;
    }

    internal static ResourceDictionary Build(PaletteKind kind)
    {
        switch (kind)
        {
            case PaletteKind.Light: return Read(LightUri);
            case PaletteKind.Dark: return Read(DarkUri);
            case PaletteKind.HighContrastLight: return Read(HighContrastUri);
        }
        var map = kind == PaletteKind.HighContrastDark
            ? new Dictionary<Color, Color> { [Ground] = Figure, [Figure] = Ground }
            : new Dictionary<Color, Color>
            {
                [Ground] = SystemColors.WindowColor,
                [Figure] = SystemColors.WindowTextColor,
                [DisabledGray] = SystemColors.GrayTextColor,
            };
        var palette = Recolor(Read(HighContrastUri), map);
        if (kind == PaletteKind.SystemHighContrast)
        {
            // 選択中は OS の選択の色で示す。Windows のハイコントラストの配色では、選択の色を図・地と別に指定できる。
            palette["AccentDim"] = Frozen(new SolidColorBrush(SystemColors.HighlightColor));
            palette["SelectedText"] = Frozen(new SolidColorBrush(SystemColors.HighlightTextColor));
        }
        return palette;
    }

    private static ResourceDictionary Read(Uri uri) => (ResourceDictionary)Application.LoadComponent(uri);

    /// <summary>辞書の色を <paramref name="map"/> で置き換えた新しい辞書を作る。透明度（色の A と Brush.Opacity）は保つ。</summary>
    internal static ResourceDictionary Recolor(ResourceDictionary source, IReadOnlyDictionary<Color, Color> map)
    {
        Color Map(Color c) => map.TryGetValue(Color.FromRgb(c.R, c.G, c.B), out var to) && c.A != 0
            ? Color.FromArgb(c.A, to.R, to.G, to.B)
            : c;

        var result = new ResourceDictionary();
        foreach (var key in source.Keys)
        {
            result[key] = source[key] switch
            {
                Color c => Map(c),
                Brush b => Frozen(RecolorBrush(b.CloneCurrentValue(), Map)),
                var other => other,
            };
        }
        return result;
    }

    private static Brush RecolorBrush(Brush brush, Func<Color, Color> map)
    {
        switch (brush)
        {
            case SolidColorBrush s:
                s.Color = map(s.Color);
                break;
            case DrawingBrush { Drawing: { } drawing }:
                RecolorDrawing(drawing, map);
                break;
        }
        return brush;
    }

    private static void RecolorDrawing(Drawing drawing, Func<Color, Color> map)
    {
        switch (drawing)
        {
            case DrawingGroup group:
                foreach (var child in group.Children) RecolorDrawing(child, map);
                break;
            case GeometryDrawing g:
                if (g.Brush is { } fill) RecolorBrush(fill, map);
                if (g.Pen?.Brush is { } stroke) RecolorBrush(stroke, map);
                break;
        }
    }

    private static T Frozen<T>(T freezable) where T : Freezable
    {
        if (freezable.CanFreeze) freezable.Freeze();
        return freezable;
    }

    /// <summary>
    /// Windows のハイコントラストの切り替えと、その配色の変更に追随する。どちらも起動中に変わりうる。
    /// 「OS に合わせる」配色（アプリ モード）の変更も同じ通知で来るので、合わせて読み直す。
    /// </summary>
    private static void WatchSystem()
    {
        if (_watching) return;
        _watching = true;
        SystemParameters.StaticPropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SystemParameters.HighContrast)) Reload();
        };
        // SystemEvents は専用のスレッドから呼ぶことがあるため、UI スレッドへ移してから読み直す。
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is UserPreferenceCategory.Color or UserPreferenceCategory.General or UserPreferenceCategory.Accessibility)
                Reload();
        };
    }

    private static void Reload()
    {
        if (_last is not { } last) return;
        last.App.Dispatcher.BeginInvoke(() =>
        {
            if (_last is { } now) Load(now.App, now.Theme, now.HighContrast);
        });
    }

    public static AppTheme Resolve(AppTheme theme) => theme switch
    {
        AppTheme.System => SystemUsesLightTheme() ? AppTheme.Light : AppTheme.Dark,
        _ => theme,
    };

    /// <summary>Windows の［個人用設定］→［色］の「アプリ モード」。読めない古い Windows ではダーク扱い。</summary>
    private static bool SystemUsesLightTheme()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int value && value != 0;
    }
}
