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
}
