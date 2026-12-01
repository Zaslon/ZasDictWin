using System.Windows;
using Microsoft.Win32;
using ZasDictWin.Services;

namespace ZasDictWin.Views;

/// <summary>
/// 配色を決めて、配色の辞書（Themes/Dark.xaml か Themes/Light.xaml）、アイコンの辞書（Themes/Icons.xaml）、
/// 外見の辞書（Themes/Theme.xaml）をこの順でアプリに読み込む。外見はアイコンを StaticResource で引くので、アイコンを先に読む。
/// 配色のキーはどこからでも DynamicResource で引く約束なので、配色を選び直すときは配色の辞書だけを入れ替えればよい。
/// </summary>
public static class ThemePalette
{
    internal static readonly Uri ThemeUri = new("/ZasDictWin;component/Themes/Theme.xaml", UriKind.Relative);
    internal static readonly Uri IconsUri = new("/ZasDictWin;component/Themes/Icons.xaml", UriKind.Relative);
    internal static readonly Uri DarkUri = new("/ZasDictWin;component/Themes/Dark.xaml", UriKind.Relative);
    internal static readonly Uri LightUri = new("/ZasDictWin;component/Themes/Light.xaml", UriKind.Relative);

    private static ResourceDictionary? _palette;
    private static readonly List<ResourceDictionary> Fixed = new();

    /// <summary>
    /// 配色を選んで読み込む。窓を 1 つも作る前に一度呼ぶ。
    /// 外見・アイコンの辞書は配色に依存しないので最初の 1 回だけ読み、2 回目からは配色の辞書だけを同じ位置で入れ替える。
    /// 外見を読み直さないので、画面がスタイルを StaticResource で引いても古いスタイルは残らない。
    /// </summary>
    public static void Load(Application app, AppTheme theme)
    {
        var palette = (ResourceDictionary)Application.LoadComponent(Resolve(theme) == AppTheme.Light ? LightUri : DarkUri);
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
