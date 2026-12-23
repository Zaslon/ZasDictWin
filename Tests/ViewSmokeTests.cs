using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ZasDictWin.Resources;
using ZasDictWin.Root;
using ZasDictWin.Services;
using ZasDictWin.ViewModels;
using ZasDictWin.Views;
using ZasDictWin.Views.Overlays;

namespace ZasDictWin.Tests;

/// <summary>
/// XAML は実行時に初めて読まれるので、キー名の打ち間違いやテンプレートの不整合はビルドでは見つからず、
/// バインディングの誤りは例外にもならずに黙って効かない。本物の App のリソースで画面を組み立て、
/// 表示の設定の両端（最小・最大）でレイアウトまで通し、その間のバインディングの誤りも拾う。
/// </summary>
public class ViewSmokeTests
{
    private sealed class Collector : TraceListener
    {
        public List<string> Lines { get; } = new();
        public override void Write(string? message) { }
        public override void WriteLine(string? message) { if (message is not null) Lines.Add(message); }
    }

    private static T Build<T>(Func<T> build, double width, double height) where T : FrameworkElement
    {
        var display = FontScaleState.Instance;
        var collector = new Collector();
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Listeners.Add(collector);
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
        T? last = null;
        try
        {
            foreach (var (density, scale, ui) in new[] { (Density.Standard, 1.0, 1.0), (Density.Compact, 2.0, 2.0) })
            {
                display.Density = density;
                display.Scale = scale;
                display.UiScale = ui;
                last = build();
                var root = last is Window w ? (FrameworkElement)w.Content : last;
                root.Measure(new Size(width, height));
                root.Arrange(new Rect(0, 0, width, height));
                root.UpdateLayout();
            }
        }
        finally
        {
            display.Density = Density.Standard;
            display.Scale = 1.0;
            display.UiScale = 1.0;
            PresentationTraceSources.DataBindingSource.Listeners.Remove(collector);
        }
        Assert.Empty(collector.Lines);
        return last!;
    }

    [Fact]
    public void MainWindow_BuildsAndLaysOut() => AppThread.Run(() =>
    {
        var h = new MediatorHarness();
        AppRoot.Initialize(h.M);
        var window = Build(() => new MainWindow(h.State), 1280, 800);

        var bar = (Panel)window.FindName("MenuBar");
        var menus = bar.Children.OfType<MenuButton>().ToList();
        Assert.Equal(new[] { "F", "E", "V", "T", "W", "S", "H" }, menus.Select(m => m.AccessKey));
        // メニューバーは Tab の移動先に含めない。
        Assert.All(menus, m => Assert.False(m.IsTabStop));
        Assert.All(menus, m => Assert.EndsWith($"({m.AccessKey})", m.Label));
    });

    // ヘッダに Padding を足すと、窓の隅へ寄せたマウスがボタンに当たらなくなる。
    [Fact]
    public void CaptionButtons_ReachTheEdgesOfTheHeader() => AppThread.Run(() =>
    {
        var h = new MediatorHarness();
        AppRoot.Initialize(h.M);
        AssertReachesEdges(Build(() => new MainWindow(h.State), 1280, 800), 3);
        AssertReachesEdges(Build(() => new FloatingWindow(new DockFloat(new DockLeaf(99), new Rect(0, 0, 500, 300))), 500, 300), 3);
        AssertReachesEdges(Build(() => new SettingsWindow(new SettingsViewModel(h.Services.Settings, null, new Dictionary<string, string>(), false)), 820, 760), 1);
    });

    private static void AssertReachesEdges(Window window, int count)
    {
        var caption = (Style)Application.Current.FindResource("CaptionButton");
        var buttons = Descendants<Button>((FrameworkElement)window.Content)
            .Where(b => b.Style == caption || b.Style?.BasedOn == caption).ToList();
        Assert.Equal(count, buttons.Count);
        DependencyObject header = buttons[0];
        while (header is not Border { Child: DockPanel }) header = VisualTreeHelper.GetParent(header);
        var bar = (Border)header;
        var bounds = buttons.Select(b => b.TransformToAncestor(bar).TransformBounds(new Rect(b.RenderSize))).ToList();
        Assert.All(bounds, r =>
        {
            Assert.Equal(0, r.Top, 0.5);
            Assert.Equal(bar.ActualHeight - bar.BorderThickness.Bottom, r.Bottom, 0.5);
        });
        Assert.Equal(bar.ActualWidth, bounds.Max(r => r.Right), 0.5);
    }

    private static MergeViewModel MergeWithEveryKindOfConflict()
    {
        static System.Text.Json.Nodes.JsonObject D(string json) => OtmJsonIo.ParseRoot(json);
        static string W(int id, string form, string text) =>
            $$"""{"entry":{"id":{{id}},"form":"{{form}}"},"translations":[{"title":"名詞","forms":["{{text}}"]}]}""";
        return new MergeViewModel(new DictionaryMerge(
            D($$"""{"words":[{{W(1, "sora", "空")}},{{W(2, "umi", "海")}}],"legend":"b"}"""),
            D($$"""{"words":[{{W(1, "sora", "天")}},{{W(3, "yama", "山")}}],"legend":"L","examples":[{"id":1,"sentence":"x"}]}"""),
            D($$"""{"words":[{{W(1, "sora", "青空")}},{{W(2, "umi", "海洋")}},{{W(3, "kawa", "川")}}],"legend":"R","examples":[{"id":1,"sentence":"y"}]}""")), "上書き先: d.json");
    }

    [Fact]
    public void MergeOverlay_BuildsAndEnablesApplyWhenResolved() => AppThread.Run(() =>
    {
        var vm = MergeWithEveryKindOfConflict();
        Assert.Equal(new[] { "sora", "umi", "yama / kawa", "x / y", "legend" }, vm.Rows.Select(r => r.Heading));
        Assert.Contains("［名詞］青空", vm.Rows[0].RemoteText);
        Assert.Equal(Strings.Merge_ReasonLocalMissing, vm.Rows[1].Reason);
        Assert.Equal(new[] { true, false, true, true, false }, vm.Rows.Select(r => r.CanKeepBoth));

        var view = Build(() => new MergeOverlay { DataContext = vm }, 900, 700);
        var apply = Descendants<Button>(view).Single(b => Equals(IntentTrigger.GetOnClick(b), IntentKind.MergeConfirmed));
        Assert.False(apply.IsEnabled);

        // 画面のラジオボタンから選べて、外れた側の書き込みで選択が消えない。
        var radios = Descendants<RadioButton>(view).Take(3).ToList();
        Assert.True(radios[0].IsTabStop);   // 未選択でもキーボードで入れる
        radios[0].IsChecked = true;
        radios[1].IsChecked = true;
        Assert.Equal(MergeChoice.Remote, vm.Rows[0].Conflict.Choice);
        Assert.False(radios[0].IsTabStop);

        vm.SelectAll(MergeChoice.Local);
        Assert.True(radios[0].IsChecked);
        Assert.True(apply.IsEnabled);
    });

    [Fact]
    public void SettingsWindow_BuildsAndLaysOut() => AppThread.Run(() =>
    {
        var h = new MediatorHarness();
        AppRoot.Initialize(h.M);
        Build(() => new SettingsWindow(new SettingsViewModel(h.Services.Settings, null, new Dictionary<string, string>(), false)), 820, 760);
    });

    // 選ばれていないタブの中身は組み立てられないので、「表示」タブを前に出した状態でも通す。
    [Fact]
    public void SettingsWindow_DisplayTab_BuildsAndLaysOut() => AppThread.Run(() =>
    {
        var h = new MediatorHarness();
        AppRoot.Initialize(h.M);
        Build(() => new SettingsWindow(new SettingsViewModel(h.Services.Settings, null, new Dictionary<string, string>(), false)
        {
            IsDisplayTabSelected = true,
        }), 820, 760);
    });

    [Fact]
    public void SearchPanel_RadioGroupsStopOnceForTab() => AppThread.Run(() =>
    {
        var h = new MediatorHarness();
        var panel = Build(() => new SearchPanel { DataContext = h.State }, 360, 700);

        var radios = Descendants<RadioButton>(panel).ToList();
        Assert.Equal(8, radios.Count);
        // 2 つのグループそれぞれで、Tab で止まるのは選択中の 1 つだけ。
        Assert.Equal(2, radios.Count(r => r.IsTabStop));
        Assert.All(radios.Where(r => r.IsTabStop), r => Assert.True(r.IsChecked));
    });

    [Fact]
    public void SearchPanel_RowShowsEveryTranslationOnItsOwnLine() => AppThread.Run(() =>
    {
        var h = new MediatorHarness();
        var word = MediatorHarness.NewWord(1, "a", "犬");
        word.Translations.Add(new Models.Translation { Title = "動詞", Forms = new List<string> { "吠える" } });
        h.OpenDictionary(word);
        var panel = Build(() => new SearchPanel { DataContext = h.State }, 360, 700);

        var lines = Descendants<TextBlock>(panel).Where(t => word.TranslationLines.Contains(t.Text)).ToList();
        Assert.Equal(new[] { "［名詞］犬", "［動詞］吠える" }, lines.Select(t => t.Text));
        Assert.All(lines, t => Assert.True(t.ActualHeight > 0));
    });

    // 「表示」タブは密度（2 択）・配色（3 択）・高コントラスト（2 択）。配色と高コントラストは設定の値を映し、
    // グループの中で Tab が止まるのは選択中の 1 つだけ。
    [Fact]
    public void SettingsWindow_DisplayTab_HoldsThePaletteChoices() => AppThread.Run(() =>
    {
        var h = new MediatorHarness(s => { s.Settings.Theme = AppTheme.Dark; s.Settings.HighContrast = true; });
        AppRoot.Initialize(h.M);
        var window = Build(() => new SettingsWindow(new SettingsViewModel(h.Services.Settings, null, new Dictionary<string, string>(), false)
        {
            IsDisplayTabSelected = true,
        }), 820, 760);

        // 選ばれていないタブの中身は視覚ツリーに無いので、窓の中を辿れば「表示」タブだけが見える。
        var groups = Descendants<RadioButton>((FrameworkElement)window.Content)
            .GroupBy(r => VisualTreeHelper.GetParent(r))
            .Select(g => g.ToList())
            .ToList();
        Assert.Equal(new[] { 2, 3, 2 }, groups.Select(g => g.Count));
        foreach (var radios in groups) Assert.True(Assert.Single(radios, r => r.IsTabStop).IsChecked);
        Assert.Equal(new[] { "Dark", "True" },
            groups.Skip(1).Select(g => (string?)IntentTrigger.GetPayload(g.Single(r => r.IsChecked == true))));
    });

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var d in Descendants<T>(child)) yield return d;
        }
    }
}
