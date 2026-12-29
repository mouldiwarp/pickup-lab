using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PickupLab.App.Services;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

public sealed record IntChoice(int Value, string Label);
public sealed record PaperChoice(Paper Value, string Label);

/// Settings window (SettingsView.swift). Edits a draft copy of AppConfig; Apply saves it with AppConfigStore.Save.
/// Fields bind straight to `Draft` (a plain object); after changing Draft in code, raise PropertyChanged(Draft).
public sealed partial class SettingsViewModel : ObservableObject
{
    readonly AppViewModel _app;

    [ObservableProperty] private AppConfig _draft;
    [ObservableProperty] private string _prefixesText = "";
    [ObservableProperty] private string? _testResult;
    [ObservableProperty] private bool _testing;
    [ObservableProperty] private string? _status;

    public SettingsViewModel(AppViewModel app)
    {
        _app = app;
        _draft = app.Config.Copy();
        _prefixesText = string.Join(", ", _draft.InGuitar.Prefixes);
    }

    /// The ? in the footer: help for the tab that's showing (a HelpTopics.ByKey key, e.g. "settingsDevice").
    public void OpenHelp(string key) => _app.Dialogs.ShowHelp(HelpTopics.ByKey.GetValueOrDefault(key, HelpTopics.Settings));

    /// The Maintenance tab has its own view model.
    public MaintenanceViewModel Maintenance => _maintenance ??= new MaintenanceViewModel(_app);
    MaintenanceViewModel? _maintenance;

    /// The Dropdowns tab keeps its own draft and Save lists / Discard buttons, as on the Mac.
    public DropdownsViewModel Dropdowns => _dropdowns ??= new DropdownsViewModel(_app, s => Status = s);
    DropdownsViewModel? _dropdowns;

    public string SettingsFilePath => AppConfigStore.Path;
    public string DefaultDataRoot => AppConfig.DefaultDataRoot;
    public DataPaths Paths => new(Draft);

    public IReadOnlyList<IntChoice> AutoSyncChoices { get; } =
    [
        new(0, "Off"), new(1, "Every minute"), new(2, "Every 2 minutes"), new(5, "Every 5 minutes"), new(10, "Every 10 minutes"),
        new(15, "Every 15 minutes"), new(30, "Every 30 minutes"), new(60, "Every hour"),
    ];

    public IReadOnlyList<IntChoice> FullCheckChoices { get; } =
    [
        new(0, "Off"), new(6, "Every 6 hours"), new(12, "Every 12 hours"), new(24, "Every day"), new(48, "Every 2 days"), new(168, "Every week"),
    ];

    public IReadOnlyList<PaperChoice> PaperChoices { get; } = [new(Paper.A4, Paper.A4.Label()), new(Paper.Letter, Paper.Letter.Label())];

    // Help texts, as in the Mac app (Windows wording where the Mac text names macOS).
    public string DataFolderHelp => "Holds db/ (captures, pickups, sync log) and config/ (dropdown lists). Changing it switches library; it does not move existing files.";
    public string LocationsHelp => "Raw captures are the untouched files from the device, filed by date, and are never overwritten. A snapshot of db/ and config/ is taken before every change.";
    public string DeviceHelp => "Syncing only reads: the file list (/serverFiles) and individual .txt captures. Files are deleted from the device only when you do it on the Device Files page. The device's reset and clock pages are never called, its upgrade page only when you press Update device, and no password is needed (the device login is only a browser-side check).";
    public string SyncHelp => "While Pickup Lab is open it checks the analyser's file list and downloads only files it hasn't got. Checks that find nothing new aren't written to the Sync Log.";
    public string FullCheckHelp => "The regular check compares file sizes. A full check downloads every file and compares checksums, so it also catches edits that kept the same size. It only reads from the device, waits for any sync in progress, and doesn't run in the first 2 minutes after opening. With \"Ask\" on, a changed copy of a capture you already have is held on the Updates page with a \"Data change detected\" prompt; nothing in your library changes until you accept it.";
    public string CapturesHelp => "Captures whose file name starts with one of these prefixes (case-insensitive) are treated as measured inside a guitar: always loaded, no unloaded sweep, highlighted in amber. Apply first, then re-apply to update existing captures.";
    public string LoadHelp => "Used by the Load Simulator and the report's \"In a typical guitar\" page.";

    public string LastFullCheckText => _app.Updates.LastFullCheckAt is { } t ? Fmt.Date(t) : "Never";

    void Changed() => OnPropertyChanged(nameof(Draft));

    // MARK: Storage

    [RelayCommand]
    void ChooseFolder(string? which)
    {
        var current = which switch
        {
            "data" => Draft.DataRoot, "raw" => Draft.RawFolder, "reports" => Draft.ReportsFolder, "backups" => Draft.BackupsFolder, _ => "",
        };
        if (_app.Dialogs.PickFolder(current.Length > 0 ? DataPaths.Resolve(current) : null) is not { } path) return;
        switch (which)
        {
            case "data": Draft.DataRoot = path; break;
            case "raw": Draft.RawFolder = path; break;
            case "reports": Draft.ReportsFolder = path; break;
            case "backups": Draft.BackupsFolder = path; break;
        }
        Changed();
    }

    [RelayCommand]
    void ResetFolder(string? which)
    {
        switch (which)
        {
            case "data": Draft.DataRoot = AppConfig.DefaultDataRoot; break;
            case "raw": Draft.RawFolder = ""; break;
            case "reports": Draft.ReportsFolder = ""; break;
            case "backups": Draft.BackupsFolder = ""; break;
        }
        Changed();
    }

    [RelayCommand]
    void ShowFolder(string? which)
    {
        var p = Paths;
        var path = which switch { "raw" => p.Raw, "reports" => p.Reports, "backups" => p.Backups, _ => p.Root };
        if (Directory.Exists(path)) _app.Dialogs.OpenFolder(path);
        else Status = $"That folder doesn't exist yet: {path}";
    }

    // MARK: Device

    [RelayCommand]
    async Task TestConnection()
    {
        if (_app.Measuring) { TestResult = AppViewModel.MeasuringNote; return; }
        Testing = _app.DeviceBusy = true;
        TestResult = "Connecting…";
        try { TestResult = await LibraryService.TestConnectionAsync(Draft.DeviceHost, Draft.DevicePort, Draft.ListTimeoutSeconds); }
        finally { Testing = _app.DeviceBusy = false; }
    }

    [RelayCommand]
    async Task FullCheckNow()
    {
        if (_app.Measuring) { Status = AppViewModel.MeasuringNote; return; }
        if (_app.Syncing || !_app.DeviceConfigured) return;
        Status = "Running a full check…";
        await _app.RunSync(full: true);
        Status = _app.LastSyncMessage;
        OnPropertyChanged(nameof(LastFullCheckText));
    }

    /// Uses the saved rule, like the Mac app: apply first, then re-apply.
    [RelayCommand]
    void ReapplyInGuitarRule()
    {
        try
        {
            var n = _app.Service.Store.ReapplyInGuitar(_app.Config.InGuitar);
            Status = $"{n} capture{(n == 1 ? "" : "s")} changed";
            _app.Reload();
        }
        catch (Exception e) { Status = e.Message; }
    }

    // MARK: Reports

    [RelayCommand]
    void ChooseLogo()
    {
        if (_app.Dialogs.PickFile("Images and PDF|*.png;*.jpg;*.jpeg;*.pdf;*.tif;*.tiff", null) is not { } p) return;
        Draft.LogoPath = p;
        Changed();
    }

    [RelayCommand]
    void ChooseBackground()
    {
        if (_app.Dialogs.PickFile("Images|*.png;*.jpg;*.jpeg;*.tif;*.tiff", null) is not { } p) return;
        Draft.BackgroundImagePath = p;
        Changed();
    }

    // MARK: Load model

    [RelayCommand]
    void RestoreStandardLoad()
    {
        Draft.Load = LoadParams.Standard;
        Changed();
    }

    // MARK: Apply / revert

    [RelayCommand]
    void Apply()
    {
        var c = Draft.Copy();
        c.DataRoot = c.DataRoot.Trim().Length > 0 ? c.DataRoot.Trim() : AppConfig.DefaultDataRoot;
        c.RawFolder = c.RawFolder.Trim(); c.ReportsFolder = c.ReportsFolder.Trim(); c.BackupsFolder = c.BackupsFolder.Trim();
        c.BackupsToKeep = Math.Clamp(c.BackupsToKeep, 1, 500);
        var (host, port) = LibraryService.ParseAddress(c.DeviceHost);
        c.DeviceHost = host;
        c.DevicePort = Math.Clamp(port ?? c.DevicePort, 1, 65535);
        c.ListTimeoutSeconds = Math.Clamp(c.ListTimeoutSeconds, 1, 60);
        c.DownloadTimeoutSeconds = Math.Clamp(c.DownloadTimeoutSeconds, 2, 120);
        c.Retries = Math.Clamp(c.Retries, 0, 5);
        c.DelayBetweenDownloadsMs = Math.Clamp(c.DelayBetweenDownloadsMs, 0, 5000);
        c.InGuitar.Prefixes = PrefixesText.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct().ToList();
        c.BackgroundOpacity = Math.Clamp(c.BackgroundOpacity, 0, 0.8);
        c.Load = new LoadParams(Math.Clamp(c.Load.CablePf, 0, 3000), Math.Clamp(c.Load.VolumeKohm, 0, 1000), Math.Clamp(c.Load.ToneKohm, 0, 1000),
            Math.Clamp(c.Load.ToneCapNf, 0, LoadParams.MaxToneCapNf), Math.Clamp(c.Load.AmpInputKohm, 100, 10000));
        if (!_app.ApplyConfig(c)) return;
        Draft = c.Copy();
        PrefixesText = string.Join(", ", Draft.InGuitar.Prefixes);
        Status = "Saved.";
    }

    [RelayCommand]
    void Revert()
    {
        Draft = _app.Config.Copy();
        PrefixesText = string.Join(", ", Draft.InGuitar.Prefixes);
        Status = null;
    }

    partial void OnDraftChanged(AppConfig value) => OnPropertyChanged(nameof(Paths));
}

/// The small "Tonefinder address" editor opened from the sidebar status panel.
public sealed partial class DeviceAddressViewModel : ObservableObject
{
    readonly AppViewModel _app;

    [ObservableProperty] private string _host;
    [ObservableProperty] private string _port;
    [ObservableProperty] private string? _testResult;
    [ObservableProperty] private bool _testing;

    public DeviceAddressViewModel(AppViewModel app)
    {
        _app = app;
        _host = app.Config.DeviceHost;
        _port = app.Config.DevicePort.ToString();
    }

    public string Help => "The IP the Tonefinder shows on its screen or in your router's list of devices. It can change when the router restarts.";

    /// Set by the window to close itself.
    public Action? Close { get; set; }

    (string Host, int Port) Parsed()
    {
        var (h, p) = LibraryService.ParseAddress(Host);
        var port = p ?? (int.TryParse(Port, out var n) && n is >= 1 and <= 65535 ? n : 80);
        return (h, port);
    }

    [RelayCommand]
    async Task Test()
    {
        var (h, p) = Parsed();
        if (_app.Measuring) { TestResult = AppViewModel.MeasuringNote; return; }
        Testing = _app.DeviceBusy = true;
        TestResult = "Connecting…";
        try { TestResult = await LibraryService.TestConnectionAsync(h, p, _app.Config.ListTimeoutSeconds); }
        finally { Testing = _app.DeviceBusy = false; }
    }

    [RelayCommand]
    void Save()
    {
        var (h, p) = Parsed();
        if (_app.SetDeviceAddress(h, p)) Close?.Invoke();
    }

    [RelayCommand]
    async Task SaveAndSync()
    {
        var (h, p) = Parsed();
        if (!_app.SetDeviceAddress(h, p)) return;
        Close?.Invoke();
        await _app.SyncCommand.ExecuteAsync(null);
    }

    [RelayCommand]
    void Cancel() => Close?.Invoke();
}
