namespace PickupLab.App.ViewModels;

/// Merging two pickups and splitting a capture off into its own pickup. Port of AppModel.merge / AppModel.split.
public sealed partial class AppViewModel
{
    /// Moves every capture of `source` into `target` and removes the source pickup (a backup is taken first).
    /// No confirmation and no toast, as on the Mac: Split on the pickup page undoes it.
    public async Task Merge(string target, string source)
    {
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
