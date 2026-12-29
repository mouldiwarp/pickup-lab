using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using PickupLab.App.Services;
using PickupLab.App.ViewModels;

namespace PickupLab.App.Views;

/// WPF side of IDialogService: owned windows, message boxes and file pickers.
public sealed class DialogService(Window owner) : IDialogService
{
    /// Set right after the AppViewModel is made (it needs this service first).
    public AppViewModel? App { get; set; }

    SettingsWindow? _settings;

    public void ShowSettings(string? tab = null)
    {
        if (App is null) return;
        if (_settings is { IsLoaded: true })
        {
            if (tab is not null) _settings.SelectTab(tab);
            _settings.Activate();
            return;
        }
        _settings = new SettingsWindow { Owner = owner, DataContext = new SettingsViewModel(App) };
        if (tab is not null) _settings.SelectTab(tab);
        _settings.Closed += (_, _) => _settings = null;
        _settings.Show();
    }

    public void ShowHelp(string topic, bool focusSearch = false)
    {
        if (App is null) return;
        var app = App;
        HelpWindow.Open(topic, focusSearch, app.Ui, app.ShowToast);
    }

    public void ShowAbout()
    {
        if (App is null) return;
        new AboutWindow { Owner = owner, DataContext = App }.ShowDialog();
    }

    public void ShowFirmwareUpdate(FirmwareUpdateViewModel update)
    {
        var w = new FirmwareUpdateWindow { Owner = owner, DataContext = update };
        update.Close = w.Close;
        w.ShowDialog();
    }

    public void EditDeviceAddress()
    {
        if (App is null) return;
        var vm = new DeviceAddressViewModel(App);
        var w = new DeviceAddressWindow { Owner = owner, DataContext = vm };
        vm.Close = w.Close;
        w.ShowDialog();
    }

    public void ShowError(string title, string message) =>
        MessageBox.Show(owner, message, title, MessageBoxButton.OK, MessageBoxImage.Warning);

    public bool Confirm(string title, string message) =>
        MessageBox.Show(owner, message, title, MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;

    public void ShowText(string title, string text)
    {
        var box = new TextBox
        {
            Text = text,
            IsReadOnly = true,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 12,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            TextWrapping = TextWrapping.NoWrap,
            AcceptsReturn = true,
            Margin = new Thickness(12),
        };
        new Window
        {
            Title = title,
            Owner = owner,
            Width = 720,
            Height = 600,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = box,
        }.Show();
    }

    public string? PickFolder(string? initial)
    {
        var d = new OpenFolderDialog();
        if (initial is not null && Directory.Exists(initial)) d.InitialDirectory = initial;
        return d.ShowDialog(owner) == true ? d.FolderName : null;
    }

    public string? PickFile(string filter, string? initial)
    {
        var d = new OpenFileDialog { Filter = filter, CheckFileExists = true };
        if (initial is not null && Directory.Exists(initial)) d.InitialDirectory = initial;
        return d.ShowDialog(owner) == true ? d.FileName : null;
    }

    public IReadOnlyList<string>? PickFiles(string filter, string? initial)
    {
        var d = new OpenFileDialog { Filter = filter, CheckFileExists = true, Multiselect = true };
        if (initial is not null && Directory.Exists(initial)) d.InitialDirectory = initial;
        return d.ShowDialog(owner) == true ? d.FileNames : null;
    }

    public string? PickSaveFile(string filter, string? initialDir, string defaultName)
    {
        var d = new SaveFileDialog { Filter = filter, FileName = defaultName, OverwritePrompt = true, AddExtension = true };
        if (initialDir is not null && Directory.Exists(initialDir)) d.InitialDirectory = initialDir;
        return d.ShowDialog(owner) == true ? d.FileName : null;
    }

    public bool ShowImportBackup(ImportBackupViewModel review)
    {
        // Owned by whichever window is active (Settings, or the main window at launch).
        var w = new ImportBackupWindow { Owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(x => x.IsActive) ?? owner, DataContext = review };
        review.Close = ok => { w.DialogResult = ok; };
        return w.ShowDialog() == true;
    }

    public void ShowBatchCleanup(BatchCleanupViewModel cleanup)
    {
        var w = new BatchCleanupWindow { Owner = owner, DataContext = cleanup };
        cleanup.Close = w.Close;
        w.ShowDialog();
    }

    public void OpenFolder(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true }); }
        catch (Exception ex) { ShowError("Could not open the folder", ex.Message); }
    }

    public UpdatePromptChoice AskAboutUpdates(string title, string message, string acceptLabel) =>
        PromptWindows.AskAboutUpdates(owner, title, message, acceptLabel);

    public bool? ConfirmLibraryDelete(string title, string message, IReadOnlyList<string> lines) =>
        PromptWindows.ConfirmLibraryDelete(owner, title, message, lines);

    public string? Choose(string title, string message, IReadOnlyList<string> choices) =>
        PromptWindows.Choose(owner, title, message, choices);

    public int? ConfirmDeviceDelete(string title, string message, IReadOnlyList<PromptLine> lines,
                                    IReadOnlyList<string> thenOptions, int thenIndex, bool canDelete) =>
        PromptWindows.ConfirmDeviceDelete(owner, title, message, lines, thenOptions, thenIndex, canDelete);
}
