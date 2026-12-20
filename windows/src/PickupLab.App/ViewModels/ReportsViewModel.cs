using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PickupLab.App.Services;
using PickupLab.Core;
using PickupLab.Reports;

namespace PickupLab.App.ViewModels;

/// A pickup chosen for the report (coloured dot, name, remove button).
public sealed class ReportPickupRow(PickupView v, int index)
{
    public string Id { get; } = v.Id;
    public string Name { get; } = v.Name;
    public bool HasInGuitar { get; } = v.HasInGuitar;
    public Brush Color { get; } = Frozen(ReportStyle.PickupColor(index));

    static Brush Frozen(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}

/// A pickup offered in the Add list.
public sealed record ReportPickupChoice(string Id, string Name)
{
    public override string ToString() => Name;
}

/// An earlier export in "Previous reports".
public sealed class ReportHistoryRow(ReportSpec spec)
{
    public ReportSpec Spec { get; } = spec;
    public string Title { get; } = spec.Title + (spec.Customer.Length == 0 ? "" : $" · {spec.Customer}");
    public string Date { get; } = Fmt.Date(spec.CreatedAt);
    public bool HasPdf { get; } = spec.Pdf is { Length: > 0 };
}

/// Reports: pick up to ten pickups, fill in the customer details, export a branded PDF.
/// Port of ReportsView (ReportViews.swift); the pages themselves come from PickupLab.Reports.
public sealed partial class ReportsViewModel : PageViewModel
{
    ReportSpec _spec = ReportSpec.Create([]);
    readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    int _previewGeneration;

    [ObservableProperty] private string _reportTitle = "Pickup measurement report";
    [ObservableProperty] private string _customer = "";
    [ObservableProperty] private string _build = "";
    [ObservableProperty] private string _guitar = "";
    [ObservableProperty] private string _serial = "";
    [ObservableProperty] private string _voicing = "";
    [ObservableProperty] private bool _includeCover = true;
    [ObservableProperty] private bool _includePerPickup = true;
    [ObservableProperty] private bool _includeComparison = true;
    /// Comparison page plots unloaded curves instead of loaded ones.
    [ObservableProperty] private bool _comparisonUnloaded;
    public bool ComparisonLoaded { get => !ComparisonUnloaded; set { if (value) ComparisonUnloaded = false; } }
    public bool CanChooseComparisonCurves => CanCompare && IncludeComparison;
    [ObservableProperty] private bool _includeLoadModel = true;
    [ObservableProperty] private bool _includeGlossary = true;
    [ObservableProperty] private bool _includeToneDna = true;
    [ObservableProperty] private bool _includeQualityControl;
    /// Quality Control pages: the reference the others are checked against (defaults to the Quality Control page's).
    [ObservableProperty] private string? _qcReferenceId;
    [ObservableProperty] private List<ChoiceItem> _qcChoices = [];
    [ObservableProperty] private bool _exporting;
    [ObservableProperty] private bool _previewBusy;
    [ObservableProperty] private string? _previewError;
    [ObservableProperty] private ReportPickupChoice? _adding;
    [ObservableProperty] private IReadOnlyList<ReportPickupChoice> _addChoices = [];

    public ObservableCollection<ReportPickupRow> Pickups { get; } = [];
    public ObservableCollection<ReportHistoryRow> History { get; } = [];
    public ObservableCollection<ImageSource> PreviewPages { get; } = [];

    public bool HasPickups => Pickups.Count > 0;
    public bool CanAdd => Pickups.Count < AppViewModel.MaxReport;
    public bool CanCompare => Pickups.Count >= 2;
    public bool HasHistory => History.Count > 0;
    /// No logo in Settings → Reports: the page shows a hint with a button to go there.
    public bool NoLogo => App.Config.LogoPath.Length == 0;

    public string QcNote
    {
        get
        {
            if (App.Library.View(QcReferenceId ?? "") is not { } r) return "Choose the reference pickup the others are checked against.";
            var n = App.ReportIds.Count(id => id != r.Id);
            return n == 0
                ? "Add a pickup other than the reference to check it."
                : $"{n} pickup{(n == 1 ? "" : "s")} checked against {r.Name}, with the tolerances from the Quality Control page.";
        }
    }

    public ReportsViewModel(AppViewModel app) : base(app, AppSection.Reports)
    {
        _previewTimer.Tick += (_, _) => { _previewTimer.Stop(); _ = RenderPreview(); };
        app.ReportIds.CollectionChanged += (_, _) => { RebuildPickups(); OnPropertyChanged(nameof(QcNote)); SchedulePreview(); };
        _qcReferenceId = App.Ui.QcReference.Length > 0 ? App.Ui.QcReference : null;
        RebuildPickups();
        LoadHistory();
    }

    public override void OnLibraryChanged()
    {
        RebuildPickups();
        SchedulePreview();
    }

    public override void OnShown()
    {
        OnPropertyChanged(nameof(NoLogo));
        LoadHistory();
        SchedulePreview();
    }

    List<PickupView> SelectedViews() => App.ReportIds.Select(App.Library.View).OfType<PickupView>().ToList();

    void RebuildPickups()
    {
        Pickups.Clear();
        var views = SelectedViews();
        for (var i = 0; i < views.Count; i++) Pickups.Add(new ReportPickupRow(views[i], i));
        QcChoices = Explore.PickupChoices(App.Library);
        OnPropertyChanged(nameof(QcNote));
        AddChoices = App.Library.Views.Where(v => !App.ReportIds.Contains(v.Id))
            .OrderBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(v => new ReportPickupChoice(v.Id, v.Name)).ToList();
        OnPropertyChanged(nameof(HasPickups));
        OnPropertyChanged(nameof(CanAdd));
        OnPropertyChanged(nameof(CanCompare));
        OnPropertyChanged(nameof(CanChooseComparisonCurves));
    }

    partial void OnAddingChanged(ReportPickupChoice? value)
    {
        if (value is null) return;
        App.ToggleReport(value.Id);
        // Clear the pick after the ComboBox has finished with it.
        Dispatcher.CurrentDispatcher.BeginInvoke(() => Adding = null);
    }

    [RelayCommand]
    void Remove(string? id)
    {
        if (id is not null) App.ReportIds.Remove(id);
    }

    void LoadHistory()
    {
        History.Clear();
        try
        {
            foreach (var s in App.Service.Store.LoadReportSpecs().Take(8)) History.Add(new ReportHistoryRow(s));
        }
        catch (Exception) { } // an unreadable record just isn't listed
        OnPropertyChanged(nameof(HasHistory));
    }

    // Any edit refreshes the preview.
    partial void OnReportTitleChanged(string value) => SchedulePreview();
    partial void OnCustomerChanged(string value) => SchedulePreview();
    partial void OnBuildChanged(string value) => SchedulePreview();
    partial void OnGuitarChanged(string value) => SchedulePreview();
    partial void OnSerialChanged(string value) => SchedulePreview();
    partial void OnVoicingChanged(string value) => SchedulePreview();
    partial void OnIncludeCoverChanged(bool value) => SchedulePreview();
    partial void OnIncludePerPickupChanged(bool value) => SchedulePreview();
    partial void OnIncludeComparisonChanged(bool value) { OnPropertyChanged(nameof(CanChooseComparisonCurves)); SchedulePreview(); }
    partial void OnComparisonUnloadedChanged(bool value) { OnPropertyChanged(nameof(ComparisonLoaded)); SchedulePreview(); }
    partial void OnIncludeLoadModelChanged(bool value) => SchedulePreview();
    partial void OnIncludeGlossaryChanged(bool value) => SchedulePreview();
    partial void OnIncludeToneDnaChanged(bool value) => SchedulePreview();
    partial void OnIncludeQualityControlChanged(bool value) => SchedulePreview();
    partial void OnQcReferenceIdChanged(string? value) { OnPropertyChanged(nameof(QcNote)); SchedulePreview(); }

    /// The Quality Control page's tolerances, recorded with the report.
    List<QcTolerance> QcTolerances() =>
        App.Ui.QcTolerances is { } saved
            ? saved.Select(s => MetricKeys.FromId(s.Metric) is { } k ? new QcTolerance(k, s.Kind, s.Value) : null)
                   .OfType<QcTolerance>().ToList()
            : [.. QualityControl.DefaultTolerances];

    [RelayCommand]
    void OpenReportSettings() => App.OpenSettingsCommand.Execute("Reports");

    /// The spec as currently edited (a fresh copy, so background work never sees later edits).
    ReportSpec CurrentSpec() => new()
    {
        Id = _spec.Id,
        CreatedAt = _spec.CreatedAt,
        PickupIds = [.. App.ReportIds],
        Title = ReportTitle,
        Customer = Customer,
        Build = Build,
        Guitar = Guitar,
        Serial = Serial,
        Voicing = Voicing,
        Sections = new ReportSections
        {
            Cover = IncludeCover, PerPickup = IncludePerPickup, Comparison = IncludeComparison,
            LoadModel = IncludeLoadModel, Glossary = IncludeGlossary,
            ToneDna = IncludeToneDna, QualityControl = IncludeQualityControl, ComparisonUnloaded = ComparisonUnloaded,
        },
        QcReferenceId = IncludeQualityControl ? QcReferenceId : null,
        QcTolerances = IncludeQualityControl ? QcTolerances() : null,
    };

    void SchedulePreview()
    {
        if (App.CurrentPage != this) return;
        _previewTimer.Stop();
        _previewTimer.Start();
    }

    /// Renders the pages off the UI thread; a newer request supersedes an older one.
    async Task RenderPreview()
    {
        var generation = ++_previewGeneration;
        var spec = CurrentSpec();
        var library = App.Library;
        var config = App.Config;
        var range = ResponseScale.Range(App.Ui.PickupDbRange, library);
        if (spec.PickupIds.Count == 0)
        {
            PreviewPages.Clear();
            PreviewError = null;
            return;
        }
        PreviewBusy = true;
        try
        {
            var images = await Task.Run(() =>
            {
                var doc = ReportExporter.Build(spec, library, config, responseRange: range);
                return ReportExporter.Preview(doc, dpi: 96).Select(ToImage).ToList();
            });
            if (generation != _previewGeneration) return;
            PreviewPages.Clear();
            foreach (var i in images) PreviewPages.Add(i);
            PreviewError = null;
        }
        catch (Exception e)
        {
            if (generation == _previewGeneration) PreviewError = "Couldn't draw the preview: " + e.Message;
        }
        finally
        {
            if (generation == _previewGeneration) PreviewBusy = false;
        }
    }

    static ImageSource ToImage(byte[] png)
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = new MemoryStream(png);
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    [RelayCommand]
    async Task ExportPdf()
    {
        if (Exporting || App.ReportIds.Count == 0) return;
        Exporting = true;
        var spec = CurrentSpec();
        var library = App.Library;
        var config = App.Config;
        var store = App.Service.Store;
        var range = ResponseScale.Range(App.Ui.PickupDbRange, library);
        try
        {
            var path = await Task.Run(() => ReportExporter.Export(store, spec, library, config, responseRange: range));
            LoadHistory();
            _spec = ReportSpec.Create([]);
            var name = Path.GetFileName(path);
            App.ShowToast($"Saved {name}");
            var error = config.OpenPdfAfterExport ? Shell.Open(path) : Shell.Reveal(path);
            if (error is not null) App.ShowToast($"Saved {name}, but couldn't open it: {error}");
        }
        catch (Exception e)
        {
            App.ShowToast("PDF export failed: " + e.Message);
        }
        finally
        {
            Exporting = false;
        }
    }

    [RelayCommand]
    void ShowReportsFolder()
    {
        var dir = App.Service.Paths.Reports;
        try { Directory.CreateDirectory(dir); } catch (Exception) { }
        App.Dialogs.OpenFolder(dir);
    }

    /// Copies an earlier report's details and pickups into the form (as a new report).
    [RelayCommand]
    void LoadReport(ReportHistoryRow? row)
    {
        if (row is null) return;
        var h = row.Spec;
        _spec = ReportSpec.Create(h.PickupIds);
        ReportTitle = h.Title;
        Customer = h.Customer;
        Build = h.Build;
        Guitar = h.Guitar;
        Serial = h.Serial;
        Voicing = h.Voicing;
        IncludeCover = h.Sections.Cover;
        IncludePerPickup = h.Sections.PerPickup;
        IncludeComparison = h.Sections.Comparison;
        ComparisonUnloaded = h.Sections.ComparisonUnloaded;
        IncludeLoadModel = h.Sections.LoadModel;
        IncludeGlossary = h.Sections.Glossary;
        IncludeToneDna = h.Sections.ToneDna;
        IncludeQualityControl = h.Sections.QualityControl;
        // The reference comes back; the tolerances are the Quality Control page's current ones.
        if (h.QcReferenceId is { } r) QcReferenceId = r;
        App.ReportIds.Clear();
        foreach (var id in h.PickupIds.Where(id => App.Library.Views.Any(v => v.Id == id)).Take(AppViewModel.MaxReport))
            App.ReportIds.Add(id);
    }

    [RelayCommand]
    void OpenReport(ReportHistoryRow? row)
    {
        if (row?.Spec.Pdf is not { Length: > 0 } pdf) return;
        var path = Path.Combine(App.Service.Paths.Reports, pdf);
        if (!File.Exists(path)) { App.ShowToast($"{pdf} is no longer in the reports folder"); return; }
        if (Shell.Open(path) is { } error) App.ShowToast($"Couldn't open {pdf}: {error}");
    }
}
