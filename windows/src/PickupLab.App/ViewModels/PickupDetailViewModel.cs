using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PickupLab.App.Controls;
using PickupLab.App.Services;
using PickupLab.App.Themes;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

public sealed record ChoiceItem(string Value, string Label);
public sealed record MetricRow(string Label, string Value, string Help);
public sealed record ChipItem(string Text, string Kind); // Kind: good / warn / neutral
public sealed record DnaRow(string Label, string Value, string Help, double Fraction);

/// One construction field in the editor. `Override` is the user's value ("" = none, so the analyser's
/// value or the inferred one applies). Device values are never edited; clearing goes back to them.
public sealed partial class ConstructionFieldViewModel : ObservableObject
{
    readonly Action _changed;

    public ConstructionFieldViewModel(ResolvedField baseField, OptionList? list, string currentOverride, Action changed)
    {
        _changed = changed;
        Id = baseField.Id;
        Label = baseField.Label;
        IsList = list is not null;
        DeviceRaw = baseField.DeviceRaw;
        // What applies when there is no override: the analyser's value, an inferred one, or nothing.
        Placeholder = baseField.Source switch
        {
            ResolvedField.SourceKind.Device => $"Device: {baseField.Value}",
            ResolvedField.SourceKind.Inferred => $"Inferred: {baseField.Value}",
            _ => baseField.DeviceRaw is { } raw ? $"Device: {raw}" : "Not set",
        };
        BaseSource = baseField.Source;
        Unmapped = baseField.Unmapped;
        if (list is not null)
        {
            Choices.Add(new ChoiceItem("", Placeholder));
            foreach (var i in list.Items.Where(i => !i.IsArchived || i.Value == currentOverride))
                Choices.Add(new ChoiceItem(i.Value, i.Label));
            // An override that is no longer in the list (e.g. removed in Settings) stays visible and selected.
            if (currentOverride.Length > 0 && Choices.All(c => c.Value != currentOverride))
                Choices.Add(new ChoiceItem(currentOverride, currentOverride));
        }
        Override = currentOverride;
    }

    public string Id { get; }
    public string Label { get; }
    public bool IsList { get; }
    public string? DeviceRaw { get; }
    public string Placeholder { get; }
    ResolvedField.SourceKind BaseSource { get; }
    bool Unmapped { get; }
    public ObservableCollection<ChoiceItem> Choices { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOverride), nameof(SourceGlyph), nameof(SourceHelp), nameof(ShowSource), nameof(UnmappedWarning), nameof(ShowPlaceholder))]
    private string _override;

    partial void OnOverrideChanged(string value) => _changed();

    public bool HasOverride => (Override ?? "").Trim().Length > 0;
    public bool ShowPlaceholder => !IsList && !HasOverride;
    /// Show the source icon when the value is the user's own over an analyser value, or straight from the analyser.
    public bool ShowSource => HasOverride ? DeviceRaw is not null : BaseSource == ResolvedField.SourceKind.Device;
    public string SourceGlyph => HasOverride ? "" : ""; // Contact (you) / Component (analyser)
    public string SourceHelp => HasOverride
        ? $"Your value. The analyser recorded \"{DeviceRaw ?? ""}\"; clear this to go back to it."
        : Tips.PickupDeviceValue;
    public string? UnmappedWarning => !HasOverride && Unmapped
        ? $"Device value \"{DeviceRaw ?? ""}\" is not in the {Label} list. Add it as an alias in Settings > Dropdowns."
        : null;

    [RelayCommand]
    void Clear() => Override = "";
}

/// Bench or in-guitar capture block on the detail page.
/// `showRaw` is null for a built-in sample (it has no raw file), which hides the button.
public sealed class CaptureSectionViewModel(Capture c, Action<Capture>? showRaw)
{
    public string Title { get; } = c.InGuitar ? "In-guitar capture" : "Bench capture";
    public string FileLine { get; } = $"{c.FileName} · {Fmt.Date(c.SortDate)}";
    public bool InGuitar => c.InGuitar;
    public IReadOnlyList<MetricRow> Metrics { get; } = Metric.Applicable(c)
        .Select(d => (d, v: c.Metrics[d.Key] ?? (d.Key == MetricKey.Resistance20C ? c.Metrics.Resistance : null)))
        .Where(x => x.v is not null)
        .Select(x => new MetricRow(x.d.Label, x.d.Format(x.v), x.d.Help)).ToList();
    public IReadOnlyList<ChipItem> Integrity { get; } = c.Integrity.Distinct().Select(f =>
    {
        var u = f.ToUpperInvariant();
        var warn = u.Contains("LOW") || u.Contains("FAIL") || u.Contains("WARN");
        var good = u.EndsWith(" OK", StringComparison.Ordinal) || u.Contains("CONF HIGH");
        return new ChipItem(f, warn ? "warn" : good ? "good" : "neutral");
    }).ToList();
    public string Comments { get; } = c.Comments.Trim();
    public bool CanShowRaw { get; } = showRaw is not null;
    public IRelayCommand ShowRawCommand { get; } = new RelayCommand(() => showRaw?.Invoke(c));
}

/// A row of "Captures and versions". `CanSplit` when the pickup has more than one capture ("Split off").
public sealed record HistoryRow(string FileName, string VersionText, string Date, string Id, bool InGuitar, bool CanSplit, IRelayCommand SplitCommand);

/// "Other versions of FILE (v2) are in PICKUP" with Merge into this pickup (Mac: PickupDetailView.mergeBackRow).
public sealed record MergeBackRow(string Text, IRelayCommand MergeCommand);

/// The pickup page (PickupDetailView.swift): response chart, Tone DNA, captures, and the construction editor.
public sealed partial class PickupDetailViewModel : PageViewModel
{
    public string PickupId { get; }
    PickupView _view = null!;

    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _maker = "";
    [ObservableProperty] private string _model = "";
    [ObservableProperty] private string _serial = "";
    [ObservableProperty] private string _guitar = "";
    [ObservableProperty] private string _notes = "";
    [ObservableProperty] private string _tags = "";
    [ObservableProperty] private bool _isDirty;
    [ObservableProperty] private bool _showUnloaded;
    [ObservableProperty] private IReadOnlyList<BodeSeries> _series = [];

    public ObservableCollection<ConstructionFieldViewModel> Fields { get; } = [];
    public ObservableCollection<CaptureSectionViewModel> CaptureSections { get; } = [];
    public ObservableCollection<HistoryRow> History { get; } = [];
    public ObservableCollection<MergeBackRow> MergeBack { get; } = [];
    public ObservableCollection<DnaRow> Dna { get; } = [];

    public override string Title => _view?.Name ?? "Pickup";
    public string Subtitle { get; private set; } = "";
    public bool HasInGuitar => _view.HasInGuitar;
    public bool CanShowUnloaded => _view.Bench?.HasUnloaded == true;
    public double YMin => ResponseScale.Range(DbRange, App.Library).Lower;
    public double YMax => ResponseScale.Range(DbRange, App.Library).Upper;
    public double ChartMinHz => Library.PickupChartMinHz;
    public IReadOnlyList<ChoiceItem> DbRangeChoices => ResponseScale.Choices;

    /// The chart's dB range choice, saved for next time.
    public string DbRange
    {
        get => App.Ui.PickupDbRange;
        set
        {
            if (value is null || value == App.Ui.PickupDbRange) return;
            App.Ui.PickupDbRange = value;
            App.Ui.Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(YMin));
            OnPropertyChanged(nameof(YMax));
        }
    }
    public IReadOnlyList<RadarEntry> DnaRadar { get; private set; } = [];
    public bool HasDna => true;
    public bool DnaEstimated => _view.DnaSource == DnaSource.Estimated;
    public string DnaBadge => DnaEstimated ? "est. DNA" : "Tonefinder";
    public string DnaBadgeHelp => DnaEstimated ? Tips.LibraryDnaEstimated : Tips.LibraryDnaDevice;
    /// Shown in the header while Tone DNA is collapsed: "Brightness 79 · Clarity 82 · …".
    public string DnaSummary => string.Join(" · ", DnaAxes.All.Select(a => $"{a.Label()} {Math.Round(_view.Dna[a]):0}"));
    /// Tone DNA section open or collapsed, remembered for every pickup (pickup.toneDnaExpanded on the Mac).
    public bool DnaExpanded
    {
        get => App.Ui.PickupToneDnaExpanded;
        set
        {
            if (value == App.Ui.PickupToneDnaExpanded) return;
            App.Ui.PickupToneDnaExpanded = value;
            App.Ui.Save();
            OnPropertyChanged();
        }
    }
    public string DnaNote => DnaEstimated
        ? "Estimated by Pickup Lab from the frequency response. The Tonefinder did not rate this capture."
        : "Rated by the Tonefinder.";

    /// A built-in sample: read-only, can only be archived or brought back (Mac: PickupView.isSample).
    public bool IsSample => _view.IsSample;
    public bool IsEditable => !IsSample;
    /// The banner reads "Sample data" (bold) and then this.
    public const string SampleBannerTail = " from the Tonefinder reference library, built into Pickup Lab. It's read-only: compare against "
        + "it, find similar pickups and add it to reports, or archive it to take it out of your library.";

    /// The archive / hide button: "Hide or archive…" for a pickup in the library, "Hidden…" or "Archived…" otherwise.
    /// A sample's button archives or unarchives it straight away.
    public string StatusButtonLabel => IsSample ? (_view.Pickup.IsVisible ? "Archive" : "Unarchive (back to library)")
        : _view.Pickup.IsVisible ? "Hide or archive…" : $"{_view.Pickup.EffectiveStatus}…";
    public string StatusButtonHelp => IsSample ? (_view.Pickup.IsVisible ? Tips.PickupSampleArchive : Tips.PickupSampleUnarchive)
        : _view.Pickup.IsVisible ? Tips.PickupArchiveMenu : Tips.PickupStatusMenu;

    public bool InCompare => App.InCompare(PickupId);
    public bool InReport => App.InReport(PickupId);
    public string CompareLabel => InCompare ? "In Compare" : "Add to Compare";
    public string ReportLabel => InReport ? "In Report" : "Add to Report";

    bool _loading;

    public PickupDetailViewModel(AppViewModel app, string pickupId) : base(app, AppSection.Library)
    {
        PickupId = pickupId;
        _showUnloaded = app.Ui.ShowUnloaded;
        app.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppViewModel.Syncing) or nameof(AppViewModel.ResyncingPickup))
            {
                OnPropertyChanged(nameof(CanResync)); OnPropertyChanged(nameof(Resyncing));
            }
        };
        app.SelectionsChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(InCompare)); OnPropertyChanged(nameof(InReport));
            OnPropertyChanged(nameof(CompareLabel)); OnPropertyChanged(nameof(ReportLabel));
        };
        Load();
    }

    public override void OnLibraryChanged()
    {
        if (App.Library.View(PickupId) is not null) Load();
    }

    void Load()
    {
        _view = App.Library.View(PickupId) ?? throw new InvalidOperationException("Pickup not found");
        _loading = true;
        var p = _view.Pickup;
        Name = p.Name; Maker = p.Maker; Model = p.Model; Serial = p.Serial; Guitar = p.Guitar; Notes = p.Notes;
        Tags = string.Join(", ", p.Tags);
        Subtitle = string.Join(" · ", new[] { _view.Field("pickupType"), _view.Field("position"), _view.Field("magnetType"),
            _view.Field("wireAWG"), p.Maker, p.Model }.Where(s => s.Length > 0));

        // The editor shows what the analyser (or inference) says without overrides, so the user can see what clearing gives.
        var device = new Dictionary<string, string>(_view.InGuitar?.DeviceConstruction ?? []);
        foreach (var (k, v) in _view.Bench?.DeviceConstruction ?? []) device[k] = v;
        var baseFields = Options.Resolve(App.Library.Options, device, new Dictionary<string, string>(), _view.Primary.Name);
        Fields.Clear();
        foreach (var f in baseFields.Where(f => !f.Hidden))
        {
            // An unlisted device value takes the library's one spelling of it (Library.UnifySpelling), as on the Mac.
            if (f.Unmapped && f.Source == ResolvedField.SourceKind.Device
                && _view.Fields.FirstOrDefault(x => x.Id == f.Id) is { Unmapped: true, Source: ResolvedField.SourceKind.Device } vf
                && string.Equals(vf.Value, f.Value, StringComparison.OrdinalIgnoreCase))
                f.Value = vf.Value;
            var list = App.Library.Options.Lists.FirstOrDefault(l => l.Id == f.Id);
            Fields.Add(new ConstructionFieldViewModel(f, list, p.Construction.GetValueOrDefault(f.Id) ?? "", UpdateDirty));
        }

        CaptureSections.Clear();
        if (_view.Bench is { } b) CaptureSections.Add(new CaptureSectionViewModel(b, _view.IsSample ? null : ShowRaw));
        if (_view.InGuitar is { } g) CaptureSections.Add(new CaptureSectionViewModel(g, _view.IsSample ? null : ShowRaw));
        History.Clear();
        foreach (var c in _view.Captures)
        {
            var id = c.Id;
            History.Add(new HistoryRow(c.FileName, c.Version > 1 ? $"v{c.Version}" : "", Fmt.Date(c.SortDate), c.Id, c.InGuitar,
                _view.Captures.Count > 1 && !_view.IsSample, new AsyncRelayCommand(async () => { if (ConfirmDiscardEdits()) await App.Split(id); })));
        }

        MergeBack.Clear();
        foreach (var link in _view.IsSample ? [] : Grouping.SameFile(PickupId, App.Library.Pickups, App.Library.Captures))
        {
            var other = link.PickupId;
            var files = string.Join(", ", link.FileNames.Select(f => f.Replace(".txt", "")));
            var versions = string.Join(", ", link.Versions.Select(v => $"v{v}"));
            MergeBack.Add(new MergeBackRow($"Other versions of {files} ({versions}) are in {App.Library.View(other)?.Name ?? other}",
                new AsyncRelayCommand(async () => { if (ConfirmDiscardEdits()) await App.Merge(PickupId, other); })));
        }

        Dna.Clear();
        foreach (var a in DnaAxes.All)
            Dna.Add(new DnaRow(a.Label(), HasDna ? Math.Round(_view.Dna[a]).ToString("0") : "—", a.Help(), HasDna ? Math.Clamp(_view.Dna[a] / 100, 0, 1) : 0));
        DnaRadar = [new RadarEntry(_view.Dna, ThemeColors.Gold, DnaEstimated)];
        UpdateSeries();
        _loading = false;
        IsDirty = false;
        foreach (var n in new[] { nameof(Title), nameof(Subtitle), nameof(HasInGuitar), nameof(CanShowUnloaded), nameof(YMin), nameof(YMax),
                     nameof(DnaRadar), nameof(BatchText), nameof(BackText), nameof(BackHelp), nameof(HasDna), nameof(DnaNote), nameof(DnaBadge), nameof(DnaBadgeHelp), nameof(DnaSummary), nameof(StatusButtonLabel), nameof(StatusButtonHelp), nameof(IsSample), nameof(IsEditable), nameof(CanResync), nameof(InCompare), nameof(InReport), nameof(CompareLabel), nameof(ReportLabel) })
            OnPropertyChanged(n);
    }

    void UpdateSeries() => Series = BodeSeries.ForView(_view, ThemeColors.Gold, includeUnloaded: ShowUnloaded && CanShowUnloaded);

    partial void OnShowUnloadedChanged(bool value)
    {
        App.Ui.ShowUnloaded = value;
        App.Ui.Save();
        if (!_loading) UpdateSeries();
    }

    partial void OnNameChanged(string value) => UpdateDirty();
    partial void OnMakerChanged(string value) => UpdateDirty();
    partial void OnModelChanged(string value) => UpdateDirty();
    partial void OnSerialChanged(string value) => UpdateDirty();
    partial void OnGuitarChanged(string value) => UpdateDirty();
    partial void OnNotesChanged(string value) => UpdateDirty();
    partial void OnTagsChanged(string value) => UpdateDirty();

    void UpdateDirty()
    {
        if (_loading) return;
        IsDirty = JsonFile.Serialize(Draft()) != JsonFile.Serialize(_view.Pickup);
    }

    /// The pickup with the editor's values. Only overrides change; device values stay in the captures.
    Pickup Draft()
    {
        var p = _view.Pickup.Copy();
        p.Name = Name.Trim().Length > 0 ? Name.Trim() : _view.Pickup.Name;
        p.Maker = Maker.Trim(); p.Model = Model.Trim(); p.Serial = Serial.Trim(); p.Guitar = Guitar.Trim();
        p.Notes = Notes;
        p.Tags = Tags.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct().ToList();
        foreach (var f in Fields)
        {
            var v = (f.Override ?? "").Trim();
            if (v.Length == 0) p.Construction.Remove(f.Id); // back to the analyser's value
            else p.Construction[f.Id] = v;
        }
        return p;
    }

    [RelayCommand]
    void Save()
    {
        if (!IsDirty || IsSample) return;
        App.SavePickups([Draft()]); // reloads, which calls OnLibraryChanged → Load
    }

    [RelayCommand]
    void Revert() => Load();

    [RelayCommand]
    void Back() => App.SelectedPickupId = null;

    BatchView? InBatch => App.Library.BatchOfPickup.TryGetValue(PickupId, out var b) ? App.Library.Batch(b) : null;
    /// "Batch STRAT_N, 14 Dec 2026", or null when the pickup wasn't measured in one.
    public string? BatchText => InBatch is { } b ? $"Batch {b.Title}, {Fmt.Day(b.Batch.StartedAt)}" : null;
    /// Back goes to the batch page when the pickup was opened from one.
    public string BackText => App.Section == AppSection.BatchMeasurement ? App.Library.Batch(App.SelectedBatchId)?.Title ?? "Batch Measurement" : "Library";
    public string BackHelp => App.Section == AppSection.BatchMeasurement ? Tips.BatchBack : Tips.PickupBack;

    /// Labels, with this pickup ticked.
    [RelayCommand]
    void MakeLabel() => App.OpenPickupLabel(PickupId);

    [RelayCommand]
    void OpenBatch() { if (InBatch is { } b) App.OpenBatch(b.Id); }

    [RelayCommand]
    void ToggleCompare() => App.ToggleCompare(PickupId);

    [RelayCommand]
    void ToggleReport() => App.ToggleReport(PickupId);

    [RelayCommand]
    void FindSimilar()
    {
        SimilarViewModel.Pending = PickupId;
        App.Section = AppSection.Similar;
    }

    public bool CanResync => !IsSample && App.DeviceConfigured && !App.Syncing && App.ResyncingPickup is null;
    public bool Resyncing => App.ResyncingPickup == PickupId;

    /// Re-sync from Analyser…: says what will be replaced, then downloads the file again (Mac: the history confirmationDialog).
    [RelayCommand]
    async Task Resync()
    {
        var files = string.Join(", ", _view.Captures.Select(c => c.FileName).Distinct().Order(StringComparer.Ordinal));
        var edited = Fields.Where(f => (_view.Pickup.Construction.GetValueOrDefault(f.Id) ?? "").Length > 0)
            .Select(f => $"• {f.Label}: {_view.Pickup.Construction[f.Id]} → {(string.IsNullOrEmpty(f.DeviceRaw) ? "Not set" : f.DeviceRaw)}")
            .ToList();
        var message = $"Downloads {files} from the analyser again and makes this pickup match it. This can't be undone here; "
            + "a backup is taken first (Settings > Backups).\n\n"
            + (edited.Count == 0 ? "You haven't edited any construction values on this pickup."
                : "These values you entered will be replaced by what the analyser recorded:\n" + string.Join("\n", edited))
            + "\n\nChanges on this page you haven't saved are lost too. If the analyser's copy differs from the library's, it's "
            + "added as the newest version. Earlier versions, raw files, and the name, maker, model, serial, guitar, notes "
            + "and tags are kept.";
        const string go = "Re-sync and Replace";
        if (App.Dialogs.Choose($"Replace {_view.Name}'s edited values with the analyser's?", message, [go]) != go) return;
        await App.Resync(PickupId);
    }

    /// Split and status changes reload the page, so unsaved edits would be lost: ask first, as leaving the page does.
    bool ConfirmDiscardEdits() =>
        !IsDirty || App.Dialogs.Confirm("Unsaved changes", $"Discard your unsaved changes to {_view.Name}?");

    /// Archive, hide or unhide this pickup, after saying what that means (Mac: the pickup page's confirmationDialog).
    /// Uses the same path as the Hidden & Archived page (AppViewModel.SetStatus).
    [RelayCommand]
    async Task ChangeStatus()
    {
        if (IsSample)
        {
            await App.SetStatus(_view.Pickup.IsVisible ? PickupStatus.Archived : PickupStatus.Active, [PickupId]);
            return;
        }
        if (!ConfirmDiscardEdits()) return;
        var s = _view.Pickup.EffectiveStatus;
        var title = _view.Pickup.IsVisible ? $"Archive or hide {_view.Name}?" : $"{_view.Name} is {s.ToString().ToLowerInvariant()}";
        const string message = "Archive retires a pickup for good, for example one you've re-tested under a new name. Hide puts it aside for now. "
            + "Either way it leaves the library, Compare, the explore tools and reports, its captures and raw files are kept, "
            + "and a later sync won't bring it back. You can undo it from Hidden & Archived.";
        const string archive = "Archive", hide = "Hide from library";
        var unhide = s == PickupStatus.Archived ? "Unarchive (back to library)" : "Unhide (back to library)";
        var choices = new List<string>();
        if (s != PickupStatus.Archived) choices.Add(archive);
        if (s != PickupStatus.Hidden) choices.Add(hide);
        if (s != PickupStatus.Active) choices.Add(unhide);
        var chosen = App.Dialogs.Choose(title, message, choices);
        PickupStatus? status = chosen switch
        {
            archive => PickupStatus.Archived,
            hide => PickupStatus.Hidden,
            _ when chosen == unhide => PickupStatus.Active,
            _ => null,
        };
        if (status is { } st) await App.SetStatus(st, [PickupId]);
    }

    void ShowRaw(Capture c)
    {
        var text = App.Service.ReadRaw(c);
        if (text is null) App.Dialogs.ShowError("Raw file not found", $"The raw capture file is missing: {c.RawPath}");
        else App.Dialogs.ShowText(c.FileName, text);
    }
}
