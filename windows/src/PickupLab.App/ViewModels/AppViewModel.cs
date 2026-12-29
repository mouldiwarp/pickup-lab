using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PickupLab.App.Services;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

/// One row in the sidebar: a group header or a section.
public sealed partial class SidebarItem(AppSection? section, string title, string glyph) : ObservableObject
{
    public AppSection? Section { get; } = section;
    public string Title { get; } = title;
    public string Glyph { get; } = glyph;
    public bool IsHeader => Section is null;
    /// Count shown at the right (compare / report selections, hidden pickups, pending updates).
    [ObservableProperty] private string? _badge;
    /// Greyed out until the Tonefinder has said its software is new enough. The page can still be opened, and says what to do.
    [ObservableProperty] private bool _dimmed;
}

/// App-wide state, the Windows counterpart of AppModel.swift: settings, the loaded library, the selected
/// section and pickup, compare/report selections, sync status and toasts.
public sealed partial class AppViewModel : ObservableObject
{
    public const int MaxCompare = 6;
    public const int MaxReport = PickupLab.Reports.ReportExporter.MaxPickups;

    readonly IDialogService _dialogs;
    readonly Dictionary<AppSection, PageViewModel> _pages = [];
    readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(4) };

    public LibraryService Service { get; }
    public UiState Ui { get; } = UiState.Load();
    public IDialogService Dialogs => _dialogs;

    [ObservableProperty] private AppConfig _config;
    [ObservableProperty] private Library _library = Library.Empty;
    [ObservableProperty] private UpdatesDb _updates = new();
    /// Shown as "Data folder problem" above the page.
    [ObservableProperty] private string? _loadError;
    [ObservableProperty] private AppSection _section = AppSection.Library;
    /// Pickup open in the Library's detail page (null = the grid).
    [ObservableProperty] private string? _selectedPickupId;
    /// The batch summary open in Batch Measurement (under the pickup page, if one was opened from it).
    [ObservableProperty] private string? _selectedBatchId;
    /// Set when Reports makes one PDF for each pickup in this batch, instead of one report on ReportIds.
    [ObservableProperty] private string? _reportBatchId;
    [ObservableProperty] private PageViewModel? _currentPage;
    [ObservableProperty] private SidebarItem? _selectedSidebarItem;
    [ObservableProperty] private string? _toast;
    [ObservableProperty] private bool _syncing;
    /// True while a full check (every file downloaded and checksummed) runs.
    [ObservableProperty] private bool _fullChecking;
    [ObservableProperty] private string? _lastSyncMessage;
    [ObservableProperty] private ImageSource? _backgroundImage;

    public ObservableCollection<string> CompareIds { get; } = [];
    public ObservableCollection<string> ReportIds { get; } = [];
    public IReadOnlyList<SidebarItem> SidebarItems { get; }

    /// Backup zips, import, rebuild and snapshot restore (Settings → Maintenance and the launch hook).
    public BackupActions Backups => _backups ??= new BackupActions(this);
    BackupActions? _backups;

    // Keyboard shortcuts matching the Mac's File menu: Ctrl+Shift+B export backup, Ctrl+Shift+I import capture files.
    [RelayCommand] Task ExportBackup() => Backups.ExportBackup();
    [RelayCommand] Task ImportCaptureFiles() => Backups.ImportFiles();

    /// "Version 0.3.2", or "Version 0.3.2-preview.1" for a preview build: the informational version keeps the
    /// pre-release label, which the numeric assembly version drops. The SDK's "+commit" suffix is left off.
    public string AppVersion { get; } = EntryVersion();

    static string EntryVersion()
    {
        var asm = Assembly.GetEntryAssembly();
        var info = asm?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info)) return info.Split('+')[0];
        return asm?.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "dev";
    }

    public AppViewModel(AppConfig config, IDialogService dialogs)
    {
        _config = config;
        _dialogs = dialogs;
        Service = new LibraryService(config);
        var items = new List<SidebarItem>();
        foreach (var (title, sections) in AppSections.Groups)
        {
            items.Add(new SidebarItem(null, title, ""));
            items.AddRange(sections.Select(s => new SidebarItem(s, s.Title(), s.Glyph()) { Dimmed = NeedsFirmware(s) }));
        }
        SidebarItems = items;
        SelectedSidebarItem = items.First(i => i.Section == AppSection.Library);
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); Toast = null; };
        CompareIds.CollectionChanged += (_, _) => { UpdateBadges(); NotifySelections(); };
        ReportIds.CollectionChanged += (_, _) => { UpdateBadges(); NotifySelections(); };
        LoadBackground();
        Direct = new DirectRunner(this);
        BatchRunner = new BatchRunner(this);
    }

    // MARK: Startup

    /// Reads the library and applies the launch hooks. Never writes to the data folder.
    public void Start()
    {
        CopyOldBatches();
        Reload();
        BatchRunner.Resume();
        // Before any page shows: Batch Measurement looks at the Tonefinder itself, which would hold the sync off.
        _ = Config.SyncOnLaunch && DeviceConfigured ? RunSync() : CheckFirmwareIfFree();
        // PICKUPLAB_OPEN_BACKUP=<file>: opens the Import backup review (nothing changes unless the user clicks Import).
        if (Environment.GetEnvironmentVariable("PICKUPLAB_OPEN_BACKUP") is { Length: > 0 } backup)
            _ = Backups.OpenBackupForImport(backup);
        if (Environment.GetEnvironmentVariable("PICKUPLAB_OPEN_PICKUP") is { Length: > 0 } open && Library.View(open) is not null)
        {
            OpenPickup(open);
        }
        // PICKUPLAB_OPEN_BATCH=<folder name> opens that batch's page.
        if (Environment.GetEnvironmentVariable("PICKUPLAB_OPEN_BATCH") is { Length: > 0 } batch && Library.Batch(batch) is not null) OpenBatch(batch);
        if (AppSections.FromRawValue(Environment.GetEnvironmentVariable("PICKUPLAB_SECTION")) is { } s) Section = s;
        if (Environment.GetEnvironmentVariable("PICKUPLAB_COMPARE") is { Length: > 0 } cmp)
        {
            CompareIds.Clear();
            foreach (var id in cmp.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                         .Where(id => Library.View(id) is not null).Take(MaxCompare))
                CompareIds.Add(id);
            Section = AppSection.Compare;
        }
        // PICKUPLAB_REPORT_BATCH=<folder name> opens Reports with one report for each of its pickups.
        if (Environment.GetEnvironmentVariable("PICKUPLAB_REPORT_BATCH") is { Length: > 0 } each && Library.Batch(each) is not null) OpenBatchReports(each);
        // PICKUPLAB_LABELS_BATCH=<folder name> opens Labels with the pickups that passed in a batch.
        if (Environment.GetEnvironmentVariable("PICKUPLAB_LABELS_BATCH") is { Length: > 0 } boxes && Library.Batch(boxes) is not null) OpenBatchLabels(boxes);
        ShowPage();
        ScheduleAutoSync();
        ScheduleFullCheck();
    }

    /// Batches made with Tonefinder's own 3.0.x builds are brought into the data folder, once.
    void CopyOldBatches()
    {
        try
        {
            var n = Service.Store.CopyOldBatches(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(AppConfigStore.Path))!, "batches"));
            if (n > 0) ShowToast($"{n} earlier batch{(n == 1 ? "" : "es")} added to Batch Measurement");
        }
        catch (Exception e) { ShowToast("Could not bring in earlier batches: " + e.Message); }
    }

    public void Reload()
    {
        // Older libraries' raw file names are brought in line with new ones (once per launch, and after a restore).
        try { Service.Store.TidyRawNames(); }
        catch (Exception e) { ShowToast("Could not rename raw files: " + e.Message); }
        var r = Service.Load();
        Library = r.Library;
        SamplesHidden = r.SamplesHidden;
        Updates = r.Updates;
        LoadError = r.Error;
        // Said once, not after every change.
        var unreadable = r.UnreadableBatches ?? [];
        if (!unreadable.SequenceEqual(_unreadableBatches))
        {
            _unreadableBatches = unreadable;
            if (unreadable.Count > 0) ShowToast("Couldn't read these batches: " + string.Join(", ", unreadable));
        }
        OnPropertyChanged(nameof(HasBatchPickups));
        if (ReportBatchId is { } rb && Library.Batch(rb) is null) ReportBatchId = null;
        foreach (var p in _pages.Values) p.OnLibraryChanged();
        // Drop selections for pickups that are gone or hidden.
        foreach (var id in CompareIds.Where(id => Library.Views.All(v => v.Id != id)).ToList()) CompareIds.Remove(id);
        foreach (var id in ReportIds.Where(id => Library.Views.All(v => v.Id != id)).ToList()) ReportIds.Remove(id);
        _batchPage?.OnLibraryChanged();
        if (SelectedBatchId is { } sb && Library.Batch(sb) is null) SelectedBatchId = null;
        if (SelectedPickupId is { } sel && Library.View(sel) is null) SelectedPickupId = null;
        else if (CurrentPage is PickupDetailViewModel d) d.OnLibraryChanged();
        UpdateBadges();
        OnPropertyChanged(nameof(CaptureCountText));
        OnPropertyChanged(nameof(LastSyncText));
        OnPropertyChanged(nameof(StatusState));
        OnPropertyChanged(nameof(PendingUpdatesText));
    }

    // MARK: Navigation

    partial void OnSectionChanged(AppSection value)
    {
        var item = SidebarItems.FirstOrDefault(i => i.Section == value);
        if (!ReferenceEquals(item, SelectedSidebarItem))
        {
            _fromSection = true;
            try { SelectedSidebarItem = item; }
            finally { _fromSection = false; }
        }
        ShowPage();
    }

    partial void OnSelectedSidebarItemChanged(SidebarItem? value)
    {
        if (value?.Section is not { } s || _fromSection || _restoring) return;
        if (s is AppSection.Library or AppSection.BatchMeasurement) Navigate(s, null, null); // not a pickup left open there
        else Section = s;
    }

    partial void OnSelectedPickupIdChanged(string? value) => ShowPage();
    partial void OnSelectedBatchIdChanged(string? value) => ShowPage();

    bool _restoring;
    bool _navigating;
    /// The sidebar is following a change of section, not the user.
    bool _fromSection;
    AppSection _shownSection = AppSection.Library;
    /// The batch under the page that's showing, to go back to if the user keeps their unsaved edits.
    string? _shownBatchId;
    BatchDetailViewModel? _batchPage;
    IReadOnlyList<string> _unreadableBatches = [];

    /// Changes section, pickup and batch together, so no page in between is shown.
    void Navigate(AppSection section, string? pickup, string? batch)
    {
        _navigating = true;
        try
        {
            Section = section;
            SelectedBatchId = batch;
            SelectedPickupId = pickup;
        }
        finally { _navigating = false; }
        ShowPage();
    }

    BatchDetailViewModel BatchPage(BatchView b) => _batchPage?.BatchId == b.Id ? _batchPage : _batchPage = new BatchDetailViewModel(this, b);

    void ShowPage()
    {
        if (_restoring || _navigating) return;
        PageViewModel page = Section is AppSection.Library or AppSection.BatchMeasurement && SelectedPickupId is { } id && Library.View(id) is not null
            ? CurrentPage is PickupDetailViewModel d && d.PickupId == id ? d : new PickupDetailViewModel(this, id)
            : Section == AppSection.BatchMeasurement && Library.Batch(SelectedBatchId) is { } batch ? BatchPage(batch)
            : Section == AppSection.BatchMeasurement && BatchRunner.Job is not null ? _runPage ??= new BatchRunViewModel(this)
            : Page(Section);
        if (!ReferenceEquals(page, CurrentPage))
        {
            if (CurrentPage is PickupDetailViewModel old && !ReferenceEquals(old, page) && old.IsDirty)
            {
                // Leaving with unsaved edits: keep them unless the user lets them go.
                if (!_dialogs.Confirm("Unsaved changes", $"Discard your unsaved changes to {old.Name}?"))
                {
                    _restoring = true;
                    try
                    {
                        SelectedPickupId = old.PickupId;
                        SelectedBatchId = _shownBatchId;
                        Section = _shownSection;
                        SelectedSidebarItem = SidebarItems.First(i => i.Section == _shownSection);
                    }
                    finally { _restoring = false; }
                    // The sidebar is still handling the click and keeps its own highlight, so clear and set it afterwards.
                    Explore.Later(() =>
                    {
                        _restoring = true;
                        try
                        {
                            var item = SelectedSidebarItem;
                            SelectedSidebarItem = null;
                            SelectedSidebarItem = item;
                        }
                        finally { _restoring = false; }
                    });
                    return;
                }
            }
            CurrentPage = page;
            page.OnShown();
        }
        (_shownBatchId, _shownSection) = (SelectedBatchId, Section);
    }

    PageViewModel Page(AppSection s)
    {
        if (!_pages.TryGetValue(s, out var p)) _pages[s] = p = CreatePage(s);
        return p;
    }

    /// Wave 2: return the real view model for each section here.
    PageViewModel CreatePage(AppSection s) => s switch
    {
        AppSection.Library => new LibraryViewModel(this),
        AppSection.Compare => new CompareViewModel(this),
        AppSection.QualityControl => new QualityControlViewModel(this),
        AppSection.ToneMap => new ToneMapViewModel(this),
        AppSection.Similar => new SimilarViewModel(this),
        AppSection.SoundTarget => new SoundTargetViewModel(this),
        AppSection.LoadSim => new LoadSimViewModel(this),
        AppSection.Pairing => new PairingViewModel(this),
        AppSection.BulkEdit => new BulkEditViewModel(this),
        AppSection.SyncLog => new SyncLogViewModel(this),
        AppSection.Hidden => new HiddenArchivedViewModel(this),
        AppSection.DeviceFiles => new DeviceFilesViewModel(this),
        AppSection.Updates => new UpdatesViewModel(this),
        AppSection.Reports => new ReportsViewModel(this),
        AppSection.Labels => new LabelsViewModel(this),
        AppSection.DirectControl => new DirectControlViewModel(this),
        AppSection.BatchMeasurement => new BatchSetupViewModel(this),
        _ => new PlaceholderViewModel(this, s),
    };

    [RelayCommand]
    public void OpenPickup(string? id)
    {
        if (id is not null) Navigate(AppSection.Library, id, null);
    }

    public void OpenBatch(string id) => Navigate(AppSection.BatchMeasurement, null, id);

    /// Setting up a batch, or the one being measured.
    public void ShowBatches() => Navigate(AppSection.BatchMeasurement, null, null);
    BatchRunViewModel? _runPage;
    /// A batch was started or ended, so Batch Measurement shows another page.
    internal void BatchJobChanged() => ShowPage();

    LabelsViewModel LabelsPage => (LabelsViewModel)Page(AppSection.Labels);
    /// Opens Labels with a batch's pickups ticked: the ones that passed.
    public void OpenBatchLabels(string id) { LabelsPage.ChooseBatch(id); Section = AppSection.Labels; }
    public void OpenPickupLabel(string id) { LabelsPage.ChoosePickup(id); Section = AppSection.Labels; }

    /// Opens Quality Control to set the tolerances for a batch with this reference.
    public void EditTolerances(string referenceId)
    {
        var qc = (QualityControlViewModel)Page(AppSection.QualityControl);
        if (Library.View(referenceId) is not null)
        {
            qc.ReferenceId = referenceId;
            if (string.IsNullOrEmpty(qc.UnitId)) qc.UnitId = referenceId;
        }
        Section = AppSection.QualityControl;
    }

    /// Makes a new PDF report on a whole batch, and opens it.
    public async Task ExportBatchReport(BatchView b)
    {
        var (store, config) = (Service.Store, Config);
        try { ShowReport(await Task.Run(() => PickupLab.Reports.ReportExporter.ExportBatchReport(store, b, config))); }
        catch (Exception e) { ShowToast("PDF export failed: " + e.Message); }
    }

    /// Opens the newest report made since the batch last changed, or makes one.
    public async Task OpenBatchReport(BatchView b)
    {
        var store = Service.Store;
        try
        {
            if (await Task.Run(() => PickupLab.Reports.ReportExporter.LatestBatchReport(store, b)) is not { } made) { await ExportBatchReport(b); return; }
            if (Shell.Open(made) is { } error) ShowToast($"Couldn't open {Path.GetFileName(made)}: {error}");
        }
        catch (Exception e) { ShowToast("Couldn't open the report: " + e.Message); }
    }

    /// Opens a PDF just made, or shows it in its folder, as chosen in Settings.
    internal void ShowReport(string path)
    {
        var name = Path.GetFileName(path);
        var error = Config.OpenPdfAfterExport ? Shell.Open(path) : Shell.Reveal(path);
        ShowToast(error is null ? $"Saved {name}" : $"Saved {name}, but couldn't open it: {error}");
    }

    /// Opens Reports, set to make one PDF for each pickup in a batch.
    [RelayCommand]
    public void OpenBatchReports(string? id)
    {
        if (id is null) return;
        ReportBatchId = id;
        Section = AppSection.Reports;
    }

    /// The Library itself, not a pickup or batch left open there.
    public void ShowLibrary() => Navigate(AppSection.Library, null, null);

    // MARK: Batch pickups in the Library and on the Explore pages

    /// Hides "Include batch pickups" while there are no batches.
    public bool HasBatchPickups => Library.BatchOfPickup.Count > 0;

    /// One setting for all of them.
    public bool IncludeBatchPickups
    {
        get => Ui.IncludeBatchPickups;
        set
        {
            if (value == Ui.IncludeBatchPickups) return;
            Ui.IncludeBatchPickups = value;
            Ui.Save();
            OnPropertyChanged();
            foreach (var s in new[] { AppSection.Library, AppSection.ToneMap, AppSection.Similar, AppSection.SoundTarget, AppSection.Pairing })
                if (_pages.TryGetValue(s, out var p)) p.OnLibraryChanged();
        }
    }

    /// The pickups the Explore pages work with.
    public IReadOnlyList<PickupView> ExploreViews => Library.ViewsIncluding(IncludeBatchPickups);

    [RelayCommand]
    void OpenSettings(string? tab = null)
    {
        // Settings may change the device address or folders under a running sync, so stop it first (as on the Mac).
        CancelSync();
        _dialogs.ShowSettings(tab);
    }

    [RelayCommand]
    void EditDeviceAddress() => _dialogs.EditDeviceAddress();

    // MARK: Help (the Mac's Help menu and ? buttons)

    /// The help page for what's on screen: the pickup page, or the sidebar section's topic (Mac: AppModel.helpTopic).
    public string? HelpTopic => CurrentPage is PickupDetailViewModel ? HelpTopics.Pickup
        : CurrentPage is BatchDetailViewModel ? HelpTopics.Batch
        : HelpTopics.ByKey.GetValueOrDefault(Section.RawValue());

    partial void OnCurrentPageChanged(PageViewModel? value) => OnPropertyChanged(nameof(HelpTopic));

    [RelayCommand]
    void OpenHelp(string? topic) => _dialogs.ShowHelp(string.IsNullOrEmpty(topic) ? HelpTopics.Contents : topic);

    /// F1 and Help > Help for This Page; the contents when the page has no topic.
    [RelayCommand]
    void HelpForPage() => _dialogs.ShowHelp(HelpTopic ?? HelpTopics.Contents);

    [RelayCommand]
    void SearchHelp() => _dialogs.ShowHelp(HelpTopics.Contents, focusSearch: true);

    [RelayCommand]
    void ShowAbout() => _dialogs.ShowAbout();

    [RelayCommand]
    static void OpenWebPage(string? url) { if (!string.IsNullOrEmpty(url)) Shell.Open(url); }

    [RelayCommand]
    void ShowUpdates() => Section = AppSection.Updates;

    // MARK: Compare and report selections

    public bool InCompare(string id) => CompareIds.Contains(id);
    public bool InReport(string id) => ReportIds.Contains(id);

    /// Raised when compare/report membership changes, so cards and detail pages refresh their toggles.
    public event EventHandler? SelectionsChanged;
    void NotifySelections() => SelectionsChanged?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    public void ToggleCompare(string? id)
    {
        if (id is null) return;
        if (CompareIds.Remove(id)) return;
        if (CompareIds.Count >= MaxCompare) { ShowToast("Compare holds up to 6 pickups"); return; }
        CompareIds.Add(id);
    }

    [RelayCommand]
    public void ToggleReport(string? id)
    {
        if (id is null) return;
        if (ReportIds.Remove(id)) return;
        if (ReportIds.Count >= MaxReport) { ShowToast($"A report covers up to {MaxReport} pickups"); return; }
        ReportIds.Add(id);
    }

    void UpdateBadges()
    {
        foreach (var i in SidebarItems)
        {
            i.Badge = i.Section switch
            {
                AppSection.Compare => CompareIds.Count > 0 ? CompareIds.Count.ToString() : null,
                AppSection.Reports => ReportIds.Count > 0 ? ReportIds.Count.ToString() : null,
                AppSection.Hidden => Library.HiddenOrArchivedCount is > 0 and var n ? n.ToString() : null,
                AppSection.Updates => Updates.Pending.Count > 0 ? Updates.Pending.Count.ToString() : null,
                _ => null,
            };
        }
    }

    // MARK: Edits

    /// Saves edited pickups (snapshot first) and reloads. Returns false and shows the error if it fails.
    public bool SavePickups(IReadOnlyList<Pickup> edits)
    {
        edits = edits.Where(p => !p.IsSample).ToList(); // built-in samples are read-only
        if (edits.Count == 0) return true;
        try
        {
            var n = Service.UpdatePickups(edits);
            Reload();
            if (n > 1) ShowToast($"Saved changes to {n} pickups");
            else if (n == 1) ShowToast("Saved");
            return true;
        }
        catch (Exception e)
        {
            _dialogs.ShowError("Could not save", e.Message);
            return false;
        }
    }

    // MARK: Device and sync

    public bool DeviceConfigured => LibraryService.CleanHost(Config.DeviceHost).Length > 0;
    public string DeviceAddressText => DeviceConfigured ? Config.DeviceBaseDescription.Replace("http://", "") : "No device set";

    /// Always with the date and time of the last sync, also after a sync in this session (UAT DV-06).
    public string? LastSyncText => (LastSyncMessage ?? Library.LastSync?.Message) is not { } msg ? null
        : Library.LastSync is { } s ? $"{msg} · {Fmt.Date(s.At)}" : msg;

    /// unconfigured / syncing / never / ok / offline / error: the sidebar dot colour.
    public string StatusState => !DeviceConfigured ? "unconfigured" : Syncing ? "syncing"
        : Library.LastSync is not { } last ? "never" : last.Ok ? "ok" : last.Offline == true ? "offline" : "error";

    public string? PendingUpdatesText => Updates.Pending.Count switch
    {
        0 => null,
        1 => "1 update waiting",
        var n => $"{n} updates waiting",
    };

    public string CaptureCountText => $"{Library.OwnCaptures.Count()} captures";

    partial void OnSyncingChanged(bool value)
    {
        OnPropertyChanged(nameof(StatusState));
        OnPropertyChanged(nameof(ShowSyncNow));
        OnPropertyChanged(nameof(SyncProgressText));
        Direct.Changed();
    }

    /// "Sync now" shows when a device is set and no sync is running; Cancel takes its place during a sync.
    public bool ShowSyncNow => DeviceConfigured && !Syncing;

    DateTime? _syncStartedAt;
    SyncProgress? _syncProgress;
    CancellationTokenSource? _syncCts;
    string? _syncingHost;
    readonly System.Windows.Threading.DispatcherTimer _syncClock = new() { Interval = TimeSpan.FromSeconds(1) };

    /// "Syncing · 12 s · 3 of 8 checked · 1 new" while a sync runs (port of syncProgressText in PickupLabApp.swift).
    public string? SyncProgressText
    {
        get
        {
            if (!Syncing || _syncStartedAt is not { } start) return null;
            var parts = new List<string> { "Syncing", $"{Math.Max(0, (int)(DateTime.Now - start).TotalSeconds)} s" };
            if (_syncProgress is { Total: > 0 } p)
            {
                parts.Add($"{p.Checked} of {p.Total} checked");
                if (p.New > 0) parts.Add($"{p.New} new");
            }
            return string.Join(" · ", parts);
        }
    }

    /// Stops a running sync after the file it's on; what was downloaded is kept.
    [RelayCommand]
    public void CancelSync() => _syncCts?.Cancel();

    string HostKey(AppConfig c) => $"{DeviceClient.CleanHost(c.DeviceHost)}:{c.DevicePort}";
    partial void OnLastSyncMessageChanged(string? value) => OnPropertyChanged(nameof(LastSyncText));

    [RelayCommand]
    Task Sync() => RunSync();

    /// Checks the device and downloads anything new. Background checks only log when something happens.
    /// A full check downloads every file and compares checksums, to catch changes that kept the same size.
    /// Port of AppModel.sync.
    public async Task RunSync(bool background = false, bool full = false)
    {
        if (Syncing || ResyncingPickup is not null) return;
        // The Tonefinder's Wi-Fi is off while it measures, and it takes one connection at a time. The next sync catches up.
        if (Measuring) { if (!background) ShowToast(MeasuringNote); return; }
        if (!DeviceConfigured) { LastSyncMessage = "Set the device address in Settings > Device"; return; }
        using var cts = _syncCts = new CancellationTokenSource();
        _syncStartedAt = DateTime.Now;
        _syncProgress = null;
        _syncingHost = HostKey(Config);
        _syncClock.Tick -= OnSyncClock; // subscribe once
        _syncClock.Tick += OnSyncClock;
        _syncClock.Start();
        Syncing = true;
        FullChecking = full;
        List<PendingUpdate>? offer = null;
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        void Progress(SyncProgress p) => dispatcher?.BeginInvoke(() =>
        {
            if (!Syncing || !ReferenceEquals(_syncCts, cts)) return;
            _syncProgress = p;
            OnPropertyChanged(nameof(SyncProgressText));
        });
        try
        {
            // First of all: is its software new enough? No answer is left for the sync itself to report.
            try { await CheckFirmware(timeout: Config.ListTimeoutSeconds, ct: cts.Token); }
            catch (Exception) { }
            SyncLogEntry r;
            try { r = await Service.SyncAsync(background, full, cts.Token, Progress); }
            catch (Exception e)
            {
                LastSyncMessage = "Sync failed: " + e.Message;
                return;
            }
            LastSyncMessage = r.Message;
            Reload();
            if (r.NewCaptures.Count > 0 && !background)
                ShowToast($"{r.NewCaptures.Count} new capture{(r.NewCaptures.Count == 1 ? "" : "s")}");
            if (r.PendingUpdates is { Count: > 0 } names)
                offer = PendingUpdates.Where(u => names.Contains(u.FileName)).ToList();
        }
        finally
        {
            _syncClock.Stop();
            _syncCts = null;
            _syncingHost = null;
            _syncStartedAt = null;
            _syncProgress = null;
            Syncing = false;
            FullChecking = false;
        }
        if (CurrentPage is DeviceFilesViewModel files) await files.Refresh();
        // "Data change detected" prompt, or a toast while Bulk Edit has unsaved changes.
        if (offer is not null) OfferUpdates(offer);
    }

    void OnSyncClock(object? sender, EventArgs e) => OnPropertyChanged(nameof(SyncProgressText));

    CancellationTokenSource? _autoSync, _fullCheck;
    DateTime? _fullCheckRetryAt;

    /// Polls the device every Config.AutoSyncMinutes (0 = off). Port of AppModel.scheduleAutoSync.
    void ScheduleAutoSync()
    {
        _autoSync?.Cancel();
        var minutes = Config.AutoSyncMinutes;
        if (minutes <= 0) return;
        var cts = _autoSync = new CancellationTokenSource();
        _ = Loop();
        async Task Loop()
        {
            try
            {
                while (!cts.IsCancellationRequested)
                {
                    await Task.Delay(TimeSpan.FromMinutes(minutes), cts.Token);
                    if (DeviceConfigured) await RunSync(background: true);
                }
            }
            catch (OperationCanceledException) { }
        }
    }

    /// Full checks run hours apart (Settings > Device), wait for any sync in progress, and never run within
    /// 2 minutes of launch. An unreachable device is retried an hour later. Port of AppModel.scheduleFullCheck.
    void ScheduleFullCheck()
    {
        _fullCheck?.Cancel();
        NextFullCheck = null;
        var hours = Config.FullCheckHours;
        if (hours <= 0) return;
        var cts = _fullCheck = new CancellationTokenSource();
        _ = Loop();
        async Task Loop()
        {
            try
            {
                await Task.Delay(TimeSpan.FromMinutes(2), cts.Token);
                while (!cts.IsCancellationRequested)
                {
                    var last = Iso.Date(Updates.LastFullCheckAt)?.ToLocalTime();
                    var due = last?.AddHours(hours) ?? DateTime.Now;
                    if (_fullCheckRetryAt is { } retry && retry > due) due = retry;
                    NextFullCheck = due > DateTime.Now ? due : DateTime.Now;
                    var wait = due - DateTime.Now;
                    if (wait > TimeSpan.Zero)
                    {
                        // Sleep in chunks so a sleeping PC or a manual full check is picked up.
                        await Task.Delay(wait < TimeSpan.FromMinutes(15) ? wait : TimeSpan.FromMinutes(15), cts.Token);
                        continue;
                    }
                    if (Syncing || Measuring || !DeviceConfigured)
                    {
                        await Task.Delay(TimeSpan.FromMinutes(1), cts.Token);
                        continue;
                    }
                    await RunSync(background: true, full: true);
                    var ran = Iso.Date(Updates.LastFullCheckAt) is { } t && DateTime.UtcNow - t.ToUniversalTime() < TimeSpan.FromMinutes(5);
                    _fullCheckRetryAt = ran ? null : DateTime.Now.AddHours(1);
                }
            }
            catch (OperationCanceledException) { }
        }
    }

    /// Saves a new device address (from the sidebar editor or Settings) and refreshes the status panel.
    public bool SetDeviceAddress(string host, int port)
    {
        var cfg = Config.Copy();
        cfg.DeviceHost = DeviceClient.CleanHost(host);
        cfg.DevicePort = port;
        return ApplyConfig(cfg);
    }

    /// Saves settings to the settings file and reloads the library if the folders changed.
    public bool ApplyConfig(AppConfig cfg)
    {
        // A new device address stops a sync that is talking to the old one.
        if (Syncing && _syncingHost is { } h && h != HostKey(cfg)) CancelSync();
        try { AppConfigStore.Save(cfg); }
        catch (Exception e)
        {
            _dialogs.ShowError("Could not save settings", e.Message);
            return false;
        }
        var foldersChanged = new DataPaths(cfg) != new DataPaths(Config);
        var deviceChanged = HostKey(cfg) != HostKey(Config);
        Config = cfg;
        Service.UseConfig(cfg);
        LoadBackground();
        ScheduleAutoSync();
        ScheduleFullCheck();
        if (foldersChanged) { Reload(); BatchRunner.Resume(); }
        Direct.Changed();
        if (deviceChanged) _ = DeviceChanged();
        OnPropertyChanged(nameof(DeviceConfigured));
        OnPropertyChanged(nameof(ShowSyncNow));
        OnPropertyChanged(nameof(DeviceAddressText));
        OnPropertyChanged(nameof(StatusState));
        return true;
    }

    // MARK: Background and toasts

    public double BackgroundOpacity => Math.Clamp(Config.BackgroundOpacity, 0, 0.8);

    void LoadBackground()
    {
        BackgroundImage = null;
        var p = Config.BackgroundImagePath;
        if (Config.ShowBackground && p.Length > 0)
        {
            try
            {
                var full = DataPaths.Resolve(p);
                if (File.Exists(full))
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.UriSource = new Uri(full);
                    bmp.EndInit();
                    bmp.Freeze();
                    BackgroundImage = bmp;
                }
            }
            catch (Exception) { BackgroundImage = null; } // a bad picture just means no picture
        }
        OnPropertyChanged(nameof(BackgroundOpacity));
    }

    public void ShowToast(string message)
    {
        Toast = message;
        _toastTimer.Stop();
        _toastTimer.Start();
    }
}
