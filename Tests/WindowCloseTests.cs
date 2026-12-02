using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ZasDictWin.Mediator;
using ZasDictWin.Resources;
using ZasDictWin.Presenters;
using ZasDictWin.Root;
using ZasDictWin.ViewModels;
using ZasDictWin.Views;

namespace ZasDictWin.Tests;

/// <summary>
/// 利用者が × で閉じた窓（WM_CLOSE → OnClosing）は、裁定がその場で CloseFromRoot を呼び返してくる。
/// WPF は Closing の最中の Close() を例外にするので、実物の窓で通しで確かめる。
/// </summary>
public class WindowCloseTests
{
    /// <summary>App.OnStartup の WindowHostFactory と同じく、閉じる指示を窓へそのまま渡す。</summary>
    private sealed class PassThroughFactory : IHostFactory
    {
        public IUiHost OpenFloating(DockFloat host) => throw new NotSupportedException();
        public IUiHost OpenSettings(SettingsViewModel state) => throw new NotSupportedException();
        public IUiHost OpenStream() => throw new NotSupportedException();
        public IUiHost OpenCount() => throw new NotSupportedException();
        public void Close(IUiHost host) => host.CloseFromRoot();
    }

    // 窓の XAML が App.xaml のリソースを参照するので、App を持つスレッドで走らせる。
    [Fact]
    public void UserClosingSettingsWindow_ClosesWithoutThrowing() => AppThread.Run(() =>
        AssertUserCloseCloses((services, _) => new SettingsWindow(new SettingsViewModel(services.Settings, null, new Dictionary<string, string>(), false))));

    [Fact]
    public void UserClosingStreamAndCountWindows_ClosesWithoutThrowing() => AppThread.Run(() =>
    {
        AssertUserCloseCloses((_, _) => new StreamWindow(new StreamViewState()));
        AssertUserCloseCloses((_, _) => new CountWindow(new StreamViewState()));
    });

    [Fact]
    public void UserClosingFloatingWindow_ClosesWithoutThrowing() => AppThread.Run(() =>
        AssertUserCloseCloses((_, _) => new FloatingWindow(new DockFloat(new DockLeaf(99), new Rect(0, 0, 500, 300)))));

    [Fact]
    public void UserClosingMainWindow_ClosesAndKeepsItsSize() => AppThread.Run(() =>
    {
        var services = AssertUserCloseCloses((_, state) => new MainWindow(state) { Width = 1010, Height = 707 });

        Assert.Equal((1010, 707, false),
            (services.Settings.WindowWidth, services.Settings.WindowHeight, services.Settings.WindowMaximized));
    });

    [Fact]
    public void UserClosingMainWindow_WhileClosingIsNotDecided_StaysOpen() => AppThread.Run(() =>
    {
        var services = new StubServices();
        var state = new MainViewModel(services.Settings, () => { });
        // 窓の工場が無いので、閉じる指示は窓へ届かない。
        var root = AppRoot.Initialize(new AppMediator(services, state, state.Layout));
        var window = ShowOffScreen(new MainWindow(state));

        window.Close();

        Assert.True(window.IsVisible);
        Assert.Contains(window, root.Hosts);
        window.CloseFromRoot();
        Assert.DoesNotContain(window, root.Hosts);
    });

    [Fact]
    public void FloatingWindow_MaximizeButtonFollowsWindowState() => AppThread.Run(() =>
    {
        var services = new StubServices();
        var state = new MainViewModel(services.Settings, () => { });
        AppRoot.Initialize(new AppMediator(services, state, state.Layout));
        var window = new FloatingWindow(new DockFloat(new DockLeaf(99), new Rect(0, 0, 500, 300))) { ShowInTaskbar = false };
        var button = (Button)window.FindName("MaximizeRestoreButton");
        Assert.Equal(Strings.Common_Maximize, AutomationProperties.GetName(button));
        window.Show();
        try
        {
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Equal((WindowState.Maximized, Strings.Common_Restore),
                (window.WindowState, AutomationProperties.GetName(button)));

            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Equal((WindowState.Normal, Strings.Common_Maximize),
                (window.WindowState, AutomationProperties.GetName(button)));
        }
        finally
        {
            window.CloseFromRoot();
        }
    });

    private static StubServices AssertUserCloseCloses<T>(Func<StubServices, MainViewModel, T> create) where T : Window, IUiHost
    {
        var services = new StubServices();
        var state = new MainViewModel(services.Settings, () => { });
        var root = AppRoot.Initialize(new AppMediator(services, state, state.Layout));
        root.HostFactory = new PassThroughFactory();

        var window = create(services, state);
        var closed = false;
        window.Closed += (_, _) => closed = true;
        ShowOffScreen(window);
        Assert.Contains(window, root.Hosts);

            window.Close();

        Assert.True(closed);
        Assert.DoesNotContain(window, root.Hosts);
        return services;
    }

    private static T ShowOffScreen<T>(T window) where T : Window
    {
        window.ShowActivated = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -10000;
        window.Top = -10000;
        window.Show();
        return window;
    }
}
