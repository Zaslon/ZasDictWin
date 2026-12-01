using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Xml.Linq;
using ZasDictWin.Services;
using ZasDictWin.Views;

namespace ZasDictWin.Tests;

public class ThemePaletteTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    /// <summary>リポジトリの Themes フォルダ。テストの出力先から親をたどって探す。</summary>
    private static string ThemeFile(string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "Themes", name);
            if (File.Exists(path)) return path;
        }
        throw new FileNotFoundException(name);
    }

    private static HashSet<string> Keys(string name)
        => XDocument.Load(ThemeFile(name)).Root!.Elements()
            .Select(e => (string?)e.Attribute(X + "Key"))
            .OfType<string>()
            .ToHashSet();

    // 片方にしか無いキーは、その配色のときだけ「リソースが見つからない」で落ちる。
    [Fact]
    public void LightAndDark_HaveTheSameKeys()
        => Assert.Equal(Keys("Dark.xaml").OrderBy(k => k), Keys("Light.xaml").OrderBy(k => k));

    // 配色を選び直すときは配色の辞書だけを入れ替える。Theme.xaml に色を置くと切り替えの対象から漏れる。
    [Fact]
    public void Theme_HoldsNoColors()
    {
        var colors = XDocument.Load(ThemeFile("Theme.xaml")).Root!.Elements()
            .Where(e => e.Name.LocalName is "Color" or "SolidColorBrush");
        Assert.Empty(colors);
    }

    // 配色のキーは DynamicResource、それ以外（スタイル・アイコン・変換器）は StaticResource で引く。
    // 配色を StaticResource で引くと切り替えが届かず、前の配色のままの部品が残る。
    // 配色の辞書の中の参照は辞書ごと入れ替わるので対象外。
    [Fact]
    public void Xaml_ReferencesOnlyPaletteKeysDynamically()
    {
        var palette = Keys("Dark.xaml");
        var themes = Path.GetDirectoryName(ThemeFile("Theme.xaml"))!;
        var root = Path.GetDirectoryName(themes)!;
        var paletteFiles = new[] { "Dark.xaml", "Light.xaml" }.Select(n => Path.Combine(themes, n)).ToHashSet();
        var reference = new System.Text.RegularExpressions.Regex(@"\{(StaticResource|DynamicResource)\s+([^\s}]+)\s*\}");
        var wrong = Directory.EnumerateFiles(root, "*.xaml", SearchOption.AllDirectories)
            .Where(f => !paletteFiles.Contains(f) && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(f => reference.Matches(File.ReadAllText(f))
                .Where(m => (m.Groups[1].Value == "DynamicResource") != palette.Contains(m.Groups[2].Value))
                .Select(m => $"{Path.GetRelativePath(root, f)}: {m.Value}"))
            .ToList();
        Assert.Empty(wrong);
    }

    // 配色を選び直すと、表示中の部品（キー付きのスタイル、暗黙のスタイル、器が差し替えるホバー色）に届く。
    // Light.xaml は実行時に初めて読むので、壊れていても起動まで気づかない。他のテストのために、終わったら元の辞書に戻す。
    [Fact]
    public void SwitchingPalette_ReachesElementsAlreadyShown() => AppThread.Run(() =>
    {
        var app = Application.Current;
        var saved = app.Resources.MergedDictionaries.ToList();
        Window? window = null;
        try
        {
            app.Resources.MergedDictionaries.Clear();
            ThemePalette.Load(app, AppTheme.Dark);
            var card = new SquircleBorder { Style = (Style)app.FindResource("Card") };
            var button = new Button();
            // 器のスタイルが持つホバー色を、同じスタイルの器 2 つで確かめる（1 つのブラシを共有していると追随しない）。
            var hovers = new[] { new Border(), new Border() };
            var panel = new StackPanel { Children = { card, button } };
            foreach (var hover in hovers)
            {
                hover.SetResourceReference(Border.BackgroundProperty, "RowHover");
                panel.Children.Add(new Border { Style = (Style)app.FindResource("PanelSurface"), Child = hover });
            }
            window = new Window { Content = panel };

            foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark, AppTheme.Light })
            {
                ThemePalette.Load(app, theme);
                Assert.Equal(((SolidColorBrush)app.FindResource("Panel")).Color, ((SolidColorBrush)card.Background!).Color);
                Assert.Equal(((SolidColorBrush)app.FindResource("Raised")).Color, ((SolidColorBrush)button.Background!).Color);
                foreach (var hover in hovers)
                    Assert.Equal((Color)app.FindResource("RowHoverOnPanelColor"), ((SolidColorBrush)hover.Background!).Color);
            }
        }
        finally
        {
            // 最後の窓を閉じるとテスト全体で共有する App が終了するので、閉じる間だけ明示終了にする。
            var mode = app.ShutdownMode;
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            window?.Close();
            app.ShutdownMode = mode;
            app.Resources.MergedDictionaries.Clear();
            foreach (var d in saved) app.Resources.MergedDictionaries.Add(d);
        }
    });

    // 選び直すたびに辞書を積み増さず、前の配色の辞書と入れ替える。
    [Fact]
    public void Load_ReplacesThePaletteInsteadOfStacking() => AppThread.Run(() =>
    {
        var app = Application.Current;
        var saved = app.Resources.MergedDictionaries.ToList();
        try
        {
            app.Resources.MergedDictionaries.Clear();
            ThemePalette.Load(app, AppTheme.Light);
            var count = app.Resources.MergedDictionaries.Count;
            ThemePalette.Load(app, AppTheme.Dark);
            Assert.Equal(count, app.Resources.MergedDictionaries.Count);
        }
        finally
        {
            app.Resources.MergedDictionaries.Clear();
            foreach (var d in saved) app.Resources.MergedDictionaries.Add(d);
        }
    });

    // アプリ全体の暗黙の TextBlock スタイルは文字色を Text に固定し、ContentPresenter が文字列から作る TextBlock にも掛かる。
    // 塗りの部品の文字が部品の Foreground を継ぐことを確かめる。ダークでは Text と OnFill がどちらも白に近く見分けられないので、
    // ライト（取り違えると塗りの上に暗い文字が出る）で確かめる。
    [Theory]
    [InlineData("PrimaryButton")]
    [InlineData("RadioGroupItem")]
    public void FilledControls_TextFollowsTheControlForeground(string styleKey) => AppThread.Run(() =>
    {
        var app = Application.Current;
        var saved = app.Resources.MergedDictionaries.ToList();
        try
        {
            app.Resources.MergedDictionaries.Clear();
            ThemePalette.Load(app, AppTheme.Light);
            var style = (Style)app.FindResource(styleKey);
            Control control = style.TargetType == typeof(RadioButton)
                ? new RadioButton { Style = style, Content = "label", IsChecked = true }
                : new Button { Style = style, Content = "label" };
            var host = new Border { Child = control };
            host.Measure(new Size(400, 100));
            host.Arrange(new Rect(0, 0, 400, 100));
            host.UpdateLayout();

            var text = Descendants<TextBlock>(control).Single(t => t.Text == "label");
            var onFill = ((SolidColorBrush)app.FindResource("OnFill")).Color;
            Assert.Equal(onFill, ((SolidColorBrush)text.Foreground).Color);
        }
        finally
        {
            app.Resources.MergedDictionaries.Clear();
            foreach (var d in saved) app.Resources.MergedDictionaries.Add(d);
        }
    });

    // 上の検査を、文字を載せる部品のスタイル全部へ広げたもの。スタイルを足して差し替えを忘れても、ここで落ちる。
    // 色の値ではなく値の出どころで確かめるので、配色に左右されない。タブのように、テンプレートの中の枠
    // （TextElement.Foreground）で文字色を決める部品も、継いでいれば通る。
    [Fact]
    public void LabeledControls_TextInheritsColorFromTheTemplate() => AppThread.Run(() =>
    {
        var app = Application.Current;
        var styles = app.Resources.MergedDictionaries
            .SelectMany(d => d.Keys.Cast<object>().Select(k => (Key: k, Value: d[k])))
            .Where(e => e.Value is Style s && IsLabeled(s.TargetType))
            .Select(e => (Name: e.Key is Type t ? $"(暗黙) {t.Name}" : e.Key.ToString()!, Style: (Style)e.Value))
            .DistinctBy(e => e.Style)
            .ToList();
        Assert.NotEmpty(styles);

        var failures = new List<string>();
        foreach (var (name, style) in styles)
        {
            var control = (Control)Activator.CreateInstance(style.TargetType)!;
            control.Style = style;
            switch (control)
            {
                case HeaderedContentControl h: h.Header = "label"; break;
                case HeaderedItemsControl h: h.Header = "label"; break;
                case ContentControl c: c.Content = "label"; break;
            }
            // ToolTip は親を持てないので、どの部品も親に入れず根として組み立てる。
            control.Measure(new Size(400, 100));
            control.Arrange(new Rect(0, 0, 400, 100));
            control.UpdateLayout();

            // 中身を描かない部品（スクロールバーの帯の RepeatButton など）は対象外。
            if (!Descendants<ContentPresenter>(control).Any()) continue;
            // ToolTip の中身は LocalizedText が Inlines で組むので Text が空になる。描かれた文字で照らす。
            var text = Descendants<TextBlock>(control).FirstOrDefault(t => new TextRange(t.ContentStart, t.ContentEnd).Text == "label");
            if (text is null) { failures.Add($"{name}: 文字が描かれない"); continue; }
            var source = DependencyPropertyHelper.GetValueSource(text, TextBlock.ForegroundProperty).BaseValueSource;
            if (source != BaseValueSource.Inherited) failures.Add($"{name}: 文字色の出どころが {source}");
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    });

    /// <summary>文字のラベルを持ち、塗りや状態で文字色を変える部品。ページの中身を出す器（ScrollViewer・TabControl など）は
    /// 本文色のままが正しいので入れない。</summary>
    private static bool IsLabeled(Type type)
        => !type.IsAbstract && type.GetConstructor(Type.EmptyTypes) is not null
           && (typeof(System.Windows.Controls.Primitives.ButtonBase).IsAssignableFrom(type)
               || typeof(ListBoxItem).IsAssignableFrom(type)
               || typeof(TabItem).IsAssignableFrom(type)
               || typeof(MenuItem).IsAssignableFrom(type)
               || typeof(ToolTip).IsAssignableFrom(type));

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var d in Descendants<T>(child)) yield return d;
        }
    }

    // ホバーの色は置いた面で変わる。Panel で塗る器の PanelHover が、中の部品の DynamicResource の引き先を差し替える。
    // ダークは面ごとに値が違うため、ダークで確かめる（ライトは同じ値で、差し替えが効かなくても気づけない）。
    [Theory]
    [InlineData("PanelSurface")]
    [InlineData("Card")]
    [InlineData("OverlayCard")]
    [InlineData("FilterCard")]
    [InlineData("DropDownPanel")]
    public void HoverOnPanel_UsesTheStageOneValue(string surfaceStyle) => AppThread.Run(() =>
    {
        var app = Application.Current;
        var saved = app.Resources.MergedDictionaries.ToList();
        try
        {
            app.Resources.MergedDictionaries.Clear();
            ThemePalette.Load(app, AppTheme.Dark);
            var onInk = ((SolidColorBrush)app.FindResource("RowHover")).Color;
            var onPanel = (Color)app.FindResource("RowHoverOnPanelColor");
            Assert.NotEqual(onInk, onPanel);

            var inside = new Button { Style = (Style)app.FindResource("GhostButton") };
            var style = (Style)app.FindResource(surfaceStyle);
            var surface = (Decorator)Activator.CreateInstance(style.TargetType)!;
            surface.Style = style;
            surface.Child = inside;
            var outside = new Button { Style = (Style)app.FindResource("GhostButton") };
            _ = new StackPanel { Children = { surface, outside } };

            Assert.Equal(onPanel, ((SolidColorBrush)inside.FindResource("RowHover")).Color);
            Assert.Equal(onInk, ((SolidColorBrush)outside.FindResource("RowHover")).Color);
        }
        finally
        {
            app.Resources.MergedDictionaries.Clear();
            foreach (var d in saved) app.Resources.MergedDictionaries.Add(d);
        }
    });

    [Theory]
    [InlineData(AppTheme.Light, AppTheme.Light)]
    [InlineData(AppTheme.Dark, AppTheme.Dark)]
    public void ExplicitChoice_IsUsedAsIs(AppTheme chosen, AppTheme expected)
        => Assert.Equal(expected, ThemePalette.Resolve(chosen));

    [Fact]
    public void Default_FollowsWindows() => Assert.Equal(AppTheme.System, new AppSettings().Theme);

    [Fact]
    public void FollowingWindows_ResolvesToLightOrDark()
        => Assert.Contains(ThemePalette.Resolve(AppTheme.System), new[] { AppTheme.Light, AppTheme.Dark });
}
