using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

// The Tonefinder's software version is the first thing asked when Pickup Lab connects. Direct Control and Batch
// Measurement stay greyed out until it says it's new enough. If it's too old, FirmwareUpdateWindow says how to update.
// Everything else keeps working.
// (Mac: FirmwareUpdate.swift)
public sealed partial class AppViewModel
{
    /// The Tonefinder's software, asked on every connection.
    public FirmwareState Firmware { get; private set; } = FirmwareState.Unknown;
    public bool FirmwareOutdated => Firmware.IsOutdated;
    public bool FirmwareUsable => Firmware.IsCurrent;
    public bool FirmwareLocked => !FirmwareUsable;
    /// Segoe Fluent Icons: Download, or Wifi.
    public string FirmwareNoticeGlyph => FirmwareOutdated ? "\uE896" : "\uE701";
    public string FirmwareNoticeTitle => FirmwareOutdated ? "Update your Tonefinder to use this page" : Core.Firmware.WaitingTitle;
    public string FirmwareNoticeText => FirmwareOutdated ? FirmwareText : Core.Firmware.Waiting;
    public string FirmwareText => $"{Firmware.Text} {Core.Firmware.Short}";
    /// Beside the address on Direct Control, or null.
    public string? FirmwareLabel => Firmware.IsCurrent ? Firmware.Name : null;
    /// In the connection box, or null until the Tonefinder has answered.
    public string? DeviceSoftwareText => DeviceConfigured ? Firmware.Label : null;

    /// New software is being installed on the Tonefinder.
    public bool Updating { get; private set; }
    internal void SetUpdating(bool on) { Updating = on; MeasuringChanged(); }

    bool _firmwareAsked;
    bool _firmwarePromptShowing;

    static bool NeedsFirmware(AppSection? s) => s is AppSection.DirectControl or AppSection.BatchMeasurement;

    void SetFirmware(FirmwareState state)
    {
        Firmware = state;
        foreach (var n in new[] { nameof(Firmware), nameof(FirmwareOutdated), nameof(FirmwareUsable), nameof(FirmwareText), nameof(FirmwareLabel), nameof(DeviceSoftwareText),
                     nameof(FirmwareLocked), nameof(FirmwareNoticeGlyph), nameof(FirmwareNoticeTitle), nameof(FirmwareNoticeText) })
            OnPropertyChanged(n);
        foreach (var i in SidebarItems.Where(i => NeedsFirmware(i.Section))) i.Dimmed = FirmwareLocked;
        Direct.Changed();
        BatchRunner.Changed();
    }

    /// Asks the Tonefinder which software it has. No answer leaves what was known before, and throws.
    /// `ask` opens the update message even if it has been shown before.
    internal async Task CheckFirmware(bool ask = false, double timeout = DirectControlClient.Timeout, CancellationToken ct = default)
    {
        var host = HostKey(Config);
        var state = await new DirectControlClient(Config).FirmwareAsync(timeout, ct);
        if (host != HostKey(Config)) return; // the address changed meanwhile
        var before = Firmware;
        SetFirmware(state);
        if (state.IsOutdated)
        {
            // Once each time the app is opened, and not in the middle of an edit.
            if (ask || (!_firmwareAsked && !BusyEditing)) ShowFirmwareUpdate();
        }
        else
        {
            _firmwareAsked = false; // asks again if older software is put back
            if (before.IsOutdated) ShowToast($"{state.Text} Direct Control and Batch Measurement are ready.");
            if (!before.IsCurrent) _ = LookAgain();
        }
    }

    /// The batch page looks at the Tonefinder again once it's free.
    async Task LookAgain()
    {
        do { await Task.Delay(300); } while (DeviceWork is not null);
        if (Section == AppSection.BatchMeasurement) await BatchRunner.CheckDevice();
    }

    /// For launch and a changed address, when no sync does it.
    async Task CheckFirmwareIfFree()
    {
        if (!DeviceConfigured || Measuring || DeviceWork is not null) return;
        DeviceBusy = true;
        try { await CheckFirmware(); }
        catch (Exception) { } // the next sync says that it doesn't answer
        finally { DeviceBusy = false; }
    }

    /// Another address may be another Tonefinder. "Save and Sync" asks as part of the sync.
    async Task DeviceChanged()
    {
        _firmwareAsked = false;
        SetFirmware(FirmwareState.Unknown);
        await Task.Delay(300);
        await CheckFirmwareIfFree();
    }

    /// Opens the update message, after whatever is running now, so it never holds a sync open.
    [RelayCommand]
    void ShowFirmwareUpdate()
    {
        if (_firmwarePromptShowing) return;
        _firmwarePromptShowing = _firmwareAsked = true;
        _ = Dispatcher.CurrentDispatcher.InvokeAsync(() =>
        {
            try { Dialogs.ShowFirmwareUpdate(new FirmwareUpdateViewModel(this)); }
            finally { _firmwarePromptShowing = false; }
            // One question at a time: changed files found meanwhile are offered now.
            if (Section != AppSection.Updates) OfferUpdates(PendingUpdates);
        }, DispatcherPriority.Background);
    }
}

/// The update message: installs the software when asked, or says how to do it by hand.
public sealed partial class FirmwareUpdateViewModel : ObservableObject
{
    readonly AppViewModel app;

    [ObservableProperty] private bool _checking;
    [ObservableProperty] private string? _result;
    /// While it's being installed: which step, and how much has been sent (null when that isn't known).
    [ObservableProperty] private bool _updating;
    [ObservableProperty] private string _stepText = "";
    [ObservableProperty] private double _sent;
    [ObservableProperty] private bool _waiting = true;

    public FirmwareUpdateViewModel(AppViewModel app)
    {
        this.app = app;
        app.PropertyChanged += AppChanged;
    }

    void AppChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppViewModel.Syncing) or nameof(AppViewModel.DeviceBusy)) { OnPropertyChanged(nameof(CanUpdate)); OnPropertyChanged(nameof(UpdateNote)); }
    }
    public void Closed() => app.PropertyChanged -= AppChanged;

    public string Intro => $"{app.FirmwareText} Until then those two pages are greyed out. Everything else works as before.";
    public string DownloadText => $"Download {Firmware.FileName}.";
    /// Two underscores show one: a button takes a single one as a keyboard shortcut.
    public string DownloadLabel => $"Download {Firmware.Main.Replace("_", "__")}";
    public bool CanUpdate => !Checking && !Updating && app.DeviceWork is null;
    public string UpdateNote => app.Syncing ? "Waiting for the sync to finish…"
        : $"Pickup Lab downloads {Firmware.Name}, checks it, installs it and waits for the Tonefinder to restart.";
    partial void OnCheckingChanged(bool value) => OnPropertyChanged(nameof(CanUpdate));
    partial void OnUpdatingChanged(bool value) => OnPropertyChanged(nameof(CanUpdate));

    /// Set by the window to close itself.
    public Action? Close { get; set; }

    [RelayCommand] void Download() => Services.Shell.Open(Firmware.Download);
    [RelayCommand] void OpenPage() => Services.Shell.Open(app.Config.DeviceBaseDescription);

    /// Where the downloaded file is kept.
    static string Folder => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PickupLab", "Tonefinder software");

    /// Installs the new software. One attempt per press.
    [RelayCommand]
    async Task Update()
    {
        if (Updating || !app.DeviceConfigured) return;
        if ((app.Measuring ? AppViewModel.MeasuringNote : app.DeviceWork) is { } busy) { Result = busy; return; }
        if (!app.Dialogs.Confirm($"Update your Tonefinder to {Firmware.Name} now?",
                "It takes a few minutes, and the Tonefinder restarts by itself. Keep it switched on and close to the Wi-Fi until it's back. Your captures stay on it.")) return;
        // The question may have been open for a while.
        if ((app.Measuring ? AppViewModel.MeasuringNote : app.DeviceWork) is { } now) { Result = now; return; }
        Result = null;
        Show(FirmwareStep.Checking, 0);
        app.SetUpdating(true);
        Updating = true;
        var done = false;
        using var awake = new StayAwake();
        try
        {
            var outcome = await new FirmwareInstall(new FirmwareUpdater(app.Config)).RunAsync(() => FirmwareImage.FetchAsync(Folder), Show);
            done = outcome.Kind == FirmwareOutcomeKind.Updated;
            Result = outcome.Kind switch
            {
                FirmwareOutcomeKind.Refused => $"The Tonefinder didn't install the update. It keeps the software it has. It says: {outcome.Reason}",
                FirmwareOutcomeKind.Unchanged => "The Tonefinder is back with the software it had, so the update wasn't installed. You can try again, or follow the steps below.",
                FirmwareOutcomeKind.Silent => "The update was sent, but the Tonefinder hasn't come back yet. Look at its screen: if it's running, check its IP address there, then press Check again. If it isn't, switch it off and on. If that doesn't help, write to info@tonewinder.es about recovering it.",
                _ => null,
            };
        }
        catch (Exception e) { Result = e.Message; }
        finally { app.SetUpdating(false); Updating = false; }
        if (!done) return;
        try { await app.CheckFirmware(); } // unlocks the pages
        catch (Exception) { }
        Close?.Invoke();
        await app.RunSync(background: true);
    }

    void Show(FirmwareStep step, double part)
    {
        Sent = part;
        Waiting = step != FirmwareStep.Sending || part >= 1;
        StepText = step switch
        {
            FirmwareStep.Checking => "Checking the Tonefinder…",
            FirmwareStep.Downloading => $"Downloading {Firmware.Name} and checking it…",
            FirmwareStep.Sending => part < 1 ? $"Sending it to the Tonefinder… {(int)(part * 100)} %" : "The Tonefinder is checking it…",
            _ => "Waiting for the Tonefinder to restart. This can take a minute or two…",
        };
    }

    [RelayCommand]
    async Task Check()
    {
        if ((app.Measuring ? AppViewModel.MeasuringNote : app.DeviceWork) is { } busy) { Result = busy; return; }
        Checking = app.DeviceBusy = true;
        Result = null;
        try
        {
            await app.CheckFirmware();
            if (app.FirmwareOutdated)
            {
                OnPropertyChanged(nameof(Intro));
                Result = $"{app.Firmware.Text} It isn't updated yet.";
            }
            else Close?.Invoke();
        }
        catch (Exception e) { Result = $"The Tonefinder didn't answer. If it's still restarting, wait a minute and check again. {e.Message}"; }
        finally { Checking = app.DeviceBusy = false; }
    }
}
