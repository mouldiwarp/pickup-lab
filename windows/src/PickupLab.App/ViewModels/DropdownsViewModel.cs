using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

/// One list in the left column, with its count of values that aren't archived.
public sealed partial class OptionListRow(string id, string label, int count) : ObservableObject
{
    public string Id { get; } = id;
    public string Label { get; } = label;
    [ObservableProperty] private int _count = count;
}

/// One value of the selected list. Edits go straight into the editor's draft.
public sealed partial class OptionItemRow : ObservableObject
{
    readonly DropdownsViewModel _owner;
    readonly bool _ready;

    [ObservableProperty] private string _label;
    [ObservableProperty] private string _aliasesText;
    [ObservableProperty] private bool _archived;

    public OptionItemRow(DropdownsViewModel owner, OptionItem item)
    {
        _owner = owner;
        Value = item.Value;
        Label = item.Label;
        AliasesText = OptionsEditing.FormatAliases(item.Aliases);
        Archived = item.IsArchived;
        _ready = true;
    }

    /// The stored value. It never changes: renaming edits the label, so pickups using the value keep it.
    public string Value { get; }
    public double RowOpacity => Archived ? 0.5 : 1;

    partial void OnLabelChanged(string value)
    {
        if (_ready) _owner.EditItem(this, i => i.Label = value);
    }

    partial void OnAliasesTextChanged(string value)
    {
        if (_ready) _owner.EditItem(this, i => i.Aliases = OptionsEditing.ParseAliases(value));
    }

    partial void OnArchivedChanged(bool value)
    {
        OnPropertyChanged(nameof(RowOpacity));
        if (_ready) _owner.EditItem(this, i => OptionsEditing.SetArchived(i, value));
    }
}

/// Settings → Dropdowns (OptionsEditor in SettingsView.swift). Like the Mac it keeps its own draft of the lists, saved with
/// "Save lists" or thrown away with "Discard"; the Settings window's Apply / Revert don't touch it.
public sealed partial class DropdownsViewModel : ObservableObject
{
    readonly AppViewModel _app;
    readonly Action<string?> _status;
    OptionsConfig? _draft;

    public DropdownsViewModel(AppViewModel app, Action<string?> status)
    {
        _app = app;
        _status = status;
        RebuildLists();
        SelectedList = Lists.FirstOrDefault();
        // Weak, so an open-then-closed Settings window isn't kept alive by the app.
        PropertyChangedEventManager.AddHandler(app, OnAppLibraryChanged, nameof(AppViewModel.Library));
    }

    public ObservableCollection<OptionListRow> Lists { get; } = [];
    public ObservableCollection<OptionItemRow> Items { get; } = [];
    /// Device readings for this list's field that no value matches.
    public ObservableCollection<string> Unmapped { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasList), nameof(ListLabel), nameof(DeviceFieldText))]
    private OptionListRow? _selectedList;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    private string _newValue = "";

    public bool HasList => SelectedList is not null;
    public string ListLabel => SelectedList?.Label ?? "";
    public string? DeviceFieldText => CurrentList?.DeviceKey is { } k ? $"device field: {k}" : null;
    public bool HasUnmapped => Unmapped.Count > 0;
    public bool HasDraft => _draft is not null;

    public string EmptyTitle => "Choose a list";
    public string EmptyMessage => "Values are matched case-insensitively against device readings and their aliases, so 'ALNICO 2' and 'Alnico II' both map to one value.";
    public string FooterHelp => "Drag rows to reorder. Values are never deleted, only archived.";

    OptionsConfig Current => _draft ?? _app.Library.Options;
    OptionList? CurrentList => SelectedList is { } s ? Current.Lists.FirstOrDefault(l => l.Id == s.Id) : null;

    partial void OnSelectedListChanged(OptionListRow? oldValue, OptionListRow? newValue)
    {
        if (_rebuilding) return;
        if (oldValue?.Id != newValue?.Id) NewValue = "";
        RebuildItems();
    }

    bool _rebuilding;

    void RebuildLists()
    {
        var keep = SelectedList?.Id;
        _rebuilding = true;
        try
        {
            Lists.Clear();
            foreach (var l in OptionsEditing.VisibleLists(Current)) Lists.Add(new OptionListRow(l.Id, l.Label, OptionsEditing.ActiveCount(l)));
            SelectedList = Lists.FirstOrDefault(l => l.Id == keep) ?? (keep is null ? null : Lists.FirstOrDefault());
        }
        finally { _rebuilding = false; }
        if (SelectedList?.Id != keep) NewValue = "";
    }

    void RebuildItems()
    {
        Items.Clear();
        if (CurrentList is { } list)
            foreach (var i in list.Items) Items.Add(new OptionItemRow(this, i));
        RefreshUnmapped();
    }

    void RefreshUnmapped()
    {
        Unmapped.Clear();
        if (CurrentList is { } list)
            foreach (var u in OptionsEditing.UnmappedDeviceValues(list, _app.Library.OwnCaptures.ToList())) Unmapped.Add(u);
        OnPropertyChanged(nameof(HasUnmapped));
    }

    void OnAppLibraryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_draft is null)
        {
            RebuildLists();
            RebuildItems();
        }
        else RefreshUnmapped();
    }

    /// Applies a change to the selected list in the draft, making the draft first if there isn't one.
    void Edit(Action<OptionList> change)
    {
        if (SelectedList is not { } sel) return;
        if (_draft is null)
        {
            _draft = OptionsEditing.Copy(_app.Library.Options);
            DraftChanged();
        }
        if (_draft.Lists.FirstOrDefault(l => l.Id == sel.Id) is not { } list) return;
        change(list);
        sel.Count = OptionsEditing.ActiveCount(list);
        RefreshUnmapped();
    }

    internal void EditItem(OptionItemRow row, Action<OptionItem> change)
    {
        var i = Items.IndexOf(row);
        if (i >= 0) Edit(l => { if (i < l.Items.Count) change(l.Items[i]); });
    }

    void DraftChanged()
    {
        OnPropertyChanged(nameof(HasDraft));
        SaveCommand.NotifyCanExecuteChanged();
        DiscardCommand.NotifyCanExecuteChanged();
    }

    bool CanAdd() => NewValue.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanAdd))]
    void Add()
    {
        var v = NewValue;
        var added = false;
        Edit(l => added = OptionsEditing.AddValue(l, v));
        if (added && CurrentList is { } list) Items.Add(new OptionItemRow(this, list.Items[^1]));
        NewValue = "";
    }

    [RelayCommand]
    void AddDeviceValue(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return;
        OptionItem? item = null;
        Edit(l => item = OptionsEditing.AddDeviceValue(l, raw));
        if (item is not null) Items.Add(new OptionItemRow(this, item));
    }

    /// Drag and drop, and Alt+Up / Alt+Down.
    public void Move(OptionItemRow row, int to)
    {
        var from = Items.IndexOf(row);
        if (from < 0 || to < 0 || to >= Items.Count || from == to) return;
        Edit(l => OptionsEditing.Move(l, from, to));
        Items.Move(from, to);
    }

    bool CanSaveOrDiscard() => _draft is not null;

    [RelayCommand(CanExecute = nameof(CanSaveOrDiscard))]
    void Discard()
    {
        _draft = null;
        DraftChanged();
        RebuildLists();
        RebuildItems();
        _status(null);
    }

    [RelayCommand(CanExecute = nameof(CanSaveOrDiscard))]
    void Save()
    {
        if (_draft is not { } d) return;
        try
        {
            _app.Service.Store.SaveOptions(d);
        }
        catch (Exception e)
        {
            _status(e.Message);
            return;
        }
        _draft = null;
        DraftChanged();
        _app.Reload(); // rebuilds the lists through OnLibraryChanged
        _status("Saved.");
    }
}
