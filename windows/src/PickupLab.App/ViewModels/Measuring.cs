using System.IO;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

// Measuring from the app (Measuring.swift).
//
// Direct Control and Batch Measurement both start measurements on the Tonefinder. While one is running, or its result
// hasn't arrived, `AppViewModel.Measuring` is true and nothing else talks to the device.

/// Keeps the PC awake while it waits: a sleeping PC would miss the result until it woke. Windows keeps the setting per
/// thread, so it's made and disposed on the UI thread.
sealed class StayAwake : IDisposable
{
    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
    const uint Continuous = 0x80000000, SystemRequired = 1;
    public StayAwake() => _ = SetThreadExecutionState(Continuous | SystemRequired);
    public void Dispose() => _ = SetThreadExecutionState(Continuous);
}

public sealed partial class AppViewModel
{
    public DirectRunner Direct { get; private set; } = null!;
    public BatchRunner BatchRunner { get; private set; } = null!;

    /// The Tonefinder is measuring or being updated: nothing else may talk to it.
    public bool Measuring => Direct.Active || BatchRunner.Active || Updating;
    public const string MeasuringNote = "The Tonefinder is busy with a measurement or an update. Try again when it has finished.";

    /// Device Files or a connection test is using the device.
    [ObservableProperty] private bool _deviceBusy;

    /// Anything that isn't a measurement and uses the device now. It serves one connection at a time.
    public string? DeviceWork =>
        Syncing || ResyncingPickup is not null || DeviceBusy || Updating ? "Wait for the current device operation to finish." : null;

    internal DirectMeasurement Measurement(TimeSpan? limit = null)
    {
        // For testing against tools/demo/fakedevice.py: PICKUPLAB_POLL=<seconds> shortens the wait between looks.
        TimeSpan? poll = double.TryParse(Environment.GetEnvironmentVariable("PICKUPLAB_POLL"), System.Globalization.CultureInfo.InvariantCulture, out var s) && s > 0
            ? TimeSpan.FromSeconds(s) : null;
        return new DirectMeasurement(new DirectControlClient(Config), new DeviceClient(Config), poll, limit);
    }

    /// Tells someone away from the screen that a measurement has ended.
    internal void Play(MeasuringSound s)
    {
        if (!Config.MeasuringSounds) return;
        // A PC without a sound device isn't an error.
        try
        {
            _sound?.Dispose();
            _sound = new System.Media.SoundPlayer(new MemoryStream(MeasuringSounds.Wav(s)));
            _sound.Play();
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or ExternalException) { }
    }
    System.Media.SoundPlayer? _sound;

    internal void MeasuringChanged() => OnPropertyChanged(nameof(Measuring));

    /// What closing the app now would leave behind, or null. The result isn't lost: it stays on the Tonefinder.
    public string? ClosingWarning => Updating
        ? "Pickup Lab is updating your Tonefinder. Wait until it has finished. If you close Pickup Lab during the upload, the update isn't installed and the Tonefinder keeps the software it has.\n\nClose Pickup Lab?"
        : !Direct.Waiting && BatchRunner.Phase != BatchPhase.Measuring ? null
        : "If you close Pickup Lab now, the measurement carries on. "
          + (Direct.Waiting ? "Next time, open Direct Control and press Check Tonefinder to fetch the result."
                            : "Next time, the batch opens where you left it and you can fetch the result.")
          + "\n\nClose Pickup Lab?";
}

/// The Direct Control page: one measurement at a time, straight into the library.
public sealed class DirectRunner(AppViewModel app) : ObservableObject
{
    string _name = "New_capture";
    DirectMode _mode = DirectMode.Pickup;
    CancellationTokenSource? _cts;

    public string Name { get => _name; set { _name = value; Changed(); } }
    public DirectMode Mode { get => _mode; set { _mode = value; Changed(); } }
    public string Message { get; private set; } = "Check the Tonefinder before starting your first measurement.";
    public bool IsError { get; private set; }
    public bool Ready { get; private set; }
    public bool Working { get; private set; }
    /// The measurement whose result hasn't arrived.
    public DirectJob? Job { get; private set; }
    public DateTime? StartedAt { get; private set; }
    /// The pickup the last result went to.
    public string? Result { get; private set; }

    public bool Active => Working || Job is not null;
    public bool Waiting => Working && StartedAt is not null;
    public bool NameOk => DirectControlClient.IsCaptureName(Name);
    public bool CanStart => Ready && app.FirmwareUsable && !Active && NameOk && app.DeviceWork is null && !app.BatchRunner.Active;

    internal void Changed() { OnPropertyChanged(string.Empty); app.MeasuringChanged(); }
    void Say(string m, bool error = false) { (Message, IsError) = (m, error); Changed(); }

    async Task Work(Func<CancellationToken, Task> work)
    {
        using var cts = _cts = new CancellationTokenSource();
        Working = true;
        Ready = false;
        try { await work(cts.Token); }
        finally { (_cts, Working, StartedAt) = (null, false, null); Changed(); }
    }

    public async Task Check()
    {
        if (Working) return;
        if (!app.DeviceConfigured) { Say("Set the Tonefinder's address first.", true); return; }
        if (app.BatchRunner.Active) { Say("Batch Measurement is using the Tonefinder.", true); return; }
        if (app.DeviceWork is { } busy) { Say(busy, true); return; }
        await Work(async ct =>
        {
            Say("Looking for the Tonefinder…");
            try
            {
                await app.CheckFirmware(ask: Job is null, ct: ct);
                // A result that's still on the Tonefinder can be fetched whatever its software.
                if (app.FirmwareOutdated && Job is null) { Say(Firmware.Short, true); return; }
                var s = await new DirectControlClient(app.Config).StatusAsync(ct);
                // Started before the app was opened, or by another computer.
                if (Job is null && s.State != DirectState.Idle)
                    Job = new DirectJob(s.Boot, s.Id, s.Mode ?? DirectMode.Pickup, s.File.Length > 4 ? s.File[..^4] : "");
                if (Job is { } j) { await Wait(j, false, ct); Chime(ct); return; }
                Ready = !s.Busy;
                Say(Ready ? "Ready. Connect the pickup or guitar and place the exciter, then start."
                          : "The Tonefinder is busy. Finish what it's doing, then check again.", !Ready);
            }
            catch (Exception) when (ct.IsCancellationRequested) { Say("Stopped looking."); }
            catch (Exception e) { Say(e.Message + (Job is null ? "" : " The last measurement may still be running, so check again later."), true); }
        });
    }

    public async Task Start()
    {
        if (!CanStart) return;
        var (name, mode) = (Name, Mode);
        Result = null;
        await Work(async ct =>
        {
            Say("Asking the Tonefinder…");
            try
            {
                var direct = app.Measurement();
                var ready = await direct.PrepareAsync(name);
                if (ready.NameTaken) { Ready = true; Say($"{name} is already on the Tonefinder. Use a new name.", true); return; }
                if (ready.Boot is not { } boot) { Say(ready.Problem ?? "", true); return; }
                var j = Job = new DirectJob(boot, DirectJob.NewId(), mode, name);
                if (await direct.StartAsync(j) is { } refused) { Job = null; Say(refused, true); return; }
                await Wait(j, true, ct);
            }
            catch (Exception e) { Say(e.Message, true); }
            finally { Chime(ct); }
        });
    }

    /// Not after Stop waiting: the user is at the screen, and nothing has ended.
    void Chime(CancellationToken ct)
    {
        if (!ct.IsCancellationRequested) app.Play(IsError ? MeasuringSound.Problem : MeasuringSound.Done);
    }

    /// Stops looking. The Tonefinder carries on: only its touchscreen can stop it.
    public void StopWaiting() => _cts?.Cancel();

    async Task Wait(DirectJob j, bool justStarted, CancellationToken ct)
    {
        StartedAt = DateTime.Now;
        Say("The Tonefinder is measuring. Its Wi-Fi is off until it has finished.");
        var (store, rule) = (app.Service.Store, app.Config.InGuitar);
        try
        {
            string? pickup = null;
            DirectOutcome outcome;
            using (new StayAwake())
                outcome = await app.Measurement().WaitAsync(j, justStarted, async (file, data) =>
                    pickup = (await Task.Run(() => store.ImportMeasured(data, file, rule, backupReason: "before measuring " + file))).PickupId, ct);
            if (outcome != DirectOutcome.Waiting) Job = null;
            switch (outcome)
            {
                case DirectOutcome.Completed:
                    app.Reload();
                    (Result, Ready) = (pickup, true);
                    Say("Done. It's in your library, and still on the Tonefinder.");
                    break;
                case DirectOutcome.Stopped: Say("The measurement was stopped or failed, and nothing was saved. Look at the Tonefinder, then check again.", true); break;
                case DirectOutcome.NotRecorded: Say("The Tonefinder has no record of this measurement. Look at its screen, then check again.", true); break;
                case DirectOutcome.Unusable: Say("The Tonefinder saved a file without complete curves, so it isn't in your library. Measure again under a new name.", true); break;
                default: Say("Still no result. When the Tonefinder is back on Wi-Fi, check again. Nothing will be measured twice.", true); break;
            }
        }
        catch (OperationCanceledException) { Say("Stopped waiting. The Tonefinder may still be measuring: check again to fetch the result."); }
        catch (Exception e) { Say($"The result couldn't be saved: {e.Message} It's still on the Tonefinder, so check again.", true); }
    }
}

public enum BatchPhase { Ready, Checking, Measuring, Problem, Result }

/// Batch Measurement: the batch in progress, one pickup at a time. Each measurement is started by the user.
public sealed class BatchRunner(AppViewModel app) : ObservableObject
{
    CancellationTokenSource? _cts;
    bool _stopped;
    int? _shown;

    public BatchJob? Job { get; private set; }
    public BatchPhase Phase { get; private set; } = BatchPhase.Ready;
    public string Notice { get; private set; } = "";
    public DateTime? StartedAt { get; private set; }
    /// An earlier pickup's result shown in the table, by position.
    public int? Shown { get => _shown; set { _shown = value; Changed(); } }

    // The device as the setup page last saw it.
    public IReadOnlyCollection<string>? DeviceFiles { get; private set; }
    public string DeviceText { get; private set; } = "";
    public bool DeviceReady { get; private set; }
    public bool CheckingDevice { get; private set; }

    public bool Working => Phase is BatchPhase.Checking or BatchPhase.Measuring;
    public bool Active => CheckingDevice || (Job is not null && (Working || Job.Pending is not null));

    /// The batch so far, judged from the results in the job.
    public BatchView? View => Job is not { } j ? null
        : new BatchView(j.Id, j.Batch, app.Library.Captures.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First().PickupId), new HashSet<string>());

    internal void Changed() { OnPropertyChanged(string.Empty); app.MeasuringChanged(); }
    void Set(BatchPhase phase, string notice = "") { (Phase, Notice) = (phase, notice); Changed(); }

    /// Picks up the batch left in progress when the app was last closed.
    public void Resume()
    {
        if (Working) return;
        Job = BatchJob.Load(app.Service.Paths.Root);
        _shown = null;
        Set(Job is not { } j ? BatchPhase.Ready : j.Pending is not null ? BatchPhase.Problem : j.Unit.Runs.Count == 0 ? BatchPhase.Ready : BatchPhase.Result);
        app.BatchJobChanged();
    }

    public async Task CheckDevice()
    {
        if (CheckingDevice || Job is not null) return;
        DeviceReady = false;
        void Say(string s) { DeviceText = s; Changed(); }
        if (!app.DeviceConfigured) { Say("Set the Tonefinder's address in the sidebar."); return; }
        if (app.Direct.Active) { Say("Direct Control is using the Tonefinder."); return; }
        if (app.DeviceWork is { } busy) { Say(busy); return; }
        CheckingDevice = true;
        Say("Looking for the Tonefinder…");
        try
        {
            await app.CheckFirmware();
            if (app.FirmwareOutdated) { DeviceText = Firmware.Short; return; }
            var s = await new DirectControlClient(app.Config).StatusAsync();
            DeviceFiles = (await new DeviceClient(app.Config).ListAsync()).Select(f => f.Name).ToList();
            if (s.State != DirectState.Idle) DeviceText = "The Tonefinder holds another measurement. Open Direct Control and check it there.";
            else if (s.Busy) DeviceText = "The Tonefinder is busy. Finish what it's doing, then check again.";
            else (DeviceText, DeviceReady) = ("Tonefinder ready", true);
        }
        catch (Exception e) { DeviceText = e.Message; }
        finally { CheckingDevice = false; Changed(); }
    }

    public async Task Start(BatchPlan plan, PickupView reference)
    {
        await CheckDevice();
        if (Job is not null || !DeviceReady || plan.SpaceProblem(DeviceFiles, app.Library.Captures.Select(c => c.FileName)) is not null) return;
        var batch = Batch.Start(plan, reference);
        var store = app.Service.Store;
        Begin(await Task.Run(() => store.NewBatchId(batch)), batch);
    }

    /// Carries on with a batch that has pickups left to measure.
    public void CarryOn(BatchView b)
    {
        if (Job is not null || b.Count(null) == 0) return;
        // A copy: the library's own stays as saved until there's a new result.
        var batch = Batch.Read(JsonFile.Serialize(b.Batch));
        batch.Finished = false;
        Begin(b.Id, batch);
        app.ShowBatches();
    }

    void Begin(string id, Batch batch)
    {
        Job = BatchJob.Create(app.Service.Paths.Root, id, batch);
        _shown = null;
        Save();
        Set(BatchPhase.Ready);
        app.BatchJobChanged();
    }

    /// The next step is a new measurement, and the Tonefinder's software is too old for it.
    public bool NeedsUpdate => Phase == BatchPhase.Ready && app.FirmwareOutdated;

    /// The big button, and the space bar.
    public async Task Primary()
    {
        if (Job is not { } j || NeedsUpdate) return;
        _shown = null;
        _stopped = false;
        switch (Phase)
        {
            case BatchPhase.Ready: await Measure(); Chime(); break;
            case BatchPhase.Problem: await CheckAgain(); Chime(); break;
            case BatchPhase.Result:
                if (j.NextUnmeasured is not { } next) { await Finish(); return; }
                j.Current = next;
                Save();
                Set(BatchPhase.Ready);
                break;
        }
    }

    public void MeasureAgain()
    {
        if (Phase != BatchPhase.Result) return;
        _shown = null;
        Set(BatchPhase.Ready);
    }

    /// The current pickup's result, or that there isn't one. Not after Stop waiting: the user is at the screen.
    void Chime()
    {
        if (_stopped || Job is not { } j) return;
        app.Play(MeasuringSounds.For(Phase == BatchPhase.Result && Notice == "" ? View?.Units[j.Current].Verdict : null));
    }

    /// Stops looking, not the Tonefinder.
    public void StopWaiting() { _stopped = true; _cts?.Cancel(); }

    async Task Measure()
    {
        if (Job is not { Pending: null } j) return;
        if (j.NextName is not { } name) { Set(Phase, "This pickup has been measured too often for another name. End the batch, or go on to the next pickup."); return; }
        if (!app.DeviceConfigured) { Set(Phase, "Set the Tonefinder's address in the sidebar."); return; }
        if ((app.Direct.Active ? "Direct Control is using the Tonefinder." : app.DeviceWork) is { } busy) { Set(Phase, busy); return; }
        Set(BatchPhase.Checking);
        var direct = app.Measurement();
        try
        {
            var ready = await direct.PrepareAsync(name, j.FinishedJob);
            if (ready.NameTaken)
            {
                j.Skipped.Add(name);
                Save();
                Set(BatchPhase.Ready, $"{name} is already on the Tonefinder." + (j.NextName is { } other ? $" This pickup will be saved as {other} instead." : ""));
                return;
            }
            if (ready.Boot is not { } boot) { Set(BatchPhase.Ready, ready.Problem ?? ""); return; }
            var pending = new DirectJob(boot, DirectJob.NewId(), DirectMode.Pickup, name);
            j.Pending = pending;
            // Saved before the start is sent: after a crash the app asks for this result instead of measuring twice.
            try { j.Save(); } catch { j.Pending = null; throw; }
            StartedAt = DateTime.Now;
            Set(BatchPhase.Measuring);
            if (await direct.StartAsync(pending) is { } refused)
            {
                (j.Pending, StartedAt) = (null, null);
                Save();
                Set(BatchPhase.Ready, refused);
                return;
            }
            await Wait(pending, direct, true);
        }
        catch (Exception e) { StartedAt = null; Set(BatchPhase.Ready, "Couldn't start: " + e.Message); }
    }

    async Task CheckAgain()
    {
        if (Job?.Pending is not { } pending) return;
        if (app.DeviceWork is { } busy) { Set(Phase, busy); return; }
        Set(BatchPhase.Checking);
        await Wait(pending, app.Measurement(TimeSpan.Zero), false);
    }

    async Task Wait(DirectJob pending, DirectMeasurement direct, bool justStarted)
    {
        if (Job is not { } j) return;
        var (store, rule) = (app.Service.Store, app.Config.InGuitar);
        var reason = j.BackedUp ? null : "before batch " + j.Batch.Title;
        using var cts = _cts = new CancellationTokenSource();
        var (phase, notice) = (BatchPhase.Problem, "");
        try
        {
            DirectOutcome outcome;
            using (new StayAwake())
                outcome = await direct.WaitAsync(pending, justStarted, async (_, data) =>
                {
                    var c = await Task.Run(() => store.ImportMeasured(data, pending.Name + ".txt", rule, j.Batch.Plan.Details, reason));
                    // Before the Tonefinder is told the result arrived.
                    j.Record(c, pending.Name);
                    j.Save();
                    await Task.Run(() => store.SaveBatch(j.Batch, j.Id));
                }, cts.Token);
            if (outcome == DirectOutcome.Completed) phase = BatchPhase.Result;
            else if (outcome != DirectOutcome.Waiting)
            {
                j.Pending = null;
                if (outcome == DirectOutcome.Unusable) j.Skipped.Add(pending.Name);
                Save();
                phase = BatchPhase.Ready;
                notice = outcome switch
                {
                    DirectOutcome.Stopped => "The measurement was stopped or failed, and nothing was saved. Look at the Tonefinder, then measure again.",
                    DirectOutcome.NotRecorded => "The Tonefinder has no record of this measurement. Look at its screen, then measure again.",
                    _ => $"{pending.Name} was saved on the Tonefinder without complete curves, so it isn't used. Measure this pickup again.",
                };
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            // Recorded in the job but not in the data folder: the job is kept, and written again after the next result.
            phase = j.Pending is null ? BatchPhase.Result : BatchPhase.Problem;
            notice = "The result couldn't be saved: " + e.Message;
        }
        (_cts, StartedAt) = (null, null);
        app.Reload();
        Set(phase, notice);
    }

    /// Ends the batch and opens its summary. Pickups not measured stay on it, so it can be continued.
    public async Task Finish()
    {
        if (Working || Job is not { } j) return;
        j.Batch.Finished = true;
        var measured = j.Batch.Measurements > 0;
        if (measured)
        {
            var store = app.Service.Store;
            try { await Task.Run(() => store.SaveBatch(j.Batch, j.Id)); }
            catch (Exception e) { app.ShowToast("Couldn't save the batch: " + e.Message); return; }
        }
        try { File.Delete(BatchJob.FilePath); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        Job = null;
        _shown = null;
        Set(BatchPhase.Ready);
        app.Reload();
        if (measured && app.Section == AppSection.BatchMeasurement) app.OpenBatch(j.Id);
        else app.BatchJobChanged();
    }

    void Save()
    {
        try { Job?.Save(); }
        catch (Exception e) { app.ShowToast("Couldn't save the batch in progress: " + e.Message); }
    }
}
