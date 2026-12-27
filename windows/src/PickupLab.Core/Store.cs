// C# counterpart of Sources/PickupLabCore/Store.swift (the Store actor). The static helpers (`Sync`) are in Sync.cs,
// and backup files (export / open / merge) in BackupArchive.cs.
using System.Text;
using System.Text.RegularExpressions;

namespace PickupLab.Core;

public sealed class SyncOptions
{
    /// Background polls set this so checks that find nothing new (or a device that's switched off)
    /// don't fill the sync log.
    public bool Quiet { get; set; }
    /// Download every file and compare checksums, instead of only files whose size changed.
    public bool FullCheck { get; set; }
    /// Hold changed copies of existing captures for the user to accept (true) or import them straight away (false).
    public bool AskBeforeUpdating { get; set; } = true;
    public int DelayBetweenDownloadsMs { get; set; }
    public InGuitarRule InGuitar { get; set; } = new();
    /// Called after each file is checked (and once before the first), from the sync's thread.
    public Action<SyncProgress>? Progress { get; set; }
}

/// How far a running sync has got: files checked of those it needs to look at, and new captures so far.
public readonly record struct SyncProgress(int Checked, int Total, int New);

/// Moves a file to the Recycle Bin (Windows) or Trash. Core has no platform API for this,
/// so the app supplies one; it should throw if the file couldn't be moved.
public interface ITrash
{
    void MoveToTrash(string path);
}

/// The default when no app-supplied trash is set: refuses, so nothing is ever deleted permanently
/// (the Swift app has no permanent-delete fallback either).
public sealed class NoTrash : ITrash
{
    public static readonly NoTrash Instance = new();
    public void MoveToTrash(string path) => throw new NotSupportedException("Moving files to the Recycle Bin isn't available here.");
}

/// What accepting updates did (Swift: AcceptResult).
public sealed record AcceptResult
{
    /// Added to the library as new capture versions.
    public int Applied { get; set; }
    /// Already in the library (accepted earlier), so only cleared from the list.
    public int AlreadyInLibrary { get; set; }
    /// Device file names whose downloaded copy was missing or had changed: cleared, and fetched again at the next sync.
    public List<string> FetchAgain { get; init; } = [];
}

/// What re-syncing a pickup from the analyser did (Swift: ResyncResult).
public sealed record ResyncResult
{
    public bool Ok { get; set; }
    /// Why nothing was changed.
    public string? Error { get; set; }
    /// Capture ids added as new versions.
    public List<string> Added { get; init; } = [];
    /// Files whose analyser copy was already in this pickup.
    public List<string> Unchanged { get; init; } = [];
    /// Files whose analyser copy is in another pickup (file name → pickup id).
    public SortedDictionary<string, string> Elsewhere { get; init; } = new(StringComparer.Ordinal);
    /// Files the analyser no longer has.
    public List<string> NotOnDevice { get; init; } = [];
    /// Construction values cleared back to the analyser's (field ids).
    public List<string> ClearedFields { get; set; } = [];
    /// Waiting updates for these files, replaced (their incoming/ copies).
    public List<string> ReplacedUpdates { get; init; } = [];

    public string Summary
    {
        get
        {
            var parts = new List<string>
            {
                Added.Count == 0 ? "no new version" : $"{Added.Count} new version{(Added.Count == 1 ? "" : "s")}",
                ClearedFields.Count == 0 ? "no edited values" : $"{ClearedFields.Count} edited value{(ClearedFields.Count == 1 ? "" : "s")} cleared",
            };
            if (Elsewhere.Count > 0) parts.Add($"{Elsewhere.Count} already in another pickup");
            if (NotOnDevice.Count > 0) parts.Add($"{NotOnDevice.Count} no longer on the device");
            return string.Join(", ", parts);
        }
    }
}

/// All file-backed data. Every method holds one lock, so syncs and edits never interleave writes
/// (Swift: an actor; like the actor, the async methods release it while waiting on the device).
/// JSON formats match the Mac app exactly, so either can open the same folder.
public sealed partial class Store
{
    readonly Lock _gate = new();

    public DataPaths Paths { get; }
    public int BackupsToKeep { get; private set; }
    /// Used by DeleteFromLibrary(trashRaw: true). The Windows app sets a Recycle Bin implementation.
    public ITrash Trash { get; set; } = NoTrash.Instance;
    /// Pause after each device delete (the ESP32 handles one connection at a time).
    internal int DeleteDelayMs { get; set; } = 400;
    /// The raw folder has been checked for names from before 0.4.0 since this store was opened.
    bool _rawNamesTidied;

    public Store(DataPaths paths, int backupsToKeep = 20)
    {
        Paths = paths;
        BackupsToKeep = backupsToKeep;
    }

    public void SetBackupsToKeep(int n) { lock (_gate) BackupsToKeep = Math.Max(1, n); }

    // MARK: Load / save

    public CapturesDb LoadCaptures() { lock (_gate) return JsonFile.Read<CapturesDb>(Paths.Captures) ?? new CapturesDb(); }
    public void SaveCaptures(CapturesDb db) { lock (_gate) JsonFile.Write(db, Paths.Captures); }

    public PickupsDb LoadPickups() { lock (_gate) return JsonFile.Read<PickupsDb>(Paths.Pickups) ?? new PickupsDb(); }
    public void SavePickups(PickupsDb db) { lock (_gate) JsonFile.Write(db, Paths.Pickups); }

    public OptionsConfig LoadOptions()
    {
        lock (_gate)
        {
            if (JsonFile.Read<OptionsConfig>(Paths.Options) is { } o) return o;
            var d = Options.Defaults;
            JsonFile.Write(d, Paths.Options);
            return d;
        }
    }

    public void SaveOptions(OptionsConfig o)
    {
        lock (_gate)
        {
            Snapshot("before options edit");
            JsonFile.Write(o, Paths.Options);
        }
    }

    public SampleState LoadSampleState() { lock (_gate) return JsonFile.Read<SampleState>(Paths.Samples) ?? new SampleState(); }

    /// The library as the app shows it: the data folder plus the built-in samples (never written back).
    public (CapturesDb Captures, PickupsDb Pickups) LoadWithSamples()
    {
        lock (_gate)
        {
            var caps = LoadCaptures();
            var picks = LoadPickups();
            var m = SampleLibrary.Merged(caps.Captures, picks.Pickups, LoadSampleState());
            caps.Captures = m.Captures;
            picks.Pickups = m.Pickups;
            return (caps, picks);
        }
    }

    public List<SyncLogEntry> LoadSyncLog() { lock (_gate) return JsonFile.Read<List<SyncLogEntry>>(Paths.SyncLog) ?? []; }

    internal void AppendSyncLog(SyncLogEntry e)
    {
        lock (_gate)
        {
            var log = LoadSyncLog();
            log.Insert(0, e);
            JsonFile.Write(log.Take(200).ToList(), Paths.SyncLog);
        }
    }

    // MARK: Pickup edits

    /// "Hide sample data": leaves every built-in sample out of the library (archived ones stay archived).
    public void SetSamplesHidden(bool hidden)
    {
        lock (_gate)
        {
            var st = LoadSampleState();
            if (st.Hidden == hidden) return;
            st.Hidden = hidden;
            JsonFile.Write(st, Paths.Samples);
        }
    }

    /// Hide, archive or restore pickups. Captures and raw files are untouched.
    /// Built-in samples can only be archived or restored: hiding one archives it.
    public void SetStatus(PickupStatus status, IReadOnlyCollection<string> ids)
    {
        lock (_gate)
        {
            var sampleIds = ids.Where(SampleLibrary.IsSample).ToList();
            if (sampleIds.Count > 0)
            {
                var st = LoadSampleState();
                var archived = st.Archived.ToHashSet();
                if (status == PickupStatus.Active) archived.ExceptWith(sampleIds); else archived.UnionWith(sampleIds);
                var next = archived.Order(StringComparer.Ordinal).ToList();
                if (!next.SequenceEqual(st.Archived)) JsonFile.Write(new SampleState { Archived = next, Hidden = st.Hidden }, Paths.Samples);
            }
            var db = LoadPickups();
            var set = ids.Where(id => !SampleLibrary.IsSample(id)).ToHashSet();
            if (!db.Pickups.Any(p => set.Contains(p.Id))) return;
            Snapshot($"before marking {ids.Count} pickup(s) {StatusRaw(status)}");
            var now = Iso.Now();
            foreach (var p in db.Pickups.Where(p => set.Contains(p.Id)))
            {
                p.Status = status == PickupStatus.Active ? null : status;
                p.UpdatedAt = now;
            }
            SavePickups(db);
        }
    }

    static string StatusRaw(PickupStatus s) => s.ToString().ToLowerInvariant();

    /// Permanently removes pickups and their captures from the library. A backup snapshot is taken first,
    /// so Settings > Maintenance > Restore can undo it. Raw files are kept unless `trashRaw` is set, in which
    /// case they are moved to the Recycle Bin via `Trash` (still recoverable). Deleted captures are remembered so a later
    /// sync or rebuild doesn't bring them back. Nothing on the device is touched.
    /// `batches` are batch folders to move to the Recycle Bin as well, with their results; the snapshot has a copy of them.
    public (int Pickups, int Captures, int RawTrashed) DeleteFromLibrary(IReadOnlyCollection<string> ids, bool trashRaw = false,
                                                                         IReadOnlyCollection<string>? batches = null)
    {
        lock (_gate)
        {
            var picks = LoadPickups();
            var caps = LoadCaptures();
            var set = ids.ToHashSet();
            var gone = picks.Pickups.Where(p => set.Contains(p.Id)).ToList();
            var known = batches is { Count: > 0 } ? LoadBatches().Batches : null;
            var folders = known is null ? [] : batches!.Where(known.ContainsKey).ToList();
            if (gone.Count == 0 && folders.Count == 0) return (0, 0, 0);
            Snapshot($"before deleting {gone.Count} pickup(s){(folders.Count == 0 ? "" : $" and {folders.Count} batch(es)")} from the library");
            // First, so that if one can't be moved the pickups are still there.
            foreach (var f in folders) Trash.MoveToTrash(Path.Combine(Paths.Batches, f));
            var capIds = gone.SelectMany(p => p.CaptureIds).ToHashSet();
            capIds.UnionWith(caps.Captures.Where(c => set.Contains(c.PickupId)).Select(c => c.Id));
            var trashed = 0;
            if (trashRaw)
            {
                foreach (var c in caps.Captures.Where(c => capIds.Contains(c.Id)))
                {
                    var u = Paths.RawFile(c.RawPath);
                    // Another capture can share a raw file only if it has the same hash, i.e. the same id, so this is safe.
                    if (!File.Exists(u)) continue;
                    try { Trash.MoveToTrash(u); trashed++; } catch { }
                }
            }
            caps.Captures.RemoveAll(c => capIds.Contains(c.Id));
            caps.DeletedIds = (caps.DeletedIds ?? []).Union(capIds).Distinct().Order(StringComparer.Ordinal).ToList();
            picks.Pickups.RemoveAll(p => set.Contains(p.Id));
            SaveCaptures(caps);
            SavePickups(picks);
            return (gone.Count, capIds.Count, trashed);
        }
    }

    /// True when the device file `name` of `size` bytes has a byte-identical copy in the raw folder.
    public bool HasVerifiedBackup(string name, int size)
    {
        lock (_gate)
        {
            CapturesDb db;
            try { db = LoadCaptures(); } catch { return false; }
            return HasVerifiedBackup(name, size, db);
        }
    }

    bool HasVerifiedBackup(string name, int size, CapturesDb db)
    {
        lock (_gate)
        {
            if (!db.Index.TryGetValue(name, out var entry) || entry.Size != size) return false;
            var cap = db.Captures.FirstOrDefault(c => c.Id == entry.CaptureId);
            if (cap is null) return false;
            byte[] data;
            try { data = File.ReadAllBytes(Paths.RawFile(cap.RawPath)); } catch { return false; }
            return data.Length == size && Sync.Sha256(data) == cap.Sha256;
        }
    }

    /// Deletes files from the device, one at a time, but only those with a verified local backup.
    /// Re-lists the device afterwards to confirm each file is gone. Local records are not changed.
    public async Task<List<DeviceDeleteResult>> DeleteFromDeviceAsync(IReadOnlyList<DeviceFile> files, IDeletingDeviceSource device,
                                                                      CancellationToken ct = default)
    {
        var out_ = new List<DeviceDeleteResult>();
        foreach (var f in files)
        {
            if (!HasVerifiedBackup(f.Name, f.Size))
            {
                out_.Add(new(f.Name, false, "Skipped: no verified local backup. Sync first."));
                continue;
            }
            try
            {
                await device.DeleteFileAsync(f.Name, ct);
                out_.Add(new(f.Name, true, "Deleted"));
            }
            catch (Exception e)
            {
                out_.Add(new(f.Name, false, e.Message));
            }
            try { await Task.Delay(DeleteDelayMs, ct); } catch (OperationCanceledException) { } // the ESP32 handles one connection at a time
        }
        try
        {
            var still = await device.ListAsync(ct);
            var names = still.Select(s => s.Name).ToHashSet();
            for (var i = 0; i < out_.Count; i++)
                if (out_[i].Ok && names.Contains(out_[i].Name)) out_[i] = out_[i] with { Ok = false, Message = "The device still lists this file" };
        }
        catch { }
        var ok = out_.Where(r => r.Ok).Select(r => r.Name).ToList();
        var failed = out_.Where(r => !r.Ok).Select(r => $"{r.Name}: {r.Message}").ToList();
        try
        {
            AppendSyncLog(new SyncLogEntry
            {
                At = Iso.Now(), Ok = failed.Count == 0,
                Message = $"Deleted {ok.Count} file{(ok.Count == 1 ? "" : "s")} from device" + (failed.Count == 0 ? "" : $", {failed.Count} failed"),
                Listed = 0, Downloaded = [], NewCaptures = [], Unchanged = 0, Errors = failed, Offline = null, Deleted = ok,
            });
        }
        catch { }
        return out_;
    }

    public int UpdatePickup(Pickup p) => UpdatePickups([p]);

    /// Save edited pickup records. Measurements live on the captures, which are never touched here,
    /// and the capture list can't change. Construction fields are all editable: the analyser only
    /// records what was typed into it, so a value set here overrides it (the device value is kept).
    /// Returns how many pickups actually changed.
    public int UpdatePickups(IReadOnlyList<Pickup> edits)
    {
        if (edits.Count == 0) return 0;
        lock (_gate)
        {
            var db = LoadPickups();
            var changed = 0;
            var now = Iso.Now();
            foreach (var e in edits)
            {
                var i = db.Pickups.FindIndex(p => p.Id == e.Id);
                if (i < 0) continue;
                var old = db.Pickups[i];
                var n = e.Copy();
                n.CaptureIds = [.. old.CaptureIds];
                n.CreatedAt = old.CreatedAt;
                n.UpdatedAt = old.UpdatedAt;
                if (JsonFile.Serialize(n) == JsonFile.Serialize(old)) continue;
                if (changed == 0) Snapshot(edits.Count == 1 ? $"before editing {e.Id}" : $"before bulk edit of {edits.Count} pickups");
                changed++;
                n.UpdatedAt = now;
                db.Pickups[i] = n;
            }
            if (changed > 0) SavePickups(db);
            return changed;
        }
    }

    /// Move all captures of `sourceId` into `targetId` and delete the source pickup record (captures are kept).
    public void MergePickups(string targetId, string sourceId)
    {
        if (targetId == sourceId) return;
        lock (_gate)
        {
            var picks = LoadPickups();
            var caps = LoadCaptures();
            var ti = picks.Pickups.FindIndex(p => p.Id == targetId);
            var si = picks.Pickups.FindIndex(p => p.Id == sourceId);
            if (ti < 0 || si < 0) return;
            Snapshot($"before merging {sourceId} into {targetId}");
            var target = picks.Pickups[ti];
            var moved = picks.Pickups[si].CaptureIds;
            target.CaptureIds.AddRange(moved.Where(id => !target.CaptureIds.Contains(id)).ToList());
            foreach (var (k, v) in picks.Pickups[si].Construction)
                if (!target.Construction.ContainsKey(k)) target.Construction[k] = v;
            target.UpdatedAt = Iso.Now();
            foreach (var c in caps.Captures.Where(c => moved.Contains(c.Id))) c.PickupId = targetId;
            picks.Pickups.RemoveAt(si);
            SaveCaptures(caps);
            SavePickups(picks);
        }
    }

    /// Make a pickup match the analyser again: download its files, add any copy that differs from the library as the
    /// newest version, and clear the construction values edited in the app so the analyser's show. Earlier versions,
    /// raw files and the pickup's own details (name, maker, notes, tags…) are kept. All or nothing: if the device can't
    /// be reached or a file can't be downloaded, nothing changes. Never modifies the device.
    public async Task<ResyncResult> ResyncPickupAsync(string pickupId, IDeviceSource device, InGuitarRule rule, CancellationToken ct = default)
    {
        var r = new ResyncResult();
        var at = Iso.Now();
        Pickup? before;
        List<string> files;
        lock (_gate)
        {
            before = LoadPickups().Pickups.FirstOrDefault(p => p.Id == pickupId);
            files = LoadCaptures().Captures.Where(c => c.PickupId == pickupId).Select(c => c.FileName)
                .Distinct().Order(StringComparer.Ordinal).ToList();
        }
        if (before is null) { r.Error = "This pickup is no longer in the library."; return r; }
        List<DeviceFile> listing;
        try { listing = await device.ListAsync(ct); }
        catch (Exception e) { r.Error = OfflineMessage(e); return r; }
        var fetched = new List<(DeviceFile File, byte[] Bytes)>();
        foreach (var name in files)
        {
            var f = listing.FirstOrDefault(x => x.Name == name);
            if (f is null) { r.NotOnDevice.Add(name); continue; }
            try { fetched.Add((f, await device.DownloadAsync(name, ct))); }
            catch (Exception e)
            {
                r.Error = $"Couldn't download {name}: {e.Message}. Nothing was changed.";
                return r;
            }
        }
        if (fetched.Count == 0)
        {
            r.Error = $"The analyser doesn't have {string.Join(", ", files)} any more. Nothing was changed.";
            return r;
        }

        // Applied under one lock against a fresh read (see SyncAsync).
        lock (_gate)
        {
            try
            {
                var caps = LoadCaptures();
                var picks = LoadPickups();
                var updates = LoadUpdates();
                var target = picks.Pickups.FirstOrDefault(p => p.Id == pickupId);
                if (target is null) { r.Error = "This pickup is no longer in the library."; return r; }
                Snapshot($"before re-syncing {before.Name} from the device");
                foreach (var (f, bytes) in fetched)
                {
                    var id = Sync.CaptureId(bytes);
                    caps.DeletedIds?.RemoveAll(x => x == id); // asked for explicitly, so a deleted copy comes back
                    var have = caps.Captures.FirstOrDefault(c => c.Id == id);
                    if (have is not null)
                    {
                        if (have.PickupId == pickupId) r.Unchanged.Add(f.Name);
                        else r.Elsewhere[f.Name] = have.PickupId;
                    }
                    else if (Sync.ImportBytes(bytes, f.Name, f.Size, caps, picks, Paths, rule) is { } cap)
                    {
                        // ImportBytes files it with the newest earlier version, which may be in another pickup.
                        if (cap.PickupId != pickupId && picks.Pickups.FirstOrDefault(p => p.Id == cap.PickupId) is { } other)
                        {
                            other.CaptureIds.RemoveAll(x => x == cap.Id);
                            cap.PickupId = pickupId;
                            target.CaptureIds.Add(cap.Id);
                        }
                        r.Added.Add(cap.Id);
                    }
                    caps.Index[f.Name] = new IndexEntry { Size = f.Size, CaptureId = id };
                    r.ReplacedUpdates.AddRange(updates.Pending.Where(u => u.FileName == f.Name).Select(u => u.StagedFile));
                    updates.Pending.RemoveAll(u => u.FileName == f.Name);
                }
                r.ClearedFields = target.Construction.Where(kv => kv.Value.Length > 0).Select(kv => kv.Key)
                    .Order(StringComparer.Ordinal).ToList();
                target.Construction = [];
                target.UpdatedAt = Iso.Now();
                SaveCaptures(caps);
                SavePickups(picks);
                SaveUpdates(updates);
                foreach (var s in r.ReplacedUpdates) { try { File.Delete(Path.Combine(Paths.Incoming, s)); } catch { } }
                r.Ok = true;
                try
                {
                    AppendSyncLog(new SyncLogEntry
                    {
                        At = at, Ok = true, Message = $"Re-synced {before.Name} from the device: " + r.Summary, Listed = listing.Count,
                        Downloaded = fetched.Select(x => x.File.Name).ToList(), NewCaptures = [.. r.Added], Unchanged = r.Unchanged.Count,
                        Errors = [],
                    });
                }
                catch { }
            }
            catch (Exception e) { r.Error = e.Message; }
        }
        return r;
    }

    /// Split one capture out into its own new pickup.
    public string? SplitCapture(string captureId)
    {
        lock (_gate)
        {
            var picks = LoadPickups();
            var caps = LoadCaptures();
            var cap = caps.Captures.FirstOrDefault(c => c.Id == captureId);
            if (cap is null) return null;
            var owner = picks.Pickups.FirstOrDefault(p => p.Id == cap.PickupId);
            if (owner is null || owner.CaptureIds.Count <= 1) return null;
            Snapshot($"before splitting {captureId}");
            owner.CaptureIds.RemoveAll(id => id == captureId);
            var np = Sync.NewPickup(cap.Name, picks.Pickups);
            np.CaptureIds = [captureId];
            picks.Pickups.Add(np);
            cap.PickupId = np.Id;
            SaveCaptures(caps);
            SavePickups(picks);
            return np.Id;
        }
    }

    // MARK: Reports

    public void SaveReportSpec(ReportSpec s) { lock (_gate) JsonFile.Write(s, Path.Combine(Paths.Specs, $"{s.Id}.json")); }

    public List<ReportSpec> LoadReportSpecs()
    {
        lock (_gate)
        {
            if (!Directory.Exists(Paths.Specs)) return [];
            var out_ = new List<ReportSpec>();
            foreach (var f in Directory.EnumerateFiles(Paths.Specs).Where(f => Path.GetExtension(f) == ".json"))
            {
                try { if (JsonFile.Read<ReportSpec>(f) is { } s) out_.Add(s); } catch { }
            }
            return out_.OrderByDescending(s => s.CreatedAt, StringComparer.Ordinal).ToList();
        }
    }

    // MARK: Backups

    /// Copy db/ + config/ + batches/ into backups/db-<timestamp>/ and keep the newest N. Raw captures are never deleted.
    public string? Snapshot(string reason)
    {
        lock (_gate)
        {
            var hasDb = Directory.Exists(Paths.Db);
            var hasCfg = Directory.Exists(Paths.Config);
            if (!hasDb && !hasCfg) return null;
            var stamp = Iso.Now().Replace(":", "-").Replace(".", "-");
            var dir = Path.Combine(Paths.Backups, $"db-{stamp}");
            var n = 2;
            while (Path.Exists(dir)) { dir = Path.Combine(Paths.Backups, $"db-{stamp}-{n}"); n++; }
            Directory.CreateDirectory(dir);
            if (hasDb) FileUtil.CopyDirectory(Paths.Db, Path.Combine(dir, "db"));
            if (hasCfg) FileUtil.CopyDirectory(Paths.Config, Path.Combine(dir, "config"));
            // Always there, even empty, so a restore can tell "no batches yet" from a snapshot made before 3.1.0.
            if (Directory.Exists(Paths.Batches)) FileUtil.CopyDirectory(Paths.Batches, Path.Combine(dir, "batches"));
            else Directory.CreateDirectory(Path.Combine(dir, "batches"));
            File.WriteAllBytes(Path.Combine(dir, "REASON.txt"), Encoding.UTF8.GetBytes($"{reason}\n{Iso.Now()}\n"));
            var all = ListBackups().AsEnumerable().Reverse().ToList(); // oldest first
            foreach (var old in all.Take(Math.Max(0, all.Count - BackupsToKeep)))
            {
                try { FileUtil.RemoveItem(Path.Combine(Paths.Backups, old)); } catch { }
            }
            return dir;
        }
    }

    /// Newest first.
    public List<string> ListBackups()
    {
        if (!Directory.Exists(Paths.Backups)) return [];
        return Directory.EnumerateFileSystemEntries(Paths.Backups).Select(Path.GetFileName).OfType<string>()
            .Where(n => n.StartsWith("db-", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal).Reverse().ToList();
    }

    public string BackupReason(string name)
    {
        try
        {
            var text = File.ReadAllText(Path.Combine(Paths.Backups, name, "REASON.txt"), Encoding.UTF8);
            return text.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        }
        catch { return ""; }
    }

    /// Restore db/, config/ and batches/ from a snapshot (the current state is snapshotted first).
    public void RestoreBackup(string name)
    {
        lock (_gate)
        {
            var src = Path.Combine(Paths.Backups, name);
            if (!Path.Exists(src)) return;
            Snapshot($"before restoring {name}");
            foreach (var sub in new[] { "db", "config", "batches" })
            {
                var from = Path.Combine(src, sub);
                if (!Path.Exists(from)) continue;
                var to = Path.Combine(Paths.Root, sub);
                if (Path.Exists(to)) FileUtil.RemoveItem(to);
                FileUtil.CopyDirectory(from, to);
            }
        }
    }

    // MARK: Sync

    internal static string OfflineMessage(Exception error) =>
        error is DeviceException { Kind: DeviceErrorKind.Connection } d
            ? $"Device not reachable. {d.Detail}"
            : $"Device not reachable: {error.Message}";

    /// Pull only new or changed captures from the device. Never modifies the device.
    /// Device problems are reported in the result (offline = true), not thrown.
    public async Task<SyncLogEntry> SyncAsync(IDeviceSource device, SyncOptions? options = null, CancellationToken ct = default)
    {
        options ??= new SyncOptions();
        var at = Iso.Now();
        List<DeviceFile> listing;
        try
        {
            listing = await device.ListAsync(ct);
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            var r = new SyncLogEntry
            {
                At = at, Ok = true, Message = "Sync cancelled", Listed = 0, Downloaded = [], NewCaptures = [], Unchanged = 0, Errors = [],
            };
            if (!options.Quiet) { try { AppendSyncLog(r); } catch { } }
            return r;
        }
        catch (Exception e)
        {
            var r = new SyncLogEntry
            {
                At = at, Ok = false, Message = OfflineMessage(e), Listed = 0, Downloaded = [], NewCaptures = [], Unchanged = 0,
                Errors = [], Offline = true,
            };
            if (!options.Quiet) { try { AppendSyncLog(r); } catch { } }
            return r;
        }

        var result = new SyncLogEntry { At = at, Ok = true, Message = "", Listed = listing.Count };
        if (options.FullCheck) result.FullCheck = true;
        var staged = new List<string>();
        var notChecked = 0;
        try
        {
            // Download first, then apply everything under one lock against a fresh read of the library. Other calls
            // (accepting an update, edits, splits) run while a download is awaited; applying to a copy read before the
            // downloads would save over them, and once brought back an accepted update whose waiting copy was gone.
            var before = LoadCaptures();
            // Quick check: only files that are new or whose size changed. Full check: every file.
            var todo = options.FullCheck ? listing
                : listing.Where(f => !(before.Index.TryGetValue(f.Name, out var e) && e.Size == f.Size)).ToList();
            var knownIds = before.Captures.Select(c => c.Id).ToHashSet();
            var fetched = new List<(DeviceFile File, byte[] Bytes)>();
            var newSoFar = 0;
            options.Progress?.Invoke(new SyncProgress(0, todo.Count, 0));

            // Sequential: the device serves one connection at a time.
            for (var i = 0; i < todo.Count; i++)
            {
                var f = todo[i];
                if (i > 0 && options.DelayBetweenDownloadsMs > 0)
                {
                    try { await Task.Delay(options.DelayBetweenDownloadsMs, ct); } catch (OperationCanceledException) { }
                }
                // Cancelled: keep what's been downloaded so far and stop.
                if (ct.IsCancellationRequested) { notChecked = todo.Count - i; break; }
                try
                {
                    var bytes = await device.DownloadAsync(f.Name, ct);
                    result.Downloaded.Add(f.Name);
                    fetched.Add((f, bytes));
                    if (!before.Index.ContainsKey(f.Name) && !knownIds.Contains(Sync.CaptureId(bytes))) newSoFar++;
                }
                catch (Exception) when (ct.IsCancellationRequested)
                {
                    notChecked = todo.Count - i;
                    break;
                }
                catch (Exception e)
                {
                    result.Errors.Add($"{f.Name}: {e.Message}");
                }
                finally
                {
                    options.Progress?.Invoke(new SyncProgress(i + 1, todo.Count, newSoFar));
                }
            }

            // One lock from the fresh read to the saves, so nothing else can change the library in between.
            lock (_gate)
            {
                var caps = LoadCaptures();
                var picks = LoadPickups();
                var updates = LoadUpdates();
                var snapshotTaken = false;
                // An update that reached the library some other way isn't waiting any more.
                var applied = updates.Pending.RemoveAll(p => caps.Captures.Any(c => c.Id == p.Id));
                foreach (var (f, bytes) in fetched)
                {
                    try
                    {
                        var id = Sync.CaptureId(bytes);
                        caps.Index.TryGetValue(f.Name, out var known);
                        if (known?.CaptureId == id || caps.Captures.Any(c => c.Id == id))
                        {
                            // Same bytes as a capture we already have, even if this file name is new to the index (a
                            // file imported by hand): nothing to add, so no library backup either.
                            caps.Index[f.Name] = new IndexEntry { Size = f.Size, CaptureId = id };
                            continue;
                        }
                        if (known is not null && options.AskBeforeUpdating)
                        {
                            // A changed copy of a capture we already have: hold it for the user.
                            if (StageUpdate(bytes, f.Name, f.Size, options.FullCheck ? "full check" : "sync", caps, updates)) staged.Add(f.Name);
                            // Remember the new size so quick checks don't download it again; keep the current capture.
                            caps.Index[f.Name] = new IndexEntry { Size = f.Size, CaptureId = known.CaptureId };
                            continue;
                        }
                        if (!snapshotTaken) { Snapshot($"before sync {at}"); snapshotTaken = true; }
                        var cap = Sync.ImportBytes(bytes, f.Name, f.Size, caps, picks, Paths, options.InGuitar);
                        caps.Index[f.Name] = new IndexEntry { Size = f.Size, CaptureId = cap?.Id ?? id };
                        if (cap is not null) result.NewCaptures.Add(cap.Id);
                    }
                    catch (Exception e)
                    {
                        result.Errors.Add($"{f.Name}: {e.Message}");
                    }
                }
                result.Unchanged = listing.Count - result.NewCaptures.Count - staged.Count - result.Errors.Count - notChecked;
                if (options.FullCheck) updates.LastFullCheckAt = at;
                if (fetched.Count > 0)
                {
                    SaveCaptures(caps);
                    SavePickups(picks);
                }
                if (options.FullCheck || staged.Count > 0 || applied > 0) SaveUpdates(updates);
            }
        }
        catch (Exception e)
        {
            result.Errors.Add(e.Message);
        }
        if (staged.Count > 0) result.PendingUpdates = staged;
        result.Ok = result.Errors.Count == 0;
        result.Message = (notChecked > 0 ? "Sync cancelled: " : options.FullCheck ? "Full check: " : "")
            + $"{result.NewCaptures.Count} new, {result.Unchanged} unchanged"
            + (staged.Count == 0 ? "" : $", {staged.Count} update{(staged.Count == 1 ? "" : "s")} waiting")
            + (result.Errors.Count == 0 ? "" : $", {result.Errors.Count} failed")
            + (notChecked > 0 ? $", {notChecked} not checked" : "");
        if (!options.Quiet || options.FullCheck || result.NewCaptures.Count > 0 || staged.Count > 0 || result.Errors.Count > 0)
        {
            try { AppendSyncLog(result); } catch { }
        }
        return result;
    }

    // MARK: Updates to existing captures

    public UpdatesDb LoadUpdates()
    {
        lock (_gate)
        {
            try { return JsonFile.Read<UpdatesDb>(Paths.Updates) ?? new UpdatesDb(); }
            catch { return new UpdatesDb(); }
        }
    }

    internal void SaveUpdates(UpdatesDb u) { lock (_gate) JsonFile.Write(u, Paths.Updates); }

    [GeneratedRegex(@"\.txt$", RegexOptions.IgnoreCase)] internal static partial Regex TxtSuffix();
    [GeneratedRegex(@"[/\\:]")] internal static partial Regex UnsafeChars();

    /// Save a changed copy of an existing capture to incoming/ and add it to the pending list.
    /// Returns false if it's already pending, was ignored before, or was deleted from the library.
    internal bool StageUpdate(byte[] bytes, string fileName, int size, string via, CapturesDb caps, UpdatesDb updates)
    {
        var hash = Sync.Sha256(bytes);
        var id = hash[..16];
        if (updates.Pending.Any(p => p.Id == id)) return false;
        if (updates.Dismissed.TryGetValue(fileName, out var dismissed) && dismissed.Contains(hash)) return false;
        if (caps.DeletedIds?.Contains(id) == true) return false;

        var stem = TxtSuffix().Replace(fileName, "");
        var parsed = TonefinderParser.Parse(Encoding.UTF8.GetString(bytes), stem);
        var previous = Sync.LatestVersion(caps.Captures, fileName);
        var changes = new List<FieldChange>();
        if (previous is not null)
        {
            foreach (var k in previous.Meta.Keys.Union(parsed.Meta.Keys).Order(StringComparer.Ordinal))
            {
                var o = previous.Meta.GetValueOrDefault(k) ?? "";
                var n = parsed.Meta.GetValueOrDefault(k) ?? "";
                if (TonefinderParser.TrimWs(o) != TonefinderParser.TrimWs(n)) changes.Add(new FieldChange { Key = k, Old = o, New = n });
            }
        }
        var curveChanged = previous is null || !Sync.SameCurves(previous.Data, parsed.Data);

        Directory.CreateDirectory(Paths.Incoming);
        var safe = UnsafeChars().Replace(stem, "_");
        var stagedName = $"{safe}__{hash[..8]}.txt";
        var path = Path.Combine(Paths.Incoming, stagedName);
        // A copy already there with other contents (changed on disk) is replaced, or accepting it would fail again.
        if (!File.Exists(path) || Sync.Sha256(File.ReadAllBytes(path)) != hash) File.WriteAllBytes(path, bytes);

        // A newer change to the same file replaces an older one that's still waiting (its file stays in incoming/).
        updates.Pending.RemoveAll(p => p.FileName == fileName);
        updates.Pending.Add(new PendingUpdate
        {
            Id = id, Sha256 = hash, FileName = fileName, Size = size, DetectedAt = Iso.Now(), Via = via, StagedFile = stagedName,
            PreviousCaptureId = previous?.Id, PickupId = previous?.PickupId, Changes = changes, CurveChanged = curveChanged,
        });
        return true;
    }

    /// Add accepted updates to the library as new versions of their pickups. One update that can't be applied doesn't
    /// stop the others: one already in the library is just cleared, and one whose downloaded copy is missing or has
    /// changed (with no identical copy in raw/ either) is cleared and fetched again at the next sync, to be offered again.
    public AcceptResult AcceptUpdates(IReadOnlyCollection<string> ids, InGuitarRule rule)
    {
        lock (_gate)
        {
            var updates = LoadUpdates();
            var chosen = updates.Pending.Where(u => ids.Contains(u.Id)).ToList();
            var result = new AcceptResult();
            if (chosen.Count == 0) return result;
            var caps = LoadCaptures();
            var picks = LoadPickups();

            // Find every update's bytes first, so a backup is only taken when something will be added.
            var ready = new List<(PendingUpdate Update, byte[] Bytes, string? RawPath)>();
            var done = new List<PendingUpdate>();
            foreach (var u in chosen)
            {
                if (caps.Captures.Any(c => c.Id == u.Id))
                {
                    result.AlreadyInLibrary++;
                    done.Add(u);
                }
                else if (UpdateBytes(u) is { } found)
                {
                    ready.Add((u, found.Bytes, found.RawPath));
                }
                else
                {
                    result.FetchAgain.Add(u.FileName);
                    // A size that matches no device file makes the next quick check download it and offer it again.
                    if (caps.Index.TryGetValue(u.FileName, out var known))
                        caps.Index[u.FileName] = new IndexEntry { Size = -1, CaptureId = known.CaptureId };
                }
            }
            if (ready.Count > 0) Snapshot($"before accepting {ready.Count} update{(ready.Count == 1 ? "" : "s")}");
            foreach (var r in ready)
            {
                var cap = Sync.ImportBytes(r.Bytes, r.Update.FileName, r.Update.Size, caps, picks, Paths, rule, r.RawPath);
                caps.Index[r.Update.FileName] = new IndexEntry { Size = r.Update.Size, CaptureId = cap?.Id ?? r.Update.Id };
                if (cap is not null) result.Applied++;
                done.Add(r.Update);
            }
            updates.Pending.RemoveAll(p => chosen.Any(u => u.Id == p.Id));
            SaveCaptures(caps);
            SavePickups(picks);
            SaveUpdates(updates);
            // Only once the library is saved: the copies are in raw/ now, so the waiting ones aren't needed.
            foreach (var u in done)
            {
                try { File.Delete(Path.Combine(Paths.Incoming, u.StagedFile)); } catch { }
            }
            return result;
        }
    }

    /// An update's downloaded bytes: its waiting copy in incoming/, or else an identical copy already in raw/ (with its
    /// path there). Null when neither exists unchanged.
    internal (byte[] Bytes, string? RawPath)? UpdateBytes(PendingUpdate u)
    {
        try
        {
            var b = File.ReadAllBytes(Path.Combine(Paths.Incoming, u.StagedFile));
            if (Sync.Sha256(b) == u.Sha256) return (b, null);
        }
        catch { }
        if (!Directory.Exists(Paths.Raw)) return null;
        var suffix = $"__{u.Sha256[..8]}.txt";
        // Raw copies keep the device's file name ("NAME.txt", "NAME (2).txt"), or older ones "NAME__<8 hex>.txt".
        foreach (var f in Directory.EnumerateFiles(Paths.Raw, "*.txt", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
        {
            var name = Path.GetFileName(f);
            if (Sync.DeviceFileName(name) != u.FileName && !name.EndsWith(suffix, StringComparison.Ordinal)) continue;
            try
            {
                var b = File.ReadAllBytes(f);
                if (Sync.Sha256(b) == u.Sha256) return (b, "raw/" + Path.GetRelativePath(Paths.Raw, f).Replace('\\', '/'));
            }
            catch { }
        }
        return null;
    }

    /// Ignore updates: the library is unchanged and the same file isn't offered again. The staged copy is kept in incoming/.
    public void DismissUpdates(IReadOnlyCollection<string> ids)
    {
        lock (_gate)
        {
            var updates = LoadUpdates();
            foreach (var u in updates.Pending.Where(u => ids.Contains(u.Id)))
            {
                if (!updates.Dismissed.TryGetValue(u.FileName, out var list)) updates.Dismissed[u.FileName] = list = [];
                list.Add(u.Sha256);
            }
            updates.Pending.RemoveAll(u => ids.Contains(u.Id));
            SaveUpdates(updates);
        }
    }

    /// Libraries from before 0.4.0 named raw copies "NAME__<8 hex>.txt". Rename every such file in raw/ to the name new
    /// captures get ("NAME.txt", or "versions/2/NAME.txt" when a different file has that name, oldest first) and point
    /// the library at the new names. A capture whose own device name ends that way is left alone. An identical copy already under the new name is used and the duplicate removed.
    /// Takes a backup first; if anything fails, the files are moved back. Returns how many files were renamed.
    public int TidyRawNames()
    {
        lock (_gate)
        {
            var caps = LoadCaptures();
            if (_rawNamesTidied && !caps.Captures.Any(c => OldRawName().IsMatch(c.RawPath))) return 0;
            _rawNamesTidied = true;
            if (!Directory.Exists(Paths.Raw)) return 0;
            var files = Directory.EnumerateFiles(Paths.Raw, "*.txt", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
                .Where(f => OldRawName().IsMatch(Path.GetFileName(f)))
                .Select(f => (Rel: "raw/" + Path.GetRelativePath(Paths.Raw, f).Replace('\\', '/'), Date: File.GetLastWriteTimeUtc(f)))
                .Where(f => !caps.Captures.Any(c => c.RawPath == f.Rel && c.FileName == Path.GetFileName(f.Rel)))
                .OrderBy(f => f.Date).ThenBy(f => f.Rel, StringComparer.Ordinal)
                .ToList();
            if (files.Count == 0) return 0;
            Snapshot("before renaming raw files");

            var moved = new List<(string From, string To)>();
            var duplicates = new List<string>();
            var renamed = new Dictionary<string, string>();
            try
            {
                foreach (var f in files)
                {
                    var from = Paths.RawFile(f.Rel);
                    var dir = f.Rel[..f.Rel.LastIndexOf('/')];
                    var stem = TxtSuffix().Replace(Sync.DeviceFileName(Path.GetFileName(from)), "");
                    var hash = Sync.Sha256(File.ReadAllBytes(from));
                    var (rel, exists) = Sync.RawSpot(hash, stem, dir, Paths);
                    if (exists) duplicates.Add(from);
                    else
                    {
                        var to = Paths.RawFile(rel);
                        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                        File.Move(from, to);
                        moved.Add((from, to));
                    }
                    renamed[f.Rel] = rel;
                }
                foreach (var c in caps.Captures)
                    if (renamed.TryGetValue(c.RawPath, out var r)) c.RawPath = r;
                SaveCaptures(caps);
            }
            catch
            {
                for (var i = moved.Count - 1; i >= 0; i--) { try { File.Move(moved[i].To, moved[i].From); } catch { } }
                throw;
            }
            foreach (var d in duplicates) { try { File.Delete(d); } catch { } }
            return moved.Count + duplicates.Count;
        }
    }

    [GeneratedRegex(@"__[0-9a-f]{8}\.txt$")] private static partial Regex OldRawName();

    /// Import capture files picked by hand (e.g. copied off the device another way).
    public (int Added, int Skipped, List<string> Errors) ImportFiles(IEnumerable<string> files, InGuitarRule rule)
    {
        lock (_gate)
        {
            var caps = LoadCaptures();
            var picks = LoadPickups();
            Snapshot("before manual import");
            int added = 0, skipped = 0;
            var errors = new List<string>();
            foreach (var u in files)
            {
                var name = Path.GetFileName(u);
                try
                {
                    var bytes = File.ReadAllBytes(u);
                    // Importing a file by hand brings back a capture that was deleted from the library.
                    var cid = Sync.CaptureId(bytes);
                    caps.DeletedIds?.RemoveAll(x => x == cid);
                    if (Sync.ImportBytes(bytes, name, bytes.Length, caps, picks, Paths, rule) is not null) added++; else skipped++;
                }
                catch (Exception e)
                {
                    errors.Add($"{name}: {e.Message}");
                }
            }
            SaveCaptures(caps);
            SavePickups(picks);
            return (added, skipped, errors);
        }
    }

    /// Rebuild captures.json from the raw archive (e.g. after a parser change). Keeps the user's pickup grouping.
    public (int Files, int Captures, int Errors) ReimportFromRaw(InGuitarRule rule)
    {
        lock (_gate)
        {
            Snapshot("before reimport from raw");
            var old = LoadCaptures();
            var picks = LoadPickups();
            var byId = new Dictionary<string, Capture>();
            foreach (var c in old.Captures) byId.TryAdd(c.Id, c);

            // Relative paths with forward slashes, as stored in Capture.RawPath (minus "raw/").
            var files = new List<string>();
            if (Directory.Exists(Paths.Raw))
            {
                foreach (var f in Directory.EnumerateFiles(Paths.Raw, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
                    if (Path.GetExtension(f).Equals(".txt", StringComparison.OrdinalIgnoreCase))
                        files.Add(Path.GetRelativePath(Paths.Raw, f).Replace('\\', '/'));
            }
            // Oldest raw folders first, and repeats in the order they were saved, so versions are numbered in order.
            files = Sync.InRawOrder(files).ToList();

            var fresh = new CapturesDb { Captures = [], Index = old.Index, DeletedIds = old.DeletedIds };
            foreach (var p in picks.Pickups) p.CaptureIds = [];
            var errors = 0;
            foreach (var relPath in files)
            {
                try
                {
                    var rel = "raw/" + relPath;
                    var bytes = File.ReadAllBytes(Paths.RawFile(rel));
                    var id = Sync.CaptureId(bytes);
                    var prev = byId.GetValueOrDefault(id);
                    var lastName = relPath[(relPath.LastIndexOf('/') + 1)..];
                    var fileName = prev?.FileName ?? Sync.DeviceFileName(lastName);
                    var cap = Sync.ImportBytes(bytes, fileName, prev?.DeviceSize ?? bytes.Length, fresh, picks, Paths, rule, existingRawPath: rel);
                    if (cap is not null && prev is not null && prev.PickupId != cap.PickupId
                        && picks.Pickups.FirstOrDefault(p => p.Id == prev.PickupId) is { } keep)
                    {
                        // keep the user's grouping
                        picks.Pickups.FirstOrDefault(p => p.Id == cap.PickupId)?.CaptureIds.RemoveAll(x => x == cap.Id);
                        cap.PickupId = prev.PickupId;
                        keep.CaptureIds.Add(cap.Id);
                    }
                }
                catch
                {
                    errors++;
                }
            }
            picks.Pickups.RemoveAll(p => p.CaptureIds.Count == 0);
            SaveCaptures(fresh);
            SavePickups(picks);
            return (files.Count, fresh.Captures.Count, errors);
        }
    }

    /// Re-apply the in-guitar rule to every capture (after changing it in Settings).
    public int ReapplyInGuitar(InGuitarRule rule)
    {
        lock (_gate)
        {
            var caps = LoadCaptures();
            var changed = 0;
            foreach (var c in caps.Captures)
            {
                var v = rule.Matches(c.FileName, c.Integrity);
                if (v != c.InGuitar) { c.InGuitar = v; changed++; }
            }
            if (changed > 0)
            {
                Snapshot("before re-applying in-guitar rule");
                SaveCaptures(caps);
            }
            return changed;
        }
    }
}

/// File helpers with Foundation's FileManager semantics.
internal static class FileUtil
{
    /// FileManager.copyItem for a folder: recursive, fails if the destination exists.
    internal static void CopyDirectory(string from, string to)
    {
        if (Path.Exists(to)) throw new IOException($"“{Path.GetFileName(to)}” already exists.");
        Directory.CreateDirectory(to);
        foreach (var d in Directory.EnumerateDirectories(from, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, d)));
        foreach (var f in Directory.EnumerateFiles(from, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
            File.Copy(f, Path.Combine(to, Path.GetRelativePath(from, f)));
    }

    /// FileManager.removeItem: a file or a whole folder.
    internal static void RemoveItem(string path)
    {
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        else if (File.Exists(path)) File.Delete(path);
        else throw new FileNotFoundException(path);
    }

    /// Data.write(options: .withoutOverwriting): fails if the file exists.
    internal static void WriteNew(string path, byte[] bytes)
    {
        using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        fs.Write(bytes);
    }
}
