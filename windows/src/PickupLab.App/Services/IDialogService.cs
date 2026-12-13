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

    /// "Data change detected" prompt after a sync (Mac: AppModel.updatePrompt). Returns what the user chose.
    UpdatePromptChoice AskAboutUpdates(string title, string message, string acceptLabel);
    /// Delete from library sheet. Null = cancelled; otherwise whether to also move the raw files to the Recycle Bin.
    bool? ConfirmLibraryDelete(string title, string message, IReadOnlyList<string> lines);
    /// Delete from device sheet. `lines` are the file names (Skipped = no verified backup, shown in orange).
    /// Returns the index of the chosen "Then" option, or null when cancelled.
    int? ConfirmDeviceDelete(string title, string message, IReadOnlyList<PromptLine> lines,
                             IReadOnlyList<string> thenOptions, int thenIndex, bool canDelete);
}

public enum UpdatePromptChoice { Accept, Review, Later }

/// A line in a confirmation list. `Warn` lines are shown in orange.
public sealed record PromptLine(string Text, bool Warn = false);
