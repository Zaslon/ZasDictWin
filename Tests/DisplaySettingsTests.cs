using ZasDictWin.Mediator;
using ZasDictWin.Resources;
using ZasDictWin.Root;
using ZasDictWin.Services;
using ZasDictWin.ViewModels;

namespace ZasDictWin.Tests;

public class DisplaySettingsTests : IDisposable
{
    // FontScaleState はアプリ全体で 1 つなので、テストごとに既定へ戻す。
    public void Dispose()
    {
        var s = FontScaleState.Instance;
        s.Density = Density.Standard;
        s.Scale = 1.0;
        s.UiScale = 1.0;
    }

    // ---- 文字スタイルの表 ----------------------------------------------------------------

    [Fact]
    public void TextStyles_NeverGoBelow14()
    {
        foreach (var token in new[] { "display", "h1", "h2", "h3", "body", "dense", "oneline", "mono", "small" })
            Assert.True(TextStyles.Size(token) >= 14, token);
    }

    [Fact]
    public void BodySizeChoices_Span16To32()
        => Assert.Equal(new[] { 16, 18, 20, 22, 24, 26, 28, 30, 32 }, TextStyles.BodySizeChoices());

    [Theory]
    [InlineData(1.0, 16)]
    [InlineData(2.0, 32)]
    [InlineData(1.5, 24)]
    [InlineData(9.0, 32)]
    public void NearestBody_SnapsToAChoice(double scale, int expected)
        => Assert.Equal(expected, TextStyles.NearestBody(scale));

    // 詰めても文字の大きさは変えない。変えるのは行高と余白。
    [Fact]
    public void Compact_KeepsTheTextSizeAndTightensTheLines()
    {
        var size = new Views.ScaleFontSizeConverter();
        var line = new Views.ScaleLineHeightConverter();
        FontScaleState.Instance.Density = Density.Standard;
        var standardLine = (double)line.Convert(1.5, typeof(double), "body", null!);
        FontScaleState.Instance.Density = Density.Compact;
        Assert.Equal(16 * 1.5, (double)size.Convert(1.5, typeof(double), "body", null!));
        Assert.Equal(120 * 1.5, (double)size.Convert(1.5, typeof(double), "120", null!));
        Assert.True((double)line.Convert(1.5, typeof(double), "body", null!) < standardLine);
    }

    // 余白は半分にする。4 未満（枠線の継ぎ目の調整）は変えない。
    [Theory]
    [InlineData(18, Density.Standard, 18)]
    [InlineData(18, Density.Compact, 9)]
    [InlineData(5, Density.Compact, 3)]
    [InlineData(4, Density.Compact, 2)]
    [InlineData(3, Density.Compact, 3)]
    [InlineData(0, Density.Compact, 0)]
    public void Spacing_HalvesOnlyRealGaps(double value, Density density, double expected)
        => Assert.Equal(expected, Spacing.Of(value, density));

    [Fact]
    public void SpaceConverter_ReadsThicknessLikeXaml()
    {
        var c = Views.SpaceConverter.Instance;
        Assert.Equal(new System.Windows.Thickness(18, 12, 18, 12), c.Convert(Density.Standard, typeof(System.Windows.Thickness), "18,12", null!));
        Assert.Equal(new System.Windows.Thickness(9, 6, 9, 6), c.Convert(Density.Compact, typeof(System.Windows.Thickness), "18,12", null!));
        Assert.Equal(new System.Windows.Thickness(0, 2, 6, 3), c.Convert(Density.Compact, typeof(System.Windows.Thickness), "0,2,12,5", null!));
        Assert.Equal(10.0, c.Convert(Density.Compact, typeof(double), "20", null!));
    }

    [Fact]
    public void ChangingDensity_NotifiesScale()
    {
        var raised = new List<string?>();
        FontScaleState.Instance.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        FontScaleState.Instance.Density = Density.Compact;
        Assert.Contains(nameof(FontScaleState.Scale), raised);
    }

    // ---- 表示の設定（設定ウィンドウの「表示」タブ） ------------------------------------------

    private static DisplaySettingsViewModel Open(MediatorHarness h) => OpenForm(h).Display;

    private static SettingsViewModel OpenForm(MediatorHarness h)
    {
        h.Send(IntentKind.OpenScreenRequested, AppCommand.ShowDisplaySettings);
        return Assert.IsType<HostCommand.OpenSettings>(h.HostCommands.Last()).State;
    }

    [Fact]
    public void ViewMenu_OpensTheSettingsWindowOnTheDisplayTab()
    {
        var h = new MediatorHarness();
        var form = OpenForm(h);
        Assert.True(form.IsDisplayTabSelected);
        Assert.Null(h.State.ModalOverlay);
    }

    [Fact]
    public void SettingsMenu_OpensOnTheFirstTab()
    {
        var h = new MediatorHarness();
        h.Send(IntentKind.SettingsRequested);
        Assert.False(Assert.IsType<HostCommand.OpenSettings>(h.HostCommands.Last()).State.IsDisplayTabSelected);
    }

    [Fact]
    public void ViewMenu_WhileSettingsAreOpen_SwitchesToTheDisplayTabWithoutReopening()
    {
        var h = new MediatorHarness();
        h.Send(IntentKind.SettingsRequested);
        var form = Assert.IsType<HostCommand.OpenSettings>(h.HostCommands.Last()).State;

        h.Send(IntentKind.OpenScreenRequested, AppCommand.ShowDisplaySettings);

        Assert.Single(h.HostCommands.OfType<HostCommand.OpenSettings>());
        Assert.True(form.IsDisplayTabSelected);
    }

    [Fact]
    public void DisplayChanges_AreNotCountedAsUnappliedSettings()
    {
        var h = new MediatorHarness();
        var form = OpenForm(h);
        form.Display.IsCompactDensity = true;
        Assert.False(form.HasChanges);
    }

    [Fact]
    public void ZoomingWhileOpen_MovesTheSelectedTextSize()
    {
        var h = new MediatorHarness();
        var vm = Open(h);
        h.Send(IntentKind.ZoomFontRequested, 1);
        Assert.Equal("18px", vm.SelectedFontSize!.Label);
    }

    [Fact]
    public void ChoosingAValue_AppliesAndSavesImmediately()
    {
        var h = new MediatorHarness();
        var vm = Open(h);
        var saves = h.Services.SettingsSaves;

        vm.SelectedUiScale = vm.UiScaleOptions.Single(o => o.Label == "150%");
        Assert.Equal(1.5, h.Services.Settings.UiScale);
        Assert.Equal(1.5, FontScaleState.Instance.UiScale);

        vm.SelectedFontSize = vm.FontSizeOptions.Single(o => o.Label == "24px");
        Assert.Equal(1.5, h.Services.Settings.FontScale);
        Assert.Equal(24, FontScaleState.Instance.Size("body"));
        Assert.True(h.Services.SettingsSaves >= saves + 2);
    }

    [Fact]
    public void SwitchingToCompact_KeepsTheChosenTextSize()
    {
        var h = new MediatorHarness(s => s.Settings.FontScale = 2.0);
        var vm = Open(h);

        vm.IsCompactDensity = true;

        Assert.Equal(Density.Compact, h.Services.Settings.Density);
        Assert.Equal(2.0, h.Services.Settings.FontScale);
        Assert.Equal("32px", vm.SelectedFontSize!.Label);
        Assert.Equal(32, FontScaleState.Instance.Size("body"));
    }

    [Fact]
    public void ChoosingTheDefaultTypeface_ClearsTheSetting()
    {
        var h = new MediatorHarness(s => s.Settings.UiFontFamily = "Meiryo");
        var vm = Open(h);
        vm.SelectedFont = new DisplayOption("default", null);
        Assert.Null(h.Services.Settings.UiFontFamily);
    }

    [Fact]
    public void LegacyScale_IsClampedWhenApplied()
    {
        _ = new MediatorHarness(s => { s.Settings.FontScale = 3.0; s.Settings.UiScale = 0.5; });
        Assert.Equal(2.0, FontScaleState.Instance.Scale);
        Assert.Equal(1.0, FontScaleState.Instance.UiScale);
    }

    // ---- メニューバー ---------------------------------------------------------------------

    [Fact]
    public void MenuLabels_ShowAccessKeyAndEllipsis()
    {
        var spec = new MenuActionSpec("開く", "", IntentKind.OpenDictionaryRequested, null, true, false, true, AccessKey: 'O', Ellipsis: true);
        Assert.Equal("開く(O)…", spec.Label);
        Assert.Equal("終了", new MenuActionSpec("終了", "", IntentKind.WindowCloseRequested, null, true, false, true).Label);
    }

    [Fact]
    public void Menus_GiveEveryItemAnAccessKeyUniqueWithinTheMenu()
    {
        var h = new MediatorHarness();
        foreach (var menu in new[] { h.M.BuildFileMenu(), h.M.BuildEditMenu(), h.M.BuildViewMenu(), h.M.BuildToolsMenu(),
                                     h.M.BuildWindowMenu(), h.M.BuildSettingsMenu(), h.M.BuildHelpMenu() })
        {
            Assert.All(menu, i => Assert.NotEqual('\0', i.AccessKey));
            Assert.Equal(menu.Count, menu.Select(i => i.AccessKey).Distinct().Count());
        }
    }

    [Fact]
    public void ItemsThatAskForMoreInput_EndWithEllipsis()
    {
        var h = new MediatorHarness();
        var withEllipsis = h.M.BuildFileMenu().Concat(h.M.BuildEditMenu()).Concat(h.M.BuildViewMenu()).Concat(h.M.BuildSettingsMenu())
            .Where(i => i.Ellipsis).Select(i => i.Intent).ToHashSet();
        Assert.Contains(IntentKind.OpenDictionaryRequested, withEllipsis);
        Assert.Contains(IntentKind.SaveAsRequested, withEllipsis);
        Assert.Contains(IntentKind.SettingsRequested, withEllipsis);
        Assert.DoesNotContain(IntentKind.SaveRequested, withEllipsis);
        Assert.DoesNotContain(IntentKind.UndoRequested, withEllipsis);
    }

    [Fact]
    public void ShortcutsShownInMenus_MatchTheBoundKeys()
    {
        var h = new MediatorHarness();
        var shortcuts = h.M.BuildFileMenu().Concat(h.M.BuildEditMenu())
            .Where(i => i.Shortcut != "").ToDictionary(i => i.Intent, i => i.Shortcut);
        Assert.Equal("Ctrl+S", shortcuts[IntentKind.SaveRequested]);
        Assert.Equal("Ctrl+O", shortcuts[IntentKind.OpenDictionaryRequested]);
        Assert.Equal("Ctrl+Z", shortcuts[IntentKind.UndoRequested]);
        Assert.Equal("Ctrl+F", shortcuts[IntentKind.FocusQueryBoxRequested]);
    }

    [Fact]
    public void Help_OpensUsageAndShowsVersion()
    {
        var h = new MediatorHarness();
        h.Send(IntentKind.OpenScreenRequested, AppCommand.ShowUsage);
        Assert.Equal(new[] { Const.UsageUrl }, h.Services.OpenedUrls);

        h.Send(IntentKind.OpenScreenRequested, AppCommand.ShowAbout);
        Assert.Equal(Strings.Menu_About, h.Confirm?.Title);
    }
}
