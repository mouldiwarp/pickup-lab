using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PickupLab.App.Services;
using PickupLab.App.Themes;
using PickupLab.Core;
using PickupLab.Reports;

namespace PickupLab.App.ViewModels;

public sealed record SheetChoice(LabelSheet Sheet)
{
    public string Label => Sheet.Name;
    public string PaperLabel => Sheet.Paper.Label();
}

/// A pickup in the list: ticked or not, and the serial number for its label.
public sealed class LabelRow(LabelsViewModel owner, PickupView v, QcVerdict? verdict) : ObservableObject
{
    readonly (string Label, string Glyph, string Color)? _verdict = verdict is { } q ? VerdictStyle.Of(q) : null;
    public string Id => v.Id;
    public string Name => v.Name;
    public string VerdictLabel => _verdict?.Label ?? "";
    public string VerdictGlyph => _verdict?.Glyph ?? "";
    public Brush VerdictColor => ThemeColors.Brush(_verdict?.Color ?? ThemeColors.Steel);
    public bool IsSelected { get => owner.IsSelected(v.Id); set => owner.Select(v.Id, value); }
    public string Serial { get => owner.SerialOf(v); set => owner.SetSerial(v, value); }
    public void Refresh() => OnPropertyChanged(string.Empty);
}

/// Labels: box labels and certificates (LabelsView.swift). Works like a mail merge: pick a batch (or search), tick the
/// pickups, choose the sheet. The sheet and printer adjustment are saved on this PC; the rest lasts until the app closes.
public sealed partial class LabelsViewModel : PageViewModel
{
    /// Drawing hundreds of certificates would take long, so the preview stops after a few.
    const int PreviewPageCount = 3;

    readonly HashSet<string> _selected = [];
    /// Serial numbers typed here and not exported yet.
    readonly Dictionary<string, string> _serials = [];
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    int _generation;
    bool _loading;

    [ObservableProperty] private bool _certificates;
    [ObservableProperty] private IReadOnlyList<ChoiceItem> _batches = [];
    /// "" = all pickups.
    [ObservableProperty] private string? _batchId = "";
    [ObservableProperty] private bool _passedOnly;
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _defaultModel = "";
    [ObservableProperty] private bool _construction;
    [ObservableProperty] private double _first = 1;
    [ObservableProperty] private int _copies = 1;
    [ObservableProperty] private bool _outlines;
    [ObservableProperty] private bool _showOffsets;
    [ObservableProperty] private IReadOnlyList<LabelRow> _rows = [];
    [ObservableProperty] private bool _exporting;
    [ObservableProperty] private bool _previewBusy;
    [ObservableProperty] private string? _previewError;
    [ObservableProperty] private string? _moreText;
    public ObservableCollection<ImageSource> PreviewPages { get; } = [];

    public ICollectionView Sheets { get; }
    public IReadOnlyList<int> CopyChoices { get; } = Enumerable.Range(1, LabelLayout.MaxCopies).ToList();

    public LabelsViewModel(AppViewModel app) : base(app, AppSection.Labels)
    {
        Sheets = new ListCollectionView(LabelSheet.All.OrderBy(s => s.Paper).Select(s => new SheetChoice(s)).ToList());
        Sheets.GroupDescriptions.Add(new PropertyGroupDescription(nameof(SheetChoice.PaperLabel)));
        _timer.Tick += (_, _) => { _timer.Stop(); _ = Render(); };
        _showOffsets = OffsetX != 0 || OffsetY != 0;
        BuildLibrary();
    }

    public override void OnShown() { Notify(); Schedule(); }
    public override void OnLibraryChanged() => BuildLibrary();

    void BuildLibrary()
    {
        _loading = true;
        var batches = App.Library.Batches.Select(b => new ChoiceItem(b.Id, $"Batch {b.Title}, {Fmt.Day(b.Batch.StartedAt)}")).ToList();
        batches.Insert(0, new ChoiceItem("", "All pickups"));
        var chosen = batches.Any(b => b.Value == BatchId) ? BatchId : "";
        Batches = batches;
        BatchId = chosen;
        OnPropertyChanged(nameof(BatchId)); // the list lost its selection with its items
        _loading = false;
        BuildRows();
    }

    public void ChooseBatch(string id)
    {
        _loading = true;
        (BatchId, PassedOnly, Search) = (id, true, "");
        _loading = false;
        _selected.Clear();
        BuildRows();
        SelectShown();
    }

    public void ChoosePickup(string id)
    {
        _loading = true;
        (BatchId, PassedOnly, Search) = ("", false, "");
        _loading = false;
        _selected.Clear();
        _selected.Add(id);
        BuildRows();
    }

    // MARK: pickups

    public bool InBatch => !string.IsNullOrEmpty(BatchId);
    public bool NoRows => Rows.Count == 0;

    IEnumerable<PickupView> OwnPickups =>
        App.Library.Views.Where(v => !v.IsSample).Order(Comparer<PickupView>.Create((a, b) => SortValue.NaturalCompare(a.Name, b.Name)));

    /// The user's own pickups. A batch's come in serial order, by their latest measurement.
    void BuildRows()
    {
        if (_loading) return;
        IEnumerable<(PickupView View, QcVerdict? Verdict)> all = App.Library.Batch(BatchId) is { } b
            ? b.Units.Where(u => !PassedOnly || u.Verdict == QcVerdict.Pass)
                .Select(u => (View: App.Library.View(u.Last?.PickupId ?? "")!, u.Verdict)).Where(x => x.View is not null)
            : OwnPickups.Select(v => (v, (QcVerdict?)null));
        var q = Search.Trim();
        if (q.Length > 0)
        {
            var found = PickupLab.Core.Query.Compile(q).Pred;
            all = all.Where(x => found(x.View) || SerialOf(x.View).Contains(q, StringComparison.CurrentCultureIgnoreCase));
        }
        Rows = all.Select(x => new LabelRow(this, x.View, x.Verdict)).ToList();
        Changed();
    }

    internal bool IsSelected(string id) => _selected.Contains(id);
    internal void Select(string id, bool on) { if (on ? _selected.Add(id) : _selected.Remove(id)) Changed(); }
    internal string SerialOf(PickupView v) => _serials.GetValueOrDefault(v.Id) ?? PickupLabel.SuggestedSerial(v, App.Library);
    internal void SetSerial(PickupView v, string s) { _serials[v.Id] = s; Changed(); }

    [RelayCommand]
    void SelectShown()
    {
        foreach (var r in Rows) _selected.Add(r.Id);
        foreach (var r in Rows) r.Refresh();
        Changed();
    }

    [RelayCommand]
    void Clear()
    {
        _selected.Clear();
        foreach (var r in Rows) r.Refresh();
        Changed();
    }

    /// Every ticked pickup, also those the list isn't showing: the ones shown first, in the list's order.
    List<PickupLabel> Labels()
    {
        var company = App.Config.CompanyName;
        return Rows.Select(r => App.Library.View(r.Id)).OfType<PickupView>().Concat(OwnPickups).Where(v => _selected.Contains(v.Id)).DistinctBy(v => v.Id).Select(v =>
        {
            var s = SerialOf(v).Trim();
            return new PickupLabel(v, s.Length == 0 ? v.Name : s, v.Pickup.Model.Length == 0 ? DefaultModel.Trim() : v.Pickup.Model,
                company.Length == 0 ? v.Pickup.Maker : company);
        }).ToList();
    }

    // MARK: options

    LabelSheet Sheet => App.Ui.LabelsSheet.Length == 0 ? LabelSheet.Standard(App.Config.Paper) : LabelSheet.Find(App.Ui.LabelsSheet);
    public SheetChoice? SelectedSheet
    {
        get => new(Sheet);
        set
        {
            if (value is null || value.Sheet.Id == Sheet.Id) return;
            App.Ui.LabelsSheet = value.Sheet.Id;
            App.Ui.Save();
            First = Math.Min(First, Sheet.PerPage);
            Changed();
        }
    }
    public double PerPage => Sheet.PerPage;
    public string PerPageText => "of " + Sheet.PerPage;
    public double MaxOffset => LabelLayout.MaxOffset;
    public double MinOffset => -LabelLayout.MaxOffset;
    public double OffsetX { get => App.Ui.LabelsOffsetX; set { if (value == OffsetX) return; App.Ui.LabelsOffsetX = value; App.Ui.Save(); Changed(); } }
    public double OffsetY { get => App.Ui.LabelsOffsetY; set { if (value == OffsetY) return; App.Ui.LabelsOffsetY = value; App.Ui.Save(); Changed(); } }
    LabelLayout Layout => new(Sheet, (int)Math.Round(First), Copies, OffsetX, OffsetY, Outlines);
    public bool IsLabels { get => !Certificates; set { if (value) Certificates = false; } }

    partial void OnCertificatesChanged(bool value) { OnPropertyChanged(nameof(IsLabels)); Changed(); }
    partial void OnBatchIdChanged(string? value) { OnPropertyChanged(nameof(InBatch)); BuildRows(); }
    partial void OnPassedOnlyChanged(bool value) => BuildRows();
    partial void OnSearchChanged(string value) => BuildRows();
    partial void OnDefaultModelChanged(string value) => Changed();
    partial void OnConstructionChanged(bool value) => Changed();
    partial void OnFirstChanged(double value) => Changed();
    partial void OnCopiesChanged(int value) => Changed();
    partial void OnOutlinesChanged(bool value) => Changed();
    partial void OnExportingChanged(bool value) => Notify();

    // MARK: export

    public bool HasLabels { get; private set; }
    public bool CanExport => HasLabels && !Exporting;
    public string CountText { get; private set; } = "";
    public string? RepeatedText { get; private set; }
    public string ExportLabel => Certificates ? "Export certificates" : "Export labels";
    public bool NoBrand => App.Config.CompanyName.Length == 0 && App.Config.LogoPath.Length == 0;

    void Changed()
    {
        if (_loading) return;
        Notify();
        Schedule();
    }

    void Notify()
    {
        var labels = Labels();
        var pages = Certificates ? labels.Count : Layout.PageCount(labels.Count);
        HasLabels = labels.Count > 0;
        CountText = !HasLabels ? "No pickups ticked"
            : $"{labels.Count} pickup{(labels.Count == 1 ? "" : "s")}, {pages} {(Certificates ? "page" : "sheet")}{(pages == 1 ? "" : "s")}";
        var twice = labels.GroupBy(l => l.Serial, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.First().Serial).Order(StringComparer.Ordinal).ToList();
        RepeatedText = twice.Count == 0 ? null : $"More than one pickup has the serial {string.Join(", ", twice.Take(3))}{(twice.Count > 3 ? "…" : "")}.";
        foreach (var n in new[] { nameof(HasLabels), nameof(CanExport), nameof(CountText), nameof(RepeatedText), nameof(ExportLabel), nameof(NoBrand), nameof(NoRows),
                     nameof(SelectedSheet), nameof(PerPage), nameof(PerPageText), nameof(OffsetX), nameof(OffsetY) }) OnPropertyChanged(n);
    }

    [RelayCommand] void OpenReportSettings() => App.OpenSettingsCommand.Execute("Reports");

    Func<IReadOnlyList<PickupLabel>, PrintedDocument> Printer()
    {
        var (config, layout, certificates, construction) = (App.Config, Layout, Certificates, Construction);
        var range = ResponseScale.Range(App.Ui.PickupDbRange, App.Library);
        return labels => certificates
            ? new CertificateDocument(labels, config, ReportExporter.LoadLogo(config), range, construction)
            : new LabelSheetDocument(labels, layout, ReportExporter.LoadLogo(config), config.CompanyName);
    }

    [RelayCommand]
    async Task Export()
    {
        var labels = Labels();
        if (Exporting || labels.Count == 0) return;
        var (printer, store) = (Printer(), App.Service.Store);
        var name = $"{(Certificates ? "certificates" : "labels")}_{Iso.FileStamp(DateTime.Now)}";
        // The serials first, in one go (with a backup): a printed label must match the library.
        var changed = labels.Where(l => l.View.Pickup.Serial != l.Serial).Select(l => { var p = l.View.Pickup.Copy(); p.Serial = l.Serial; return p; }).ToList();
        if (!App.SavePickups(changed)) return;
        foreach (var l in labels) _serials.Remove(l.Id);
        Exporting = true;
        try { App.ShowReport(await Task.Run(() => ReportExporter.Write(store, printer(labels), name))); }
        catch (Exception e) { App.ShowToast("PDF export failed: " + e.Message); }
        finally { Exporting = false; }
    }

    // MARK: preview

    void Schedule()
    {
        if (App.CurrentPage != this) return;
        _timer.Stop();
        _timer.Start();
    }

    async Task Render()
    {
        var generation = ++_generation;
        var labels = Labels();
        if (labels.Count == 0) { PreviewPages.Clear(); (MoreText, PreviewError, PreviewBusy) = (null, null, false); return; }
        var printer = Printer();
        PreviewBusy = true;
        try
        {
            var (images, more) = await Task.Run(() =>
            {
                var doc = printer(labels);
                return (doc.GenerateImages(96, PreviewPageCount).Select(ReportsViewModel.ToImage).ToList(), doc.PageCount - PreviewPageCount);
            });
            if (generation != _generation) return;
            PreviewPages.Clear();
            foreach (var i in images) PreviewPages.Add(i);
            MoreText = more <= 0 ? null : $"And {more} more {(Certificates ? "certificate" : "sheet")}{(more == 1 ? "" : "s")}.";
            PreviewError = null;
        }
        catch (Exception e) { if (generation == _generation) PreviewError = "Couldn't draw the preview: " + e.Message; }
        finally { if (generation == _generation) PreviewBusy = false; }
    }
}
