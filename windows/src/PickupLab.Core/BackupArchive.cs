// C# counterpart of Sources/PickupLabCore/BackupArchive.swift.
// The Mac app zips with `ditto -c -k --keepParent`; this writes the same layout with System.IO.Compression
// (the backup folder as the single top entry, forward slashes, UTF-8 names), and reads zips from either app,
// skipping the `__MACOSX/` and `._*` entries ditto adds for extended attributes.
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Serialization;

namespace PickupLab.Core;

// MARK: - Backup files (export / import with merge)

/// Describes a backup file. Stored as manifest.json at the top of the zip.
public sealed class BackupManifest
{
    [JsonPropertyName("format")] public int Format { get; set; } = 1;
    [JsonPropertyName("app")] public string App { get; set; } = "Pickup Lab";
    [JsonPropertyName("appVersion")] public string AppVersion { get; set; } = "";
    [JsonPropertyName("createdAt")] public string CreatedAt { get; set; } = "";
    [JsonPropertyName("pickups")] public int Pickups { get; set; }
    [JsonPropertyName("captures")] public int Captures { get; set; }
    [JsonPropertyName("rawFiles")] public int RawFiles { get; set; }
}

/// An opened (unzipped) backup file, ready to compare with the library.
public sealed class BackupContents
{
    public string FileName { get; set; } = "";
    public BackupManifest Manifest { get; set; } = new();
    /// The unzipped backup folder (holds db/, config/, batches/, raw/, reports/specs/). Deleted after import or cancel.
    public string Folder { get; set; } = "";
    public CapturesDb Captures { get; set; } = new();
    public PickupsDb Pickups { get; set; } = new();
    public OptionsConfig? Options { get; set; }
    public BatchFolder Batches { get; set; } = new();
}

/// One changed value in a pickup that exists in both the library and the backup.
public sealed record BackupFieldChange(string Field, string Mine, string Backup)
{
    public string Id => Field;
}

/// A pickup that was edited differently in the library and in the backup.
public sealed class PickupConflict(Pickup mine, Pickup backup, List<BackupFieldChange> changes)
{
    public Pickup Mine { get; } = mine;
    public Pickup Backup { get; } = backup;
    public List<BackupFieldChange> Changes { get; } = changes;
    public string Id => Mine.Id;
    /// The backup's copy was changed more recently than the library's.
    public bool BackupIsNewer => string.CompareOrdinal(Backup.UpdatedAt, Mine.UpdatedAt) > 0;
}

public enum MergeChoice { KeepMine, UseBackup }

public static class MergeChoiceExtensions
{
    public static string Label(this MergeChoice c) => c == MergeChoice.KeepMine ? "Keep mine" : "Use backup";
}

/// What importing a backup would change. Nothing is written until `Store.ApplyBackup` is called.
public sealed class BackupMergePlan
{
    /// Pickups only in the backup (added as they are).
    public List<Pickup> NewPickups { get; set; } = [];
    /// Captures only in the backup.
    public List<Capture> NewCaptures { get; set; } = [];
    /// Captures in the backup that were deleted from this library. Only restored if chosen.
    public List<Capture> DeletedHere { get; set; } = [];
    /// Pickups that differ: the user chooses which copy wins.
    public List<PickupConflict> Conflicts { get; set; } = [];
    public int IdenticalPickups { get; set; }
    /// Pickups in the library that aren't in the backup (always kept).
    public int OnlyInLibrary { get; set; }
    public int NewDropdownValues { get; set; }
    public int NewReportSpecs { get; set; }
    /// Batches (folder names) only in the backup.
    public List<string> NewBatches { get; set; } = [];
    /// Batches in both, where the backup's copy has more measurements and so replaces the library's.
    public List<string> UpdatedBatches { get; set; } = [];
    public bool IsEmpty => NewPickups.Count == 0 && NewCaptures.Count == 0 && DeletedHere.Count == 0 && Conflicts.Count == 0
        && NewDropdownValues == 0 && NewReportSpecs == 0 && NewBatches.Count == 0 && UpdatedBatches.Count == 0;
}

public sealed class BackupImportResult
{
    public int PickupsAdded { get; set; }
    public int CapturesAdded { get; set; }
    public int CapturesRestored { get; set; }
    public int ConflictsFromBackup { get; set; }
    public int ConflictsKept { get; set; }
    public int RawFilesCopied { get; set; }
    public int DropdownValuesAdded { get; set; }
    public int ReportSpecsAdded { get; set; }
    public int BatchesAdded { get; set; }
    public int BatchesUpdated { get; set; }

    public string Summary
    {
        get
        {
            var parts = new List<string>();
            if (PickupsAdded > 0) parts.Add($"{PickupsAdded} pickup{(PickupsAdded == 1 ? "" : "s")} added");
            if (CapturesAdded > 0) parts.Add($"{CapturesAdded} capture{(CapturesAdded == 1 ? "" : "s")} added");
            if (CapturesRestored > 0) parts.Add($"{CapturesRestored} restored");
            if (ConflictsFromBackup > 0) parts.Add($"{ConflictsFromBackup} updated from the backup");
            if (ConflictsKept > 0) parts.Add($"{ConflictsKept} kept as they were");
            if (DropdownValuesAdded > 0) parts.Add($"{DropdownValuesAdded} dropdown value{(DropdownValuesAdded == 1 ? "" : "s")} added");
            if (ReportSpecsAdded > 0) parts.Add($"{ReportSpecsAdded} report record{(ReportSpecsAdded == 1 ? "" : "s")} added");
            if (BatchesAdded > 0) parts.Add($"{BatchesAdded} batch{(BatchesAdded == 1 ? "" : "es")} added");
            if (BatchesUpdated > 0) parts.Add($"{BatchesUpdated} batch{(BatchesUpdated == 1 ? "" : "es")} updated");
            return parts.Count == 0 ? "Nothing to change: the library already has everything in the backup" : string.Join(", ", parts);
        }
    }
}

public enum BackupErrorKind { NotABackup, ZipFailed, NewerFormat }

public sealed class BackupException : Exception
{
    public BackupErrorKind Kind { get; }
    BackupException(BackupErrorKind kind, string message, Exception? inner = null) : base(message, inner) { Kind = kind; }

    public static BackupException NotABackup() =>
        new(BackupErrorKind.NotABackup, "This file isn't a Pickup Lab backup (no manifest.json or database inside).");
    public static BackupException ZipFailed(string m, Exception? inner = null) =>
        new(BackupErrorKind.ZipFailed, $"Couldn't read or write the zip file: {m}", inner);
    public static BackupException NewerFormat(int f) =>
        new(BackupErrorKind.NewerFormat, $"This backup was made by a newer version of Pickup Lab (format {f}). Update the app to import it.");
}

/// Zip reading and writing compatible with macOS `ditto -c -k --keepParent` / `ditto -x -k`.
public static class Zip
{
    /// Zips `folder` with the folder itself as the top entry (ditto's --keepParent).
    public static void CreateKeepingParent(string folder, string zipPath)
    {
        var top = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
        try
        {
            using var fs = new FileStream(zipPath, FileMode.CreateNew, FileAccess.Write);
            using var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false, entryNameEncoding: Encoding.UTF8);
            zip.CreateEntry(top + "/");
            var opts = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 };
            var entries = Directory.EnumerateFileSystemEntries(folder, "*", opts)
                .Select(p => (Path: p, Rel: Path.GetRelativePath(folder, p).Replace('\\', '/'), IsDir: Directory.Exists(p)))
                .OrderBy(e => e.Rel, StringComparer.Ordinal);
            foreach (var e in entries)
            {
                var name = $"{top}/{e.Rel}";
                if (e.IsDir) { zip.CreateEntry(name + "/"); continue; }
                zip.CreateEntryFromFile(e.Path, name, CompressionLevel.Optimal);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            throw BackupException.ZipFailed(e.Message, e);
        }
    }

    /// True for entries macOS adds for Finder metadata, which aren't part of the backup.
    public static bool IsMacMetadata(string entryName)
    {
        var n = entryName.Replace('\\', '/');
        if (n.StartsWith("__MACOSX/", StringComparison.Ordinal) || n == "__MACOSX") return true;
        var last = n.TrimEnd('/');
        last = last[(last.LastIndexOf('/') + 1)..];
        return last.StartsWith("._", StringComparison.Ordinal) || last == ".DS_Store";
    }

    /// Extracts every entry into `dest`, skipping Mac metadata. Refuses entries that would land outside `dest`.
    public static void Extract(string zipPath, string dest)
    {
        try
        {
            var root = Path.GetFullPath(dest);
            var rootWithSep = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
            using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Read, Encoding.UTF8);
            foreach (var e in zip.Entries)
            {
                if (IsMacMetadata(e.FullName)) continue;
                var parts = e.FullName.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) continue;
                if (parts.Any(p => p is "." or "..") || e.FullName.StartsWith('/'))
                    throw BackupException.ZipFailed($"unsafe entry {e.FullName}");
                var target = Path.GetFullPath(Path.Combine([root, .. parts]));
                if (!target.StartsWith(rootWithSep, StringComparison.Ordinal)) throw BackupException.ZipFailed($"unsafe entry {e.FullName}");
                if (e.FullName.EndsWith('/') || e.FullName.EndsWith('\\')) { Directory.CreateDirectory(target); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                e.ExtractToFile(target, overwrite: false);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            throw BackupException.ZipFailed(e.Message, e);
        }
    }
}

public sealed partial class Store
{
    /// "PickupLab-Backup-2026-12-02_1834.zip"
    public static string BackupFileName(DateTime? d = null) => $"PickupLab-Backup-{Iso.FileStamp(d ?? DateTime.Now)}.zip";

    /// Writes one zip holding the database, config (dropdowns, logo, background), batches, report records and every raw
    /// capture file the library uses. Reads only; the library isn't changed.
    public BackupManifest ExportBackup(string zipPath, string appVersion)
    {
        lock (_gate)
        {
            var caps = LoadCaptures();
            var picks = LoadPickups();
            var stage = Path.Combine(Path.GetTempPath(), $"pickuplab-export-{Guid.NewGuid().ToString().ToUpperInvariant()}");
            var top = Path.Combine(stage, Path.GetFileNameWithoutExtension(zipPath));
            try
            {
                Directory.CreateDirectory(top);
                if (Directory.Exists(Paths.Db)) FileUtil.CopyDirectory(Paths.Db, Path.Combine(top, "db"));
                if (Directory.Exists(Paths.Config)) FileUtil.CopyDirectory(Paths.Config, Path.Combine(top, "config"));
                if (Directory.Exists(Paths.Specs))
                {
                    Directory.CreateDirectory(Path.Combine(top, "reports"));
                    FileUtil.CopyDirectory(Paths.Specs, Path.Combine(top, "reports", "specs"));
                }
                if (Directory.Exists(Paths.Batches)) FileUtil.CopyDirectory(Paths.Batches, Path.Combine(top, "batches"));
                var rawCount = 0;
                foreach (var c in caps.Captures)
                {
                    var src = Paths.RawFile(c.RawPath);
                    if (SafeRelative(c.RawPath) is not { } rel || !File.Exists(src)) continue;
                    var dst = Path.Combine([top, "raw", .. rel.Split('/')]);
                    if (File.Exists(dst)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                    File.Copy(src, dst);
                    rawCount++;
                }
                var manifest = new BackupManifest
                {
                    AppVersion = appVersion, CreatedAt = Iso.Now(), Pickups = picks.Pickups.Count,
                    Captures = caps.Captures.Count, RawFiles = rawCount,
                };
                JsonFile.Write(manifest, Path.Combine(top, "manifest.json"));
                if (File.Exists(zipPath)) File.Delete(zipPath);
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(zipPath))!);
                Zip.CreateKeepingParent(top, zipPath);
                return manifest;
            }
            finally
            {
                try { Directory.Delete(stage, recursive: true); } catch { }
            }
        }
    }

    /// "raw/2026-12-01/X.txt" -> "2026-12-01/X.txt". Null for anything that could point outside the folder.
    internal static string? SafeRelative(string rawPath)
    {
        var rel = rawPath.StartsWith("raw/", StringComparison.Ordinal) ? rawPath[4..] : rawPath;
        var parts = rel.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (rel.Length == 0 || rel.StartsWith('/') || parts.Any(p => p is ".." or ".")) return null;
        // Windows: a backslash or drive letter would also leave the folder.
        if (rel.Contains('\\') || rel.Contains(':')) return null;
        return rel;
    }

    /// Unzips a backup to a temporary folder and reads it. Nothing in the library changes.
    public static BackupContents OpenBackup(string zipPath)
    {
        var dest = Path.Combine(Path.GetTempPath(), $"pickuplab-import-{Guid.NewGuid().ToString().ToUpperInvariant()}");
        Directory.CreateDirectory(dest);
        try
        {
            Zip.Extract(zipPath, dest);
            // The manifest is at the top, or one folder down (zips made with --keepParent).
            string? folder = null;
            if (File.Exists(Path.Combine(dest, "manifest.json"))) folder = dest;
            else folder = Directory.EnumerateDirectories(dest).FirstOrDefault(d => File.Exists(Path.Combine(d, "manifest.json")));
            if (folder is null) throw BackupException.NotABackup();
            var manifest = JsonFile.Read<BackupManifest>(Path.Combine(folder, "manifest.json"));
            var picks = JsonFile.Read<PickupsDb>(Path.Combine(folder, "db", "pickups.json"));
            if (manifest is null || picks is null) throw BackupException.NotABackup();
            if (manifest.Format > 1) throw BackupException.NewerFormat(manifest.Format);
            var caps = JsonFile.Read<CapturesDb>(Path.Combine(folder, "db", "captures.json")) ?? new CapturesDb();
            OptionsConfig? opts = null;
            try { opts = JsonFile.Read<OptionsConfig>(Path.Combine(folder, "config", "options.json")); } catch { }
            return new BackupContents
            {
                FileName = Path.GetFileName(zipPath), Manifest = manifest, Folder = folder, Captures = caps, Pickups = picks, Options = opts,
                Batches = BatchFolder.Load(Path.Combine(folder, "batches")),
            };
        }
        catch
        {
            try { Directory.Delete(dest, recursive: true); } catch { }
            throw;
        }
    }

    /// Removes the temporary folder an opened backup was unzipped to.
    public static void Discard(BackupContents b)
    {
        var tmp = Path.GetFullPath(Path.GetTempPath());
        var dir = Path.GetFullPath(b.Folder);
        var parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(dir));
        if (parent is not null && Path.GetFileName(parent).StartsWith("pickuplab-import-", StringComparison.Ordinal)) dir = parent;
        if (!dir.StartsWith(tmp, StringComparison.Ordinal) || !Path.GetFileName(Path.TrimEndingDirectorySeparator(dir)).StartsWith("pickuplab-import-", StringComparison.Ordinal)) return;
        try { Directory.Delete(dir, recursive: true); } catch { }
    }

    // MARK: Compare

    /// Compares a backup with the library. Read only.
    public BackupMergePlan PlanImport(BackupContents b)
    {
        lock (_gate)
        {
            var caps = LoadCaptures();
            var picks = LoadPickups();
            var localCaps = caps.Captures.Select(c => c.Id).ToHashSet();
            var deleted = (caps.DeletedIds ?? []).ToHashSet();
            var plan = new BackupMergePlan();
            foreach (var c in b.Captures.Captures.Where(c => !localCaps.Contains(c.Id)))
            {
                if (deleted.Contains(c.Id)) plan.DeletedHere.Add(c); else plan.NewCaptures.Add(c);
            }
            var local = new Dictionary<string, Pickup>();
            foreach (var p in picks.Pickups) local.TryAdd(p.Id, p);
            var backupIds = b.Pickups.Pickups.Select(p => p.Id).ToHashSet();
            var deletedHereIds = plan.DeletedHere.Select(c => c.Id).ToHashSet();
            var captureNames = new Dictionary<string, string>();
            foreach (var c in caps.Captures.Concat(b.Captures.Captures)) captureNames.TryAdd(c.Id, c.Name);
            foreach (var p in b.Pickups.Pickups)
            {
                if (local.TryGetValue(p.Id, out var mine))
                {
                    var changes = Differences(mine, p, captureNames);
                    if (changes.Count == 0) plan.IdenticalPickups++; else plan.Conflicts.Add(new PickupConflict(mine, p, changes));
                }
                else if (p.CaptureIds.Count > 0 && p.CaptureIds.All(deletedHereIds.Contains))
                {
                    continue; // a pickup deleted here: offered through `DeletedHere`
                }
                else
                {
                    plan.NewPickups.Add(p);
                }
            }
            plan.OnlyInLibrary = picks.Pickups.Count(p => !backupIds.Contains(p.Id));
            if (b.Options is { } o) plan.NewDropdownValues = MergeOptions(LoadOptions(), o).Added;
            plan.NewReportSpecs = NewSpecFiles(b).Count;
            var ours = LoadBatches();
            foreach (var (name, batch) in b.Batches.Batches.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                if (ours.Unreadable.Contains(name)) continue;
                if (!ours.Batches.TryGetValue(name, out var have)) plan.NewBatches.Add(name);
                else if (batch.Measurements > have.Measurements) plan.UpdatedBatches.Add(name);
            }
            plan.Conflicts = plan.Conflicts.OrderBy(c => c.Mine.Name, StandardComparer.Instance).ToList();
            plan.NewPickups = plan.NewPickups.OrderBy(p => p.Name, StandardComparer.Instance).ToList();
            return plan;
        }
    }

    static string StatusLabel(PickupStatus s) => s.ToString(); // Swift: rawValue.capitalized

    internal static List<BackupFieldChange> Differences(Pickup a, Pickup b, IReadOnlyDictionary<string, string> captureNames)
    {
        var out_ = new List<BackupFieldChange>();
        void Add(string f, string x, string y) { if (x != y) out_.Add(new BackupFieldChange(f, x, y)); }
        Add("Name", a.Name, b.Name);
        Add("Status", StatusLabel(a.EffectiveStatus), StatusLabel(b.EffectiveStatus));
        Add("Maker", a.Maker, b.Maker);
        Add("Model", a.Model, b.Model);
        Add("Serial", a.Serial, b.Serial);
        Add("Installed in", a.Guitar, b.Guitar);
        Add("Tags", string.Join(", ", a.Tags), string.Join(", ", b.Tags));
        Add("Notes", a.Notes, b.Notes);
        foreach (var k in a.Construction.Keys.Union(b.Construction.Keys).Order(StringComparer.Ordinal))
            Add(k, a.Construction.GetValueOrDefault(k) ?? "", b.Construction.GetValueOrDefault(k) ?? "");
        string Caps(Pickup p) => string.Join(", ", p.CaptureIds.Select(id => captureNames.GetValueOrDefault(id) ?? id).Order(StringComparer.Ordinal));
        if (!a.CaptureIds.ToHashSet().SetEquals(b.CaptureIds)) Add("Captures", Caps(a), Caps(b));
        return out_;
    }

    internal static (OptionsConfig Merged, int Added) MergeOptions(OptionsConfig mine, OptionsConfig theirs)
    {
        var out_ = JsonFile.Deserialize<OptionsConfig>(JsonFile.Serialize(mine))!;
        var added = 0;
        foreach (var list in theirs.Lists)
        {
            var mineList = out_.Lists.FirstOrDefault(l => l.Id == list.Id);
            if (mineList is null) continue;
            foreach (var item in list.Items)
            {
                var existing = mineList.Items.FirstOrDefault(i => string.Equals(i.Value, item.Value, StringComparison.OrdinalIgnoreCase));
                if (existing is not null)
                {
                    var known = existing.Aliases.Select(a => a.ToLowerInvariant()).ToHashSet();
                    var extra = item.Aliases.Where(a => !known.Contains(a.ToLowerInvariant())).ToList();
                    existing.Aliases.AddRange(extra);
                }
                else
                {
                    mineList.Items.Add(JsonFile.Deserialize<OptionItem>(JsonFile.Serialize(item))!);
                    added++;
                }
            }
        }
        return (out_, added);
    }

    List<string> NewSpecFiles(BackupContents b)
    {
        var dir = Path.Combine(b.Folder, "reports", "specs");
        if (!Directory.Exists(dir)) return [];
        return Directory.EnumerateFiles(dir)
            .Where(f => Path.GetExtension(f) == ".json" && !File.Exists(Path.Combine(Paths.Specs, Path.GetFileName(f))))
            .ToList();
    }

    // MARK: Apply

    /// Merges a backup into the library. A snapshot is taken first, so Settings > Maintenance > Restore undoes it.
    /// - Pickups and captures only in the backup are added; anything only in the library is kept.
    /// - Each conflict takes the copy chosen in `choices` (missing entries keep the library's copy).
    /// - Captures deleted here come back only if their id is in `restore`.
    /// - Batches only in the backup are added; when both have one, the copy with more measurements is kept.
    /// - Dropdown values are merged; logo, background and report records are added only if missing.
    /// - The device index is never moved backwards, so a sync won't re-download or skip files because of the import.
    public BackupImportResult ApplyBackup(BackupContents b, IReadOnlyDictionary<string, MergeChoice> choices,
                                          IReadOnlySet<string>? restore = null)
    {
        restore ??= new HashSet<string>();
        lock (_gate)
        {
            var plan = PlanImport(b);
            Snapshot($"before importing backup {b.FileName}");
            var caps = LoadCaptures();
            var picks = LoadPickups();
            var result = new BackupImportResult();
            var previouslyEmpty = picks.Pickups.Where(p => p.CaptureIds.Count == 0).Select(p => p.Id).ToHashSet();

            // Captures (same id = same bytes, so a capture in both is never a conflict).
            var restoring = plan.DeletedHere.Where(c => restore.Contains(c.Id)).ToList();
            foreach (var c0 in plan.NewCaptures.Concat(restoring))
            {
                var c = c0.Copy();
                caps.Captures.Add(c);
                if (SafeRelative(c.RawPath) is { } rel)
                {
                    var src = Path.Combine([b.Folder, "raw", .. rel.Split('/')]);
                    var dst = Paths.RawFile(c.RawPath);
                    if (!File.Exists(dst) && File.Exists(src))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                        File.Copy(src, dst);
                        result.RawFilesCopied++;
                    }
                }
            }
            result.CapturesAdded = plan.NewCaptures.Count;
            result.CapturesRestored = restoring.Count;
            if (restoring.Count > 0)
            {
                var r = restoring.Select(c => c.Id).ToHashSet();
                caps.DeletedIds = (caps.DeletedIds ?? []).Where(id => !r.Contains(id)).ToList();
                if (caps.DeletedIds.Count == 0) caps.DeletedIds = null;
            }
            foreach (var (name, entry) in b.Captures.Index)
                if (!caps.Index.ContainsKey(name)) caps.Index[name] = new IndexEntry { Size = entry.Size, CaptureId = entry.CaptureId };

            // Pickups.
            var preferred = new HashSet<string>(); // pickups whose capture grouping wins
            foreach (var conflict in plan.Conflicts)
            {
                var i = picks.Pickups.FindIndex(p => p.Id == conflict.Id);
                if (i < 0) continue;
                if (choices.TryGetValue(conflict.Id, out var choice) && choice == MergeChoice.UseBackup)
                {
                    picks.Pickups[i] = conflict.Backup.Copy();
                    preferred.Add(conflict.Id);
                    result.ConflictsFromBackup++;
                }
                else
                {
                    result.ConflictsKept++;
                }
            }
            var restoringIds = restoring.Select(c => c.Id).ToHashSet();
            var localIds = picks.Pickups.Select(p => p.Id).ToHashSet();
            var added = plan.NewPickups.ToList();
            // Bring back pickups whose captures are being restored.
            foreach (var p in b.Pickups.Pickups)
                if (!localIds.Contains(p.Id) && !added.Any(a => a.Id == p.Id) && p.CaptureIds.Any(restoringIds.Contains)) added.Add(p);
            foreach (var p in added) { picks.Pickups.Add(p.Copy()); preferred.Add(p.Id); }
            result.PickupsAdded = added.Count;

            // Each capture belongs to exactly one pickup: chosen/added pickups claim first, then the library's.
            var allCaps = caps.Captures.Select(c => c.Id).ToHashSet();
            var owner = new Dictionary<string, string>();
            foreach (var p in picks.Pickups.OrderBy(p => preferred.Contains(p.Id) ? 0 : 1)) // stable
            {
                p.CaptureIds = p.CaptureIds.Where(id =>
                {
                    if (!allCaps.Contains(id) || owner.ContainsKey(id)) return false;
                    owner[id] = p.Id;
                    return true;
                }).ToList();
            }
            // Captures nobody claimed go back to the pickup they name, or a new one.
            foreach (var c in caps.Captures.Where(c => !owner.ContainsKey(c.Id)))
            {
                if (picks.Pickups.FirstOrDefault(p => p.Id == c.PickupId) is { } named)
                {
                    named.CaptureIds.Add(c.Id);
                    owner[c.Id] = c.PickupId;
                }
                else
                {
                    var np = Sync.NewPickup(c.Name, picks.Pickups);
                    np.CaptureIds = [c.Id];
                    picks.Pickups.Add(np);
                    owner[c.Id] = np.Id;
                }
            }
            foreach (var c in caps.Captures) c.PickupId = owner.GetValueOrDefault(c.Id) ?? c.PickupId;
            picks.Pickups.RemoveAll(p => p.CaptureIds.Count == 0 && !previouslyEmpty.Contains(p.Id));

            SaveCaptures(caps);
            SavePickups(picks);

            // Dropdowns, branding images, report records.
            if (b.Options is { } o)
            {
                var current = LoadOptions();
                var m = MergeOptions(current, o);
                if (JsonFile.Serialize(m.Merged) != JsonFile.Serialize(current)) JsonFile.Write(m.Merged, Paths.Options);
                result.DropdownValuesAdded = m.Added;
            }
            var cfg = Path.Combine(b.Folder, "config");
            if (Directory.Exists(cfg))
            {
                foreach (var f in Directory.EnumerateFileSystemEntries(cfg).Where(f => Path.GetFileName(f) != "options.json"))
                {
                    var dst = Path.Combine(Paths.Config, Path.GetFileName(f));
                    if (Path.Exists(dst)) continue;
                    Directory.CreateDirectory(Paths.Config);
                    try { if (Directory.Exists(f)) FileUtil.CopyDirectory(f, dst); else File.Copy(f, dst); } catch { }
                }
            }
            var specs = NewSpecFiles(b);
            if (specs.Count > 0) Directory.CreateDirectory(Paths.Specs);
            foreach (var f in specs) File.Copy(f, Path.Combine(Paths.Specs, Path.GetFileName(f)));
            result.ReportSpecsAdded = specs.Count;

            foreach (var name in plan.NewBatches.Concat(plan.UpdatedBatches))
            {
                var to = Path.Combine(Paths.Batches, name);
                Directory.CreateDirectory(to);
                foreach (var f in BatchFolder.Files)
                {
                    var from = Path.Combine(b.Folder, "batches", name, f);
                    if (!File.Exists(from)) continue;
                    // Copied beside the old file, then renamed over it, so a crash can't leave half a batch.
                    var tmp = Path.Combine(to, $".{f}.{Guid.NewGuid():N}.tmp");
                    File.Copy(from, tmp);
                    File.Move(tmp, Path.Combine(to, f), overwrite: true);
                }
            }
            result.BatchesAdded = plan.NewBatches.Count;
            result.BatchesUpdated = plan.UpdatedBatches.Count;
            return result;
        }
    }
}

/// Foundation's `localizedStandardCompare` (Finder order), which the Mac app uses to sort names:
/// whitespace, then punctuation, then numbers (compared by value), then letters ignoring case and accents;
/// ties go unaccented first, then lowercase first. Written out because the app runs with invariant globalization.
internal sealed class StandardComparer : IComparer<string>
{
    public static readonly StandardComparer Instance = new();

    // ICU root collation order for common ASCII punctuation and symbols.
    const string PunctOrder = "_-,;:!?.'\"()[]{}@*/\\&#%`^+<=>|~$";

    static int Class(char c) => char.IsWhiteSpace(c) ? 0 : char.IsAsciiDigit(c) ? 2 : char.IsLetterOrDigit(c) ? 3 : 1;

    // Accent folding for Latin letters. Written as a table because string.Normalize does not decompose
    // under InvariantGlobalization.
    const string Accented = "ÀÁÂÃÄÅàáâãäåÇçÈÉÊËèéêëÌÍÎÏìíîïÑñÒÓÔÕÖØòóôõöøÙÚÛÜùúûüÝýÿŠšŽžŒœ";
    const string Plain    = "aaaaaaaaaaaacceeeeeeeeiiiiiiiinnoooooooooooouuuuuuuuyyysszzoo";

    static char Base(char c)
    {
        var i = Accented.IndexOf(c);
        return i >= 0 ? Plain[i] : char.ToLowerInvariant(c);
    }

    static int Marks(string t) => t.Count(c => Accented.IndexOf(c) >= 0);

    static int Primary(string x, string y)
    {
        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            char a = x[i], b = y[j];
            int ca = Class(a), cb = Class(b);
            if (ca != cb) return ca.CompareTo(cb);
            if (ca == 2)
            {
                int si = i, sj = j;
                while (i < x.Length && char.IsAsciiDigit(x[i])) i++;
                while (j < y.Length && char.IsAsciiDigit(y[j])) j++;
                var na = x[si..i].TrimStart('0');
                var nb = y[sj..j].TrimStart('0');
                if (na.Length != nb.Length) return na.Length.CompareTo(nb.Length);
                var c = string.CompareOrdinal(na, nb);
                if (c != 0) return c;
                continue;
            }
            int r;
            if (ca == 1)
            {
                int pa = PunctOrder.IndexOf(a), pb = PunctOrder.IndexOf(b);
                r = pa >= 0 && pb >= 0 ? pa.CompareTo(pb) : pa >= 0 ? -1 : pb >= 0 ? 1 : a.CompareTo(b);
            }
            else r = ca == 0 ? 0 : Base(a).CompareTo(Base(b));
            if (r != 0) return r;
            i++; j++;
        }
        return (x.Length - i).CompareTo(y.Length - j);
    }

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;
        var p = Primary(x, y);
        if (p != 0) return p;
        // Secondary: accents (plain letters first).
        var s = Marks(x).CompareTo(Marks(y));
        if (s != 0) return s;
        // Tertiary: lowercase before uppercase at the first difference.
        for (int i = 0, j = 0; i < x.Length && j < y.Length; i++, j++)
        {
            if (x[i] == y[j]) continue;
            if (char.ToLowerInvariant(x[i]) == char.ToLowerInvariant(y[j])) return char.IsLower(x[i]) ? -1 : 1;
        }
        return string.CompareOrdinal(x, y);
    }
}
