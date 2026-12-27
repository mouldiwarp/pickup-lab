using PickupLab.Core;
using SkiaSharp;
using static PickupLab.Reports.ReportDocument;
using static PickupLab.Reports.ReportStyle;

namespace PickupLab.Reports;

/// The report on a whole batch (BatchPages.swift): every pickup's result, then every checked value with the average and spread.
public sealed class BatchReportDocument : PrintedDocument
{
    readonly BatchView _batch;
    readonly string _company;
    readonly List<Column> _pages = [];

    static readonly (string Title, float Width)[] Columns = [("Pickup", 96), ("Result", 66), ("Resistance", 62), ("Inductance", 58), ("Loaded res. freq.", 62)];
    /// Measurements across a page of values.
    const int MetricsPerPage = 9;
    const float NameWidth = 92;

    public BatchReportDocument(BatchView batch, AppConfig config, byte[]? logo) : base($"{batch.Title} batch report", config.CompanyName, config.Paper)
    {
        (_batch, _company) = (batch, config.CompanyName);
        Results(logo);
        Values();
    }

    public override int PageCount => _pages.Count;
    protected override void DrawPage(SKCanvas canvas, int page)
    {
        DrawFrame(canvas, Joined(_company, $"{_batch.Title} batch report"), $"{page + 1} / {_pages.Count}");
        _pages[page].Draw(canvas, SideMargin, BodyTop, ContentWidth);
    }

    /// Puts rows on as many pages as they need. `top` gives the blocks above the table on a page (from 0).
    void Paginate(IReadOnlyList<Block> rows, Block heading, Func<int, List<Block?>> top, Block? end)
    {
        var next = 0;
        var page = 0;
        var ended = false;
        do
        {
            var above = new Column(12, top(page++));
            var left = BodyBottom - BodyTop - above.Height(ContentWidth) - 12 - heading.Height(ContentWidth);
            var here = new List<Block> { heading };
            while (next < rows.Count && (here.Count == 1 || rows[next].Height(ContentWidth) <= left))
            {
                left -= rows[next].Height(ContentWidth);
                here.Add(rows[next++]);
            }
            if (next == rows.Count && (end is null || end.Height(ContentWidth) + 4 <= left || here.Count == 1))
            {
                if (end is not null) here.Add(end);
                ended = true;
            }
            _pages.Add(new Column(12, above, new Column(0, here)));
        } while (!ended);
    }

    static Text Head(string s) => new(s.ToUpperInvariant(), Sans(7, Muted).SemiBold with { LetterSpacing = 0.5f / 7 }, maxLines: 2);
    static Block Ruled(Block b, float top = 3, float bottom = 3) => new Frame(b) { RuleTop = (0.5f, Rule), Top = top, Bottom = bottom, Fill = true };

    // MARK: results

    static string Color(QcVerdict v) => v switch { QcVerdict.Pass => PassColor, QcVerdict.Fail => FailColor, _ => WarnColor };
    public static string Label(QcVerdict? v) => v switch { QcVerdict.Pass => "PASS", QcVerdict.Fail => "FAIL", QcVerdict.Incomplete => "INCOMPLETE", _ => "Not measured" };

    void Results(byte[]? logo)
    {
        var b = _batch.Batch;
        Block Cells(params Block[] cells) => new Row(8, VAlign.Top,
            [.. cells.Select((c, i) => ((Sizing)(i < Columns.Length ? new Sizing.Fixed(Columns[i].Width) : new Sizing.Relative()), c))]);
        var rows = _batch.Units.Select(u =>
        {
            var m = u.Last?.Run.Metrics;
            Text Value(MetricKey k, int column) => Fitted(m is null ? "" : Fmt.Metric(k, m[k]), Sans(9), Columns[column].Width);
            var reason = u.Last is { } a ? string.Join("; ", Batch.Reasons(a.Result)) : "";
            return Ruled(Cells(
                Fitted(u.Name, Sans(9).SemiBold, Columns[0].Width),
                Fitted(Label(u.Verdict), u.Verdict is { } v ? Sans(9, Color(v)).SemiBold : Sans(9, Muted), Columns[1].Width),
                Value(MetricKey.Resistance20C, 2), Value(MetricKey.InductanceH, 3), Value(MetricKey.LoadedResonantHz, 4),
                new Column(0, reason.Length == 0 ? null : new Text(reason, Sans(8)),
                    u.Attempts.Count > 1 ? new Text($"Measured {u.Attempts.Count} times; the last one counts.", Sans(7, Muted)) : null)));
        }).ToList();
        var heading = new Frame(Cells([.. Columns.Select(c => Head(c.Title)), Head("Outside tolerance")])) { Bottom = 5 };

        var info = new List<(string, string)>();
        foreach (var g in QualityControl.RowOrder.Select(m => b.Plan.Tolerances.FirstOrDefault(t => t.Metric == m)).OfType<QcTolerance>().GroupBy(QualityControl.ToleranceText))
            info.Add((g.Key, string.Join(", ", g.Select(t => QualityControl.Label(t.Metric)))));
        var labels = Options.Defaults.Lists.Select(l => (l.Id, l.Label)).Concat(Options.FreeFields.Select(f => (f.Id, f.Label))).ToDictionary(x => x.Id, x => x.Label);
        var details = b.Plan.Details.Where(d => d.Value.Length > 0).Select(d => (Name: labels.GetValueOrDefault(d.Key, d.Key), d.Value)).OrderBy(d => d.Name, StringComparer.Ordinal).ToList();
        if (details.Count > 0) info.Add(("Details", string.Join("  ·  ", details.Select(d => $"{d.Name}: {d.Value}"))));

        Paginate(rows, heading, page =>
        {
            if (page > 0) return [PageTitle("Results, continued")];
            var totals = new List<(Sizing, Block)>();
            void Total(int n, string what, string color) => totals.Add((new Sizing.Auto(), new Column(0, new Text($"{n}", Sans(26, color).SemiBold), new Text(what, Sans(9, Muted)))));
            Total(_batch.Measured, "measured", Ink);
            Total(_batch.Count(QcVerdict.Pass), "pass", PassColor);
            Total(_batch.Count(QcVerdict.Fail), "fail", FailColor);
            if (_batch.Count(QcVerdict.Incomplete) is > 0 and var i) Total(i, "incomplete", WarnColor);
            if (_batch.Count(null) is > 0 and var none) Total(none, "not measured", Muted);
            totals.Add((new Sizing.Relative(), new Gap(0)));
            return
            [
                LogoOrNull(logo, 180, 46),
                PageTitle($"{_batch.Title} batch report"),
                new Text($"Checked against {b.ReferenceName}  ·  started {Fmt.Day(b.StartedAt)}", Sans(10, Muted)),
                new Row(34, totals.ToArray()),
                new Column(4, info.Select(x => new Row(14, (new Sizing.Fixed(76), new Text(x.Item1, Sans(9, Muted).SemiBold)), (new Sizing.Relative(), new Text(x.Item2, Sans(9)))))),
                _batch.CommonFailuresText.Length == 0 ? null : new Text(_batch.CommonFailuresText, Sans(9)),
            ];
        }, null);
    }

    // MARK: values

    void Values()
    {
        var b = _batch.Batch;
        var measured = _batch.Units.Where(u => u.Last is not null).ToList();
        if (measured.Count == 0) return;
        var width = (ContentWidth - NameWidth) / MetricsPerPage;
        foreach (var metrics in QualityControl.RowOrder.Where(m => b.Plan.Tolerances.Any(t => t.Metric == m)).Chunk(MetricsPerPage))
        {
            Block Line(string title, bool bold, Func<MetricKey, (string Text, string Color)> value)
            {
                TextStyle Style(string color) => bold ? Sans(8, color).SemiBold : Sans(8, color);
                var cells = new List<(Sizing, Block)> { (new Sizing.Fixed(NameWidth), Fitted(title, Style(Ink), NameWidth - 4)) };
                foreach (var m in metrics) { var v = value(m); cells.Add((new Sizing.Fixed(width), Fitted(v.Text, Style(v.Color), width - 3))); }
                return Ruled(new Row(0, cells.ToArray()), 1.5f, 1.5f);
            }
            var heads = new List<(Sizing, Block)> { (new Sizing.Fixed(NameWidth), Head("Pickup")) };
            heads.AddRange(metrics.Select(m => ((Sizing)new Sizing.Fixed(width), (Block)new Frame(new Text(QualityControl.Label(m), Sans(6.5f, Muted).SemiBold)) { Right = 4 })));
            var heading = new Column(0,
                new Frame(new Row(0, VAlign.Bottom, heads.ToArray())) { Bottom = 4 },
                Line("Reference", true, m => (Fmt.Metric(m, b.ReferenceMetrics[m]), Ink)),
                Line("Tolerance", false, m => (QualityControl.ToleranceText(b.Plan.Tolerances.First(t => t.Metric == m)), Muted)));
            var rows = measured.Select(u => Line(u.Name, false, m =>
                (Fmt.Metric(m, u.Last!.Run.Metrics[m]), u.Last.Result.Rows.Any(r => r.Metric == m && r.Status == QcStatus.Fail) ? FailColor : Ink))).ToList();
            var end = new List<Block>();
            foreach (var passed in new[] { false, true })
            {
                var who = passed ? "Passed" : "All";
                end.Add(Line($"{who}: average", true, m => (Fmt.Metric(m, _batch.Statistics(m, passed).Mean), Ink)));
                end.Add(Line($"{who}: spread", false, m => (_batch.Statistics(m, passed).Rsd is { } r ? Fmt.Fixed(r, 1) + " %" : "—", Ink)));
            }
            end.Add(new Frame(new Text("Each pickup's latest measurement. Values outside tolerance are red. Spread is the relative standard deviation: how much the pickups differ from each other, as a percentage of the average.", Sans(8, Muted))) { Top = 12 });
            Paginate(rows, heading, page => [PageTitle("Measurements" + (page > 0 ? ", continued" : ""))], new Column(0, end));
        }
    }
}
