using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PickupLab.App.Services;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

/// A Bulk Edit field: a column id without its "f." prefix, its label, and whether it's a dropdown.
public sealed record BulkField(string Id, string Label, bool IsList);

/// One construction cell (an override in Pickup.construction). Empty = use the analyser's value, shown dimmed.
public sealed class BulkCell(BulkRowViewModel row, BulkField def) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    ResolvedField? Resolved => row.View.Fields.FirstOrDefault(f => f.Id == def.Id);
    string DeviceRaw => Resolved?.DeviceRaw ?? "";

    /// The user's override ("" = none). Setting it edits the draft, never the device value.
    public string Value
    {
        get => row.Current.Construction.GetValueOrDefault(def.Id) ?? "";
        set
        {
            // Blank clears the override (back to the analyser's value). Not trimmed: this runs as you type.
            var v = string.IsNullOrWhiteSpace(value) ? "" : value;
            if (v == Value) return;
            row.Edit(p => { if (v.Length == 0) p.Construction.Remove(def.Id); else p.Construction[def.Id] = v; });
        }
    }

    /// What the analyser value or Pickup Lab's estimate would be, shown when there is no override.
    public string Hint => Resolved?.Source switch
    {
        ResolvedField.SourceKind.Inferred => $"Inferred: {Resolved.Value}",
        ResolvedField.SourceKind.Device => row.Page.OptionLabel(def.Id, Resolved.Value),
        ResolvedField.SourceKind.User => DeviceRaw.Length == 0 ? "" : $"Analyser: {DeviceRaw}",
        _ => "",
    };

    public bool HasOverride => Value.Length > 0;
    public string Display => HasOverride ? (def.IsList ? row.Page.OptionLabel(def.Id, Value) : Value) : (def.IsList && Hint.Length == 0 ? "—" : Hint);
    public double DisplayOpacity => HasOverride ? 1 : 0.55;

    public string? ToolTip => DeviceRaw.Length == 0 ? null : def.IsList
        ? $"The analyser recorded \"{DeviceRaw}\". Pick a value to override it, or the first item to use it."
        : $"The analyser recorded \"{DeviceRaw}\". Type to override it; clear to use it again.";

    /// Dropdown items: first "use the analyser value" (titled with the hint), then the list's items.
    /// Built only when a cell is edited.
    public IReadOnlyList<ChoiceItem> Choices
    {
        get
        {
            var current = Value;
            var items = new List<ChoiceItem> { new("", Hint.Length == 0 ? "—" : Hint) };
            if (row.Page.List(def.Id) is { } list)
                items.AddRange(list.Items.Where(i => !i.IsArchived || i.Value == current).Select(i => new ChoiceItem(i.Value, i.Label)));
            if (current.Length > 0 && !items.Any(i => i.Value == current)) items.Add(new(current, current));
            return items;
        }
    }

    public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}

/// One pickup in Bulk Edit. Text properties read and write the draft (Mac: model.bulkDrafts).
public sealed class BulkRowViewModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    readonly Dictionary<string, BulkCell> _cells = [];

    public BulkRowViewModel(PickupView view, BulkEditViewModel page)
    {
        View = view;
        Page = page;
        // Measured values come from the bench capture when there is one, as on the Mac.
        var m = (view.Bench ?? view.Primary).Metrics;
        Resistance = Metric.Def(MetricKey.Resistance20C).Format(m.Resistance20C ?? m.Resistance);
        Inductance = Metric.Def(MetricKey.InductanceH).Format(m.InductanceH);
        LoadedPeak = Metric.Def(MetricKey.LoadedResonantHz).Format(m.LoadedResonantHz);
        Captured = Fmt.Day(view.Primary.SortDate);
    }

    public PickupView View { get; }
    public BulkEditViewModel Page { get; }
    public string Id => View.Id;
    public Pickup Current => Page.Pending(View);

    public string Name { get => Current.Name; set => Edit(p => p.Name = value ?? ""); }
    public string Maker { get => Current.Maker; set => Edit(p => p.Maker = value ?? ""); }
    public string Model { get => Current.Model; set => Edit(p => p.Model = value ?? ""); }
    public string Serial { get => Current.Serial; set => Edit(p => p.Serial = value ?? ""); }
    public string Guitar { get => Current.Guitar; set => Edit(p => p.Guitar = value ?? ""); }
    public PickupStatus Status
    {
        get => Current.EffectiveStatus;
        set { if (value != Status) Edit(p => p.Status = value == PickupStatus.Active ? null : value); }
    }

    public string Resistance { get; }
    public string Inductance { get; }
    public string LoadedPeak { get; }
    public string Captured { get; }

    public bool IsChanged => Page.IsChanged(Id);

    /// Construction cell by field id (bound as [fieldId]).
    public BulkCell this[string fieldId]
    {
        get
        {
            if (!_cells.TryGetValue(fieldId, out var c))
            {
                var f = Page.ConstructionFields.FirstOrDefault(x => x.Id == fieldId) ?? new BulkField(fieldId, fieldId, false);
                _cells[fieldId] = c = new BulkCell(this, f);
            }
            return c;
        }
    }

    public void Edit(Action<Pickup> change)
    {
        Page.Edit(View, change);
        Refresh();
    }

    public void Refresh()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        foreach (var c in _cells.Values) c.Refresh();
    }
}

/// Spreadsheet-style editing of pickup details, with "Set on selected" for bulk changes (Mac: BulkEditView).
/// Measured values are read-only. Construction edits are overrides; clearing one goes back to the analyser's value.
public sealed partial class BulkEditViewModel : PageViewModel
{
    public static readonly IReadOnlyList<PickupStatus> StatusItems = [PickupStatus.Active, PickupStatus.Hidden, PickupStatus.Archived];

    /// The fixed columns the user can hide, as (column id, label). Name always stays.
    public static readonly IReadOnlyList<BulkField> DetailColumns =
    [
        new("status", "Status", true), new("m.resistance20C", "DC R 20 °C", false), new("m.inductanceH", "Inductance", false),
        new("m.loadedResonantHz", "Loaded peak", false), new("captured", "Captured", false),
        new("maker", "Maker", false), new("model", "Model", false), new("serial", "Serial", false), new("guitar", "Installed in", false),
    ];

    /// Unsaved edits by pickup id. Kept while you switch sections, like the Mac's model.bulkDrafts.
    readonly Dictionary<string, Pickup> _drafts = [];

    [ObservableProperty] private bool _includeHidden;
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private IReadOnlyList<BulkRowViewModel> _rows = [];
    [ObservableProperty] private IReadOnlyList<BulkField> _constructionFields = [];
    [ObservableProperty] private IReadOnlyList<BulkField> _applyFields = [];
    [ObservableProperty] private BulkField? _applyField;
    [ObservableProperty] private string _applyValue = "";
    [ObservableProperty] private IReadOnlyList<ChoiceItem> _applyChoices = [];
    [ObservableProperty] private string? _lastApply;
    [ObservableProperty] private int _changedCount;
    [ObservableProperty] private int _selectedCount;

    /// The grid's selection (ids), kept in step by the view.
    public HashSet<string> SelectedIds { get; } = [];

    /// Sort column id and direction, kept here so they survive switching sections (Mac: model.bulkSort).
    public string? SortKey { get; set; }
    public bool SortAscending { get; set; } = true;

    public bool ApplyIsChoice => ApplyField?.IsList == true;
    public bool ApplyIsText => !ApplyIsChoice;
    public bool HasSelection => SelectedCount > 0;
    public string SetOnText => $"Set on {SelectedCount} selected:";
    public string CountText => $"{Rows.Count} pickups";
    public string ChangedText => ChangedCount == 0 ? "" : $"{ChangedCount} pickup{(ChangedCount == 1 ? "" : "s")} changed";
    public bool HasDrafts => _drafts.Count > 0;

    bool _stale = true;
    bool _batch;
    Dictionary<string, OptionList> _lists = [];
    /// Saved pickups by id, to tell real changes from drafts that were edited back.
    Dictionary<string, Pickup> _originals = [];

    public BulkEditViewModel(AppViewModel app) : base(app, AppSection.BulkEdit) { }

    partial void OnIncludeHiddenChanged(bool value) => BuildRows();
    partial void OnSearchChanged(string value) => BuildRows();
    partial void OnRowsChanged(IReadOnlyList<BulkRowViewModel> value) => OnPropertyChanged(nameof(CountText));
    partial void OnSelectedCountChanged(int value)
    {
        OnPropertyChanged(nameof(SetOnText));
        OnPropertyChanged(nameof(HasSelection));
        ApplyCommand.NotifyCanExecuteChanged();
    }
    partial void OnChangedCountChanged(int value)
    {
        OnPropertyChanged(nameof(ChangedText));
        SaveCommand.NotifyCanExecuteChanged();
    }

    partial void OnApplyFieldChanged(BulkField? value)
    {
        OnPropertyChanged(nameof(ApplyIsChoice));
        OnPropertyChanged(nameof(ApplyIsText));
        if (value is null) { ApplyChoices = []; ApplyValue = ""; return; }
        if (value.Id == "status")
        {
            ApplyChoices = StatusItems.Select(s => new ChoiceItem(s.ToString().ToLowerInvariant(), s.ToString())).ToList();
            ApplyValue = "active";
        }
        else if (List(value.Id) is { } list)
        {
            ApplyChoices = [new("", "Clear (use analyser value)"), .. list.Items.Where(i => !i.IsArchived).Select(i => new ChoiceItem(i.Value, i.Label))];
            ApplyValue = "";
        }
        else
        {
            ApplyChoices = [];
            ApplyValue = "";
        }
    }

    public override void OnShown() { if (_stale) Build(); }

    public override void OnLibraryChanged()
    {
        _stale = true;
        if (ReferenceEquals(App.CurrentPage, this)) Build();
    }

    void Build()
    {
        _stale = false;
        var options = App.Library.Options;
        _lists = options.Lists.GroupBy(l => l.Id).ToDictionary(g => g.Key, g => g.First());
        var fields = options.Lists.Where(l => !Options.HiddenFieldIds.Contains(l.Id)).Select(l => new BulkField(l.Id, l.Label, true))
            .Concat(Options.FreeFields.Select(f => new BulkField(f.Id, f.Label, false))).ToList();
        if (!fields.SequenceEqual(ConstructionFields)) ConstructionFields = fields;
        var apply = new List<BulkField>
        {
            new("maker", "Maker", false), new("model", "Model", false), new("guitar", "Installed in", false), new("status", "Status", true),
        };
        apply.AddRange(fields);
        var keep = ApplyField?.Id;
        if (!apply.SequenceEqual(ApplyFields))
        {
            ApplyFields = apply;
            ApplyField = apply.FirstOrDefault(f => f.Id == keep) ?? apply[0];
        }
        _originals = App.Library.AllViews.GroupBy(v => v.Id).ToDictionary(g => g.Key, g => g.First().Pickup);
        // Drop drafts for pickups that no longer exist.
        foreach (var id in _drafts.Keys.Where(id => !_originals.ContainsKey(id)).ToList()) _drafts.Remove(id);
        BuildRows();
        UpdateChanged();
    }

    void BuildRows()
    {
        var lib = App.Library;
        var q = Search.Trim();
        // Built-in samples are read-only, so they are never offered for editing.
        var source = (IncludeHidden ? lib.AllViews : lib.Views).Where(v => !v.IsSample);
        Rows = source
            .Where(v => q.Length == 0 || new[] { v.Name, v.Pickup.Maker, v.Pickup.Model, v.Pickup.Serial, v.Pickup.Guitar }
                .Any(s => s.Contains(q, StringComparison.CurrentCultureIgnoreCase)))
            .OrderBy(v => v.Name, Comparer<string>.Create(SortValue.NaturalCompare))
            .Select(v => new BulkRowViewModel(v, this)).ToList();
    }

    // MARK: Lists

    public OptionList? List(string id) => _lists.GetValueOrDefault(id);

    public string OptionLabel(string listId, string value) =>
        List(listId)?.Items.FirstOrDefault(i => i.Value == value)?.Label ?? value;

    // MARK: Drafts

    public Pickup Pending(PickupView v) => _drafts.GetValueOrDefault(v.Id) ?? v.Pickup;

    public void Edit(PickupView v, Action<Pickup> change)
    {
        if (!_drafts.TryGetValue(v.Id, out var p)) _drafts[v.Id] = p = v.Pickup.Copy();
        change(p);
        if (!_batch) UpdateChanged();
    }

    public bool IsChanged(string id) =>
        _drafts.TryGetValue(id, out var d) && _originals.TryGetValue(id, out var o) && !SameDetails(d, o);

    /// The fields Bulk Edit can change.
    static bool SameDetails(Pickup a, Pickup b) =>
        a.Name == b.Name && a.Maker == b.Maker && a.Model == b.Model && a.Serial == b.Serial && a.Guitar == b.Guitar
        && a.EffectiveStatus == b.EffectiveStatus
        && a.Construction.Count == b.Construction.Count
        && a.Construction.All(kv => b.Construction.TryGetValue(kv.Key, out var o) && o == kv.Value);

    List<Pickup> ChangedPickups() =>
        _drafts.Where(kv => IsChanged(kv.Key)).OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Value).ToList();

    void UpdateChanged()
    {
        ChangedCount = _drafts.Keys.Count(IsChanged);
        OnPropertyChanged(nameof(HasDrafts));
        DiscardCommand.NotifyCanExecuteChanged();
        // The updates prompt waits while there are unsaved edits (Mac: busyEditing).
        App.BusyEditing = _drafts.Count > 0;
    }

    // MARK: Set on selected

    bool CanApply() => SelectedCount > 0;

    /// Hide, archive or restore the given pickups straight away (not a draft: nothing to save).
    public async Task Move(IReadOnlyCollection<string> ids, PickupStatus status)
    {
        if (ids.Count == 0) return;
        // A pending edit would otherwise put the old status back when it's saved.
        foreach (var id in ids)
            if (_drafts.TryGetValue(id, out var d)) d.Status = status == PickupStatus.Active ? null : status;
        if (!IncludeHidden && status != PickupStatus.Active) { SelectedIds.ExceptWith(ids); SelectedCount = SelectedIds.Count; }
        await App.SetStatus(status, ids);
    }


    [RelayCommand(CanExecute = nameof(CanApply))]
    void Apply()
    {
        if (ApplyField is not { } field) return;
        var value = (ApplyValue ?? "").Trim();
        var isConstruction = ConstructionFields.Any(f => f.Id == field.Id);
        var set = 0;
        _batch = true;
        try
        {
            foreach (var row in Rows.Where(r => SelectedIds.Contains(r.Id)))
            {
                Action<Pickup>? change = isConstruction
                    ? p => { if (value.Length == 0) p.Construction.Remove(field.Id); else p.Construction[field.Id] = value; }
                    : field.Id switch
                    {
                        "maker" => p => p.Maker = value,
                        "model" => p => p.Model = value,
                        "guitar" => p => p.Guitar = value,
                        "status" => p =>
                        {
                            var s = Enum.TryParse<PickupStatus>(value, true, out var st) ? st : PickupStatus.Active;
                            p.Status = s == PickupStatus.Active ? null : s;
                        },
                        _ => null,
                    };
                if (change is null) continue;
                row.Edit(change);
                set++;
            }
        }
        finally { _batch = false; }
        UpdateChanged();
        LastApply = $"{field.Label}: changed {set}. Not saved yet.";
    }

    // MARK: Save / discard

    bool CanSave() => ChangedCount > 0;

    [RelayCommand(CanExecute = nameof(CanSave))]
    void Save()
    {
        var edits = ChangedPickups();
        if (edits.Count == 0) return;
        if (App.SavePickups(edits))
        {
            _drafts.Clear();
            LastApply = null;
            UpdateChanged();
            // SavePickups reloads the library, which rebuilds the rows (re-sorted) when this page is showing.
            if (_stale) Build();
        }
    }

    bool CanDiscard() => _drafts.Count > 0;

    [RelayCommand(CanExecute = nameof(CanDiscard))]
    void Discard()
    {
        _drafts.Clear();
        LastApply = null;
        UpdateChanged();
        foreach (var r in Rows) r.Refresh();
    }
}
