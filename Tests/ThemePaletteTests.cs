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

    // Theme.xaml の中に色を置くと、同じ辞書の中の参照がビルド時に結び付き、ライトへの差し替えが届かない。
    [Fact]
    public void Theme_HoldsNoColors()
    {
        var colors = XDocument.Load(ThemeFile("Theme.xaml")).Root!.Elements()
            .Where(e => e.Name.LocalName is "Color" or "SolidColorBrush");
        Assert.Empty(colors);
    }

    // Theme.xaml のスタイルは配色を StaticResource で引く。選んだ配色がキー付きのスタイルにも暗黙のスタイル
    // （TargetType だけのもの）にも届くことを、本物の App で確かめる（Light.xaml は実行時に初めて読むので、
    // 壊れていても起動まで気づかない）。他のテストのために、終わったら元の辞書に戻す。
    [Fact]
    public void LightPalette_ReachesStylesInTheTheme() => AppThread.Run(() =>
    {
        var app = Application.Current;
        var saved = app.Resources.MergedDictionaries.ToList();
        try
        {
            app.Resources.MergedDictionaries.Clear();
            ThemePalette.Load(app, AppTheme.Light);
            var panel = ((SolidColorBrush)app.FindResource("Panel")).Color;
            var raised = ((SolidColorBrush)app.FindResource("Raised")).Color;

            Assert.Equal(panel, BrushOf((Style)app.FindResource("Card"), Border.BackgroundProperty));
            Assert.Equal(raised, BrushOf((Style)app.FindResource(typeof(Button)), Control.BackgroundProperty));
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

    // ホバーの色は置いた面で変わる。Panel で塗る器の Style.Resources が、中の部品の DynamicResource の引き先を差し替える。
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

    private static Color BrushOf(Style style, DependencyProperty property)
        => ((SolidColorBrush)style.Setters.OfType<Setter>().Single(s => s.Property == property).Value).Color;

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
