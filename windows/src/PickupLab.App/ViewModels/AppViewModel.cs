using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PickupLab.App.Interim; // TODO(core-merge): remove; Library comes from PickupLab.Core.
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
}

/// App-wide state, the Windows counterpart of AppModel.swift: settings, the loaded library, the selected
/// section and pickup, compare/report selections, sync status and toasts.
public sealed partial class AppViewModel : ObservableObject
{
    public const int MaxCompare = 6;
    public const int MaxReport = 3;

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
    [ObservableProperty] private PageViewModel? _currentPage;
    [ObservableProperty] private SidebarItem? _selectedSidebarItem;
    [ObservableProperty] private string? _toast;
    [ObservableProperty] private bool _syncing;
    [ObservableProperty] private string? _lastSyncMessage;
    [ObservableProperty] private ImageSource? _backgroundImage;

    public ObservableCollection<string> CompareIds { get; } = [];
    public ObservableCollection<string> ReportIds { get; } = [];
    public IReadOnlyList<SidebarItem> SidebarItems { get; }

    public string AppVersion { get; } = "Version " +
        (Assembly.GetEntryAssembly()?.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "dev");

    public AppViewModel(AppConfig config, IDialogService dialogs)
    {
        _config = config;
        _dialogs = dialogs;
        Service = new LibraryService(config);
        var items = new List<SidebarItem>();
        foreach (var (title, sections) in AppSections.Groups)
        {
            items.Add(new SidebarItem(null, title, ""));
            items.AddRange(sections.Select(s => new SidebarItem(s, s.Title(), s.Glyph())));
        }
        SidebarItems = items;
        SelectedSidebarItem = items.First(i => i.Section == AppSection.Library);
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); Toast = null; };
        CompareIds.CollectionChanged += (_, _) => { UpdateBadges(); NotifySelections(); };
        ReportIds.CollectionChanged += (_, _) => { UpdateBadges(); NotifySelections(); };
        LoadBackground();
    }

    // MARK: Startup

    /// Reads the library and applies the launch hooks. Never writes to the data folder.
    public void Start()
    {
        Reload();
        // PICKUPLAB_OPEN_BACKUP=<file>: TODO(core-merge): open the backup viewer (BackupArchive, Core-B) once it exists.
        if (Environment.GetEnvironmentVariable("PICKUPLAB_OPEN_BACKUP") is { Length: > 0 } backup)
            ShowToast($"Opening backups ({Path.GetFileName(backup)}) is not in the Windows version yet.");
        if (Environment.GetEnvironmentVariable("PICKUPLAB_OPEN_PICKUP") is { Length: > 0 } open && Library.View(open) is not null)
        {
            Section = AppSection.Library;
            SelectedPickupId = open;
        }
        if (AppSections.FromRawValue(Environment.GetEnvironmentVariable("PICKUPLAB_SECTION")) is { } s) Section = s;
        if (Environment.GetEnvironmentVariable("PICKUPLAB_COMPARE") is { Length: > 0 } cmp)
        {
            CompareIds.Clear();
            foreach (var id in cmp.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                         .Where(id => Library.View(id) is not null).Take(MaxCompare))
                CompareIds.Add(id);
            Section = AppSection.Compare;
        }
        ShowPage();
        // TODO(core-merge): syncOnLaunch (if Config.SyncOnLaunch && DeviceConfigured) and the auto-sync /
        // full-check timers (Config.AutoSyncMinutes, Config.FullCheckHours) start here once Store.Sync exists.
    }

    public void Reload()
    {
        var r = Service.Load();
        Library = r.Library;
        Updates = r.Updates;
        LoadError = r.Error;
        foreach (var p in _pages.Values) p.OnLibraryChanged();
        // Drop selections for pickups that are gone or hidden.
        foreach (var id in CompareIds.Where(id => Library.Views.All(v => v.Id != id)).ToList()) CompareIds.Remove(id);
        foreach (var id in ReportIds.Where(id => Library.Views.All(v => v.Id != id)).ToList()) ReportIds.Remove(id);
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
        if (!ReferenceEquals(item, SelectedSidebarItem)) SelectedSidebarItem = item;
        ShowPage();
    }

    partial void OnSelectedSidebarItemChanged(SidebarItem? value)
    {
        if (value?.Section is { } s)
        {
            if (s == AppSection.Library && Section == AppSection.Library) SelectedPickupId = null; // clicking Library again goes back to the grid
            Section = s;
        }
    }

    partial void OnSelectedPickupIdChanged(string? value) => ShowPage();

    bool _restoring;

    void ShowPage()
    {
        if (_restoring) return;
        PageViewModel page = Section == AppSection.Library && SelectedPickupId is { } id && Library.View(id) is not null
            ? CurrentPage is PickupDetailViewModel d && d.PickupId == id ? d : new PickupDetailViewModel(this, id)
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
                        Section = AppSection.Library;
                        SelectedSidebarItem = SidebarItems.First(i => i.Section == AppSection.Library);
                    }
                    finally { _restoring = false; }
                    return;
                }
            }
            CurrentPage = page;
            page.OnShown();
        }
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
        _ => new PlaceholderViewModel(this, s),
    };

    [RelayCommand]
    public void OpenPickup(string? id)
    {
        if (id is null) return;
        Section = AppSection.Library;
        SelectedPickupId = id;
    }

    [RelayCommand]
    void BackToLibrary() => SelectedPickupId = null;

    [RelayCommand]
    void OpenSettings() => _dialogs.ShowSettings();

    [RelayCommand]
    void EditDeviceAddress() => _dialogs.EditDeviceAddress();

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
        if (ReportIds.Count >= MaxReport) { ShowToast("A report covers up to 3 pickups"); return; }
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
                AppSection.Hidden => Library.AllViews.Count - Library.Views.Count is > 0 and var n ? n.ToString() : null,
                AppSection.Updates => Updates.Pending.Count > 0 ? Updates.Pending.Count.ToString() : null,
                _ => null,
            };
        }
    }

    // MARK: Edits

    /// Saves edited pickups (snapshot first) and reloads. Returns false and shows the error if it fails.
    public bool SavePickups(IReadOnlyList<Pickup> edits)
    {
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

    public string? LastSyncText => LastSyncMessage ?? (Library.LastSync is { } s ? $"{s.Message} · {Fmt.Date(s.At)}" : null);

    /// unconfigured / syncing / never / ok / offline / error: the sidebar dot colour.
    public string StatusState => !DeviceConfigured ? "unconfigured" : Syncing ? "syncing"
        : Library.LastSync is not { } last ? "never" : last.Ok ? "ok" : last.Offline == true ? "offline" : "error";

    public string? PendingUpdatesText => Updates.Pending.Count switch
    {
        0 => null,
        1 => "1 update waiting",
        var n => $"{n} updates waiting",
    };

    public string CaptureCountText => $"{Library.Captures.Count} captures";

    partial void OnSyncingChanged(bool value) => OnPropertyChanged(nameof(StatusState));
    partial void OnLastSyncMessageChanged(string? value) => OnPropertyChanged(nameof(LastSyncText));

    [RelayCommand]
    async Task Sync()
    {
        if (Syncing) return;
        if (!DeviceConfigured) { LastSyncMessage = "Set the device address in Settings > Device"; return; }
        // TODO(core-merge): run Store.Sync(DeviceClient(Config)) (Core-B) on a background thread, then Reload(),
        // set LastSyncMessage from the SyncLogEntry, toast new captures and route changed files to Updates.
        Syncing = true;
        try
        {
            await Task.Yield();
            LastSyncMessage = "Syncing is not in the Windows version yet. Use Settings > Device > Test connection to check the address.";
        }
        finally { Syncing = false; }
    }

    /// Saves a new device address (from the sidebar editor or Settings) and refreshes the status panel.
    public bool SetDeviceAddress(string host, int port)
    {
        var cfg = Config.Copy();
        cfg.DeviceHost = LibraryService.CleanHost(host);
        cfg.DevicePort = port;
        return ApplyConfig(cfg);
    }

    /// Saves settings to the settings file and reloads the library if the folders changed.
    public bool ApplyConfig(AppConfig cfg)
    {
        try { AppConfigStore.Save(cfg); }
        catch (Exception e)
        {
            _dialogs.ShowError("Could not save settings", e.Message);
            return false;
        }
        var foldersChanged = new DataPaths(cfg) != new DataPaths(Config);
        Config = cfg;
        Service.UseConfig(cfg);
        LoadBackground();
        if (foldersChanged) Reload();
        OnPropertyChanged(nameof(DeviceConfigured));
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
