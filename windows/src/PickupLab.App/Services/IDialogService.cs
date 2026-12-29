namespace PickupLab.App.Services;

/// Windows the view models open. Implemented by Views/DialogService; keeps view models free of WPF windows.
public interface IDialogService
{
    /// tab: the header of the tab to open on ("Reports"), or null for the last one shown.
    void ShowSettings(string? tab = null);
    /// Opens a help topic ("user-guide.html#tone-map") in the Help window; focusSearch puts the cursor in its search box.
    void ShowHelp(string topic, bool focusSearch = false);
    void ShowAbout();
    /// The Tonefinder's software is too old: how to update it.
    void ShowFirmwareUpdate(ViewModels.FirmwareUpdateViewModel update);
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
    /// A question with several answers (Mac: confirmationDialog). Returns the chosen label, or null when cancelled.
    string? Choose(string title, string message, IReadOnlyList<string> choices);
    /// Several files at once (Import capture files). Null if cancelled.
    IReadOnlyList<string>? PickFiles(string filter, string? initial);
    /// Where to save a new file, starting in initialDir with defaultName filled in. Null if cancelled.
    string? PickSaveFile(string filter, string? initialDir, string defaultName);
    /// The Import backup review window, modal. True if the user clicked Import.
    bool ShowImportBackup(ViewModels.ImportBackupViewModel review);
    /// The Clean up window for one batch or several, modal.
    void ShowBatchCleanup(ViewModels.BatchCleanupViewModel cleanup);
}

public enum UpdatePromptChoice { Accept, Review, Later }

/// A line in a confirmation list. `Warn` lines are shown in orange.
public sealed record PromptLine(string Text, bool Warn = false);
