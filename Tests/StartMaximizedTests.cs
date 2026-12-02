using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using ZasDictWin.Mediator;
using ZasDictWin.Resources;
using ZasDictWin.Root;
using ZasDictWin.ViewModels;
using ZasDictWin.Views;

namespace ZasDictWin.Tests;

/// <summary>前回最大化して閉じた本体を、App.OnStartup と同じ順（Show より前に最大化）で開く。</summary>
public class StartMaximizedTests
{
    [Fact]
    public void StartingMaximized_ShowsRestoreButton_AndSettingsKeepTheRestoreSize() => AppThread.Run(() =>
    {
        var services = new StubServices();
        services.Settings.WindowMaximized = true;
        var state = new MainViewModel(services.Settings, () => { });
        var mediator = new AppMediator(services, state, state.Layout);
        var commands = new List<HostCommand>();
        mediator.HostCommandIssued += commands.Add;
        var root = AppRoot.Initialize(mediator);

        var window = new MainWindow(state) { ShowInTaskbar = false };
        root.ViewCommandIssued += command =>
        {
            if (command is HostCommand.ApplyShellSize size) window.ApplyShellSize(size.Width, size.Height, size.Maximize);
        };
        mediator.Start();
        try
        {
            window.Show();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);   // Loaded を待つ

            Assert.Equal(WindowState.Maximized, window.WindowState);
            var button = (Button)window.FindName("MaximizeRestoreButton");
            Assert.Multiple(
                () => Assert.Equal(Strings.Common_Restore, AutomationProperties.GetName(button)),
                () => Assert.Same(window.FindResource("Icon_filter_none"), button.Content),
                () =>
                {
                    window.RaiseIntent(IntentKind.SettingsRequested);
                    commands.OfType<HostCommand.OpenSettings>().Single().State.WindowWidth = 1600;
                    window.RaiseIntent(IntentKind.SettingsApplyRequested);
                    Assert.Equal(1600, services.Settings.WindowWidth);
                    Assert.True(double.IsNaN(commands.OfType<HostCommand.ApplyShellSize>().Last().Width));
                });
        }
        finally
        {
            window.CloseFromRoot();
        }
    });
}
