using System.Windows;
using System.Windows.Threading;
using PickupLab.App.ViewModels;
using PickupLab.App.Views;
using PickupLab.Core;

namespace PickupLab.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            MessageBox.Show(args.ExceptionObject.ToString(), "Pickup Lab stopped", MessageBoxButton.OK, MessageBoxImage.Error);
        TaskScheduler.UnobservedTaskException += (_, args) => args.SetObserved();

        // Reading the config never writes it; a missing or unreadable file gives defaults.
        AppConfig config;
        try { config = AppConfigStore.Load(); }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not read the settings file ({AppConfigStore.Path}). Using the standard settings.\n\n{ex.Message}",
                "Pickup Lab", MessageBoxButton.OK, MessageBoxImage.Warning);
            config = new AppConfig();
        }

        var window = new MainWindow();
        var dialogs = new DialogService(window);
        var vm = new AppViewModel(config, dialogs);
        dialogs.App = vm;
        window.DataContext = vm;
        MainWindow = window;
        window.Show();
        vm.Start();
    }

    /// Errors are shown, not crashed on.
    static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(e.Exception.Message + "\n\n" + e.Exception.GetType().Name, "Something went wrong",
            MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }
}
