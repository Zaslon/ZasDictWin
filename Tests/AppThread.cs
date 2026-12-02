using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Threading;

namespace ZasDictWin.Tests;

/// <summary>
/// 本物の App（App.xaml のリソース）を要るテストの実行場所。Application は 1 プロセスに 1 つで、
/// そのリソースは作ったスレッドからしか引けないので、専用の STA スレッドを 1 本だけ立てて使い回す。
/// </summary>
internal static class AppThread
{
    private static readonly Lazy<Dispatcher> Dispatcher = new(Start);

    public static void Run(Action body) => Dispatcher.Value.Invoke(body);

    private static DispatcherOperation? _startup;

    /// <summary>保留してある本物の起動処理（App.OnStartup）を走らせる。<see cref="Run"/> の中から一度だけ呼ぶ。</summary>
    public static void RunAppStartup()
    {
        var startup = _startup ?? throw new InvalidOperationException("起動処理は 1 プロセスに 1 度しか走らせられない。");
        _startup = null;
        startup.Priority = DispatcherPriority.Normal;
        startup.Wait();
    }

    private static Dispatcher Start()
    {
        Dispatcher? dispatcher = null;
        ExceptionDispatchInfo? failure = null;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            try
            {
                var app = CreateAppWithoutStartup();
                app.InitializeComponent();
                ZasDictWin.Views.ThemePalette.Load(app, ZasDictWin.Services.AppTheme.Dark, highContrast: false);
                HideWindows(app);
                dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            }
            catch (Exception ex)
            {
                failure = ExceptionDispatchInfo.Capture(ex);
                return;
            }
            finally
            {
                ready.Set();
            }
            System.Windows.Threading.Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        failure?.Throw();
        return dispatcher!;
    }

    // Application のコンストラクタは OnStartup を Dispatcher に予約する。そのままメッセージループを回すと、
    // 本物の本体の窓が開いてテストが終わるまで残り、AppRoot も差し替わる。App の派生クラスで OnStartup を
    // 空にする手は使えない（別アセンブリの型には App.xaml を読み込めない）。
    private static App CreateAppWithoutStartup()
    {
        var posted = new List<DispatcherOperation>();
        void OnPosted(object sender, DispatcherHookEventArgs e) => posted.Add(e.Operation);

        var hooks = System.Windows.Threading.Dispatcher.CurrentDispatcher.Hooks;
        hooks.OperationPosted += OnPosted;
        // 既定のままだと、テストが最後の窓を閉じたところで共有の App が終了する。
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        hooks.OperationPosted -= OnPosted;

        // 予約は WPF の内部の作りなので、変わったら別の処理を止めてしまう前に気づけるようにする。
        if (posted.Count != 1)
            throw new InvalidOperationException($"new App() の予約が 1 件ではなく {posted.Count} 件ある。起動処理を見分けられない。");
        _startup = posted[0];
        _startup.Priority = DispatcherPriority.Inactive;
        return app;
    }

    // 窓はどれも FramelessWindow を StaticResource で引く。App 直下の辞書は Theme.xaml より先に引かれるので、
    // ここで差し替えれば、起動処理が自分で作る窓にも掛かる。
    private static void HideWindows(App app)
    {
        var style = new Style(typeof(Window), (Style)app.FindResource("FramelessWindow"));
        style.Setters.Add(new Setter(HiddenWindow.IsHiddenProperty, true));
        app.Resources["FramelessWindow"] = style;
    }
}
