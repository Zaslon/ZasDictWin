using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Threading;
using ZasDictWin.Resources;
using ZasDictWin.Root;
using ZasDictWin.Services;
using ZasDictWin.Views;

namespace ZasDictWin.Tests;

/// <summary>本物の App.OnStartup を通しで走らせる。設定の読み込みから本体の表示、閉じるまでの配線を確かめる。</summary>
public class AppStartupTests
{
    // 起動処理は 1 プロセスに 1 度しか走らせられないので、確かめることはこの 1 件にまとめる。
    [Fact]
    public void Startup_ShowsTheShellWithSavedSettings_AndUserCanCloseIt() => AppThread.Run(() =>
    {
        var app = (App)Application.Current;
        Exception? failure = null;
        // App 自身も起動の途中から例外を受けて続行するので、先に控えないと失敗が見えない。
        DispatcherUnhandledExceptionEventHandler capture = (_, e) =>
        {
            failure ??= e.Exception;
            e.Handled = true;
        };
        app.DispatcherUnhandledException += capture;
        var (culture, defaultCulture) = (CultureInfo.CurrentUICulture, CultureInfo.DefaultThreadCurrentUICulture);
        // どれも既定値や AppThread が読み込んだものと変えておく。同じだと、設定が反映されなくても気づけない。
        new AppSettings { Language = "en", Theme = AppTheme.Light, WindowWidth = 1010, WindowHeight = 707 }.Save();
        try
        {
            AppThread.RunAppStartup();

            Assert.Null(failure);
            var shell = Assert.IsType<MainWindow>(AppRoot.Current.Shell);
            Assert.True(shell.IsVisible);
            Assert.Equal((1010, 707), (shell.Width, shell.Height));
            Assert.Equal("Maximize", AutomationProperties.GetName((DependencyObject)shell.FindName("MaximizeRestoreButton")));
            // Windows のハイコントラストがオンの端末では、設定よりそちらが優先される。
            var palette = ThemePalette.Build(SystemParameters.HighContrast ? PaletteKind.SystemHighContrast : PaletteKind.Light);
            Assert.Equal(((SolidColorBrush)palette["Ink"]).Color, ((SolidColorBrush)shell.Background).Color);

            shell.Close();

            Assert.False(shell.IsVisible);
            Assert.Null(AppRoot.Current.Shell);
        }
        finally
        {
            app.DispatcherUnhandledException -= capture;
            app.DispatcherUnhandledException -= app.OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException -= App.OnDomainUnhandledException;
            foreach (var window in app.Windows.OfType<MainWindow>().ToList()) window.CloseFromRoot();
            File.Delete(AppDataDir.Combine("settings.json"));
            // 言語と配色はテスト全体で共有する。
            Strings.SetLanguage(Languages.Default);
            (CultureInfo.CurrentUICulture, CultureInfo.DefaultThreadCurrentUICulture) = (culture, defaultCulture);
            ThemePalette.Load(app, AppTheme.Dark, highContrast: false);
        }
        AssertNobodyHandlesExceptions(app);
    });

    // App が受け口を増やしたのに上の後始末へ足し忘れると、後のテストの例外が黙って消える。
    private static void AssertNobodyHandlesExceptions(App app)
    {
        bool? alreadyHandled = null;
        DispatcherUnhandledExceptionEventHandler last = (_, e) =>
        {
            alreadyHandled = e.Handled;
            e.Handled = true;
        };
        app.DispatcherUnhandledException += last;
        try
        {
            app.Dispatcher.BeginInvoke(() => throw new InvalidOperationException("後始末の確認")).Wait();
        }
        finally
        {
            app.DispatcherUnhandledException -= last;
        }
        Assert.False(alreadyHandled);
    }
}
