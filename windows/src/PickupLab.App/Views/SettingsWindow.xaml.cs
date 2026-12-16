using System.Windows;
using PickupLab.App.ViewModels;

namespace PickupLab.App.Views;

public partial class SettingsWindow : Window
{
    /// HelpTopics.ByKey keys for the tabs, in tab order (the Mac's Settings tabs map the same way).
    static readonly string[] TabTopics =
        ["settingsStorage", "settingsDevice", "settingsCaptures", "settingsReports", "settingsLoadModel", "settingsDropdowns", "settingsMaintenance"];

    public SettingsWindow() => InitializeComponent();

    /// Shows the tab with this header ("Reports"), e.g. from the Reports page's logo hint.
    public void SelectTab(string header)
    {
        foreach (var item in Tabs.Items.OfType<System.Windows.Controls.TabItem>())
            if (item.Header as string == header) { Tabs.SelectedItem = item; return; }
    }

    void Help_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not SettingsViewModel vm) return;
        var i = Tabs.SelectedIndex;
        vm.OpenHelp(i >= 0 && i < TabTopics.Length ? TabTopics[i] : "settings");
    }
}
