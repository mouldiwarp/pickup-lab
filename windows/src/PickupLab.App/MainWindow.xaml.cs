using System.Windows;
using PickupLab.Core;

namespace PickupLab.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        var cfg = AppConfigStore.Load();
        Status.Text = $"Pickup Lab for Windows\nData folder: {new DataPaths(cfg).Root}\nDevice: {cfg.DeviceBaseDescription}";
    }
}
