using CommunityToolkit.Mvvm.ComponentModel;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

/// Merging two pickups and splitting a capture off into its own pickup. Port of AppModel.merge / AppModel.split.
public sealed partial class AppViewModel
{
    /// Moves every capture of `source` into `target` and removes the source pickup (a backup is taken first).
    /// No confirmation and no toast, as on the Mac: Split on the pickup page undoes it.
    public async Task Merge(string target, string source)
    {
        if (SampleLibrary.IsSample(target) || SampleLibrary.IsSample(source)) return;
        var wasOpen = SelectedPickupId == source;
        try
        {
            var store = Service.Store;
            await Task.Run(() => store.MergePickups(target, source));
            Reload();
        }
        catch (Exception e) { ShowToast(e.Message); }
        if (wasOpen) SelectedPickupId = target;
    }

    /// The pickup being re-synced from the analyser, if any (the device serves one connection at a time).
    [ObservableProperty] private string? _resyncingPickup;

    /// Download a pickup's files again and replace its edited values with the analyser's (Mac: AppModel.resync).
    /// The pickup page asks first.
    public async Task Resync(string pickupId)
    {
        if (!DeviceConfigured) { ShowToast("Set the device address in Settings > Device"); return; }
        if (Measuring) { ShowToast(MeasuringNote); return; }
        if (Syncing || ResyncingPickup is not null) { ShowToast("Wait for the sync to finish, then try again"); return; }
        ResyncingPickup = pickupId;
        try
        {
            var r = await Service.ResyncAsync(pickupId);
            Reload();
            ShowToast(ResyncMessage(r, id => Library.View(id)?.Name ?? id));
        }
        catch (Exception e) { ShowToast("Not re-synced. " + e.Message); }
        finally { ResyncingPickup = null; }
    }

    public static string ResyncMessage(ResyncResult r, Func<string, string> name)
    {
        if (r.Error is { } e) return "Not re-synced. " + e;
        var parts = new List<string>
        {
            r.Added.Count == 0 ? "Re-synced: the analyser's copy was already in the library"
                               : "Re-synced: added the analyser's copy as the newest version",
        };
        if (r.ClearedFields.Count > 0)
            parts.Add($"{r.ClearedFields.Count} edited value{(r.ClearedFields.Count == 1 ? "" : "s")} went back to the analyser's");
        foreach (var (f, p) in r.Elsewhere)
            parts.Add($"the copy of {f.Replace(".txt", "")} is in {name(p)}; merge it from this page to bring it here");
        if (r.NotOnDevice.Count > 0) parts.Add("not on the analyser any more: " + string.Join(", ", r.NotOnDevice));
        return string.Join(". ", parts);
    }

    /// Moves one capture into a new pickup of its own. Does nothing when it's the pickup's only capture.
    public async Task Split(string captureId)
    {
        try
        {
            var store = Service.Store;
            if (await Task.Run(() => store.SplitCapture(captureId)) is { } id)
            {
                Reload();
                ShowToast($"Split into new pickup {id}");
            }
        }
        catch (Exception e) { ShowToast(e.Message); }
    }
}
