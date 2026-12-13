namespace PickupLab.App.Services;

/// Windows the view models open. Implemented by Views/DialogService; keeps view models free of WPF windows.
public interface IDialogService
{
    void ShowSettings();
    void EditDeviceAddress();
    void ShowError(string title, string message);
    bool Confirm(string title, string message);
    void ShowText(string title, string text);
    string? PickFolder(string? initial);
    string? PickFile(string filter, string? initial);
    void OpenFolder(string path);
    /// Several files at once (Import capture files). Null if cancelled.
    IReadOnlyList<string>? PickFiles(string filter, string? initial);
    /// Where to save a new file, starting in initialDir with defaultName filled in. Null if cancelled.
    string? PickSaveFile(string filter, string? initialDir, string defaultName);
    /// The Import backup review window, modal. True if the user clicked Import.
    bool ShowImportBackup(ViewModels.ImportBackupViewModel review);
}
