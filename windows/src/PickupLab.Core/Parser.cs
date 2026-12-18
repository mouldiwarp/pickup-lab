// C# counterpart of Sources/PickupLabCore/Parser.swift.
using System.Globalization;
using System.Text.RegularExpressions;

namespace PickupLab.Core;

public sealed class ParseException() : Exception("No # DATA rows found. Is this a Tonefinder capture?");

/// Parser for Tonefinder capture files: a "# META" block of `key,value` lines, then "# DATA"
/// rows of `freq,unloaded_dB,loaded_dB`.
public static partial class TonefinderParser
{
    /// META keys that describe pickup construction (as entered on the device).
    public static readonly string[] DeviceConstructionKeys =
    [
        "polarity", "magnetType", "magnetShape", "pickup_class", "turns", "wireAWG", "insulation",
        "wireTension", "windingMode", "fillingFactor", "heightCoil", "materialCoil",
    ];

    static readonly Dictionary<DnaAxis, string> DnaKeys = new()
    {
        [DnaAxis.Brightness] = "Brightness", [DnaAxis.Clarity] = "Clarity", [DnaAxis.Compression] = "Compression",
        [DnaAxis.Attack] = "Attack", [DnaAxis.Body] = "Body",
    };

    /// Swift's `.whitespaces`: spaces and tabs (and other horizontal space), not newlines.
    internal static string TrimWs(string s) => s.Trim(' ', '\t', ' ', ' ', ' ', ' ', ' ', ' ',
        ' ', ' ', ' ', ' ', ' ', ' ', ' ', ' ', '　', ' ');

    /// A measurement, or null (no value: shown as "—" and left out of every calculation) for text such as "n.a." or
    /// "Pending". Not 0, which would read as a real measurement.
    internal static double? Num(string? v)
    {
        if (v is null) return null;
        var t = TrimWs(v);
        if (t.Length == 0 || t.Equals("nan", StringComparison.OrdinalIgnoreCase)) return null;
        if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) || !double.IsFinite(n)) return null;
        return n;
    }

    [GeneratedRegex(@"^#\s*META", RegexOptions.IgnoreCase)] private static partial Regex MetaHeader();
    [GeneratedRegex(@"^#\s*DATA", RegexOptions.IgnoreCase)] private static partial Regex DataHeader();
    [GeneratedRegex(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}$")] private static partial Regex DateOnly();
    [GeneratedRegex(@"^[0-9]{1,2}:[0-9]{2}")] private static partial Regex HourStart();

    public static ParsedCapture Parse(string text, string fallbackName = "")
    {
        var meta = new Dictionary<string, string>();
        var data = new CurveData();
        var section = 0; // 0 none, 1 meta, 2 data

        foreach (var raw in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = TrimWs(raw);
            if (line.Length == 0) continue;
            if (MetaHeader().IsMatch(line)) { section = 1; continue; }
            if (DataHeader().IsMatch(line)) { section = 2; continue; }
            if (section == 1)
            {
                var i = line.IndexOf(',');
                if (i < 0) continue;
                meta[TrimWs(line[..i])] = TrimWs(line[(i + 1)..]);
            }
            else if (section == 2)
            {
                var parts = line.Split(',');
                if (Num(parts[0]) is not { } f) continue;
                data.Freq.Add(f);
                data.Unloaded.Add(parts.Length > 1 ? Num(parts[1]) : null);
                data.Loaded.Add(parts.Length > 2 ? Num(parts[2]) : null);
            }
        }
        if (data.Freq.Count == 0) throw new ParseException();

        string? M(string k) => meta.TryGetValue(k, out var v) ? v : null;
        var m = new Metrics
        {
            Resistance = Num(M("RfinalMetadata")),
            Resistance20C = Num(M("ResistanceAt20C")),
            CapacitancePf = Num(M("ParasiticCapacitanceFromScan_pF")),
            InductanceH = Num(M("InductancefromScan")),
            TemperatureC = Num(M("Temperature")),
            SelfResonantHz = Num(M("SelfResonantFreq")),
            SelfResonantPeakDb = Num(M("SelfResonantPeak_dB")),
            LoadedResonantHz = Num(M("LoadedResonantFreq")),
            LoadedResonantPeakDb = Num(M("LoadedResonantPeak_dB")),
            // The device writes 0.00000000 when it could not fit a Q.
            QUnloaded = NonZero(Num(M("Q_natural_unloaded"))),
            QLoaded = NonZero(Num(M("Q_natural_loaded"))),
            InductanceResonanceHz = Num(M("ResonanceFreqForInductance")),
            LoadedPeakLossDb = Num(M("LoadedPeakLoss_dB")),
            SeriesQ = Num(M("SeriesQ")),
            CalculatedLoadedResonantHz = Num(M("CalculatedLoadedResonantFreq")),
            Gauss = Num(M("loadGS")),
        };

        var dna = ToneDna.Zero;
        var complete = true;
        foreach (var axis in DnaAxes.All)
        {
            if (Num(M(DnaKeys[axis])) is { } v) dna[axis] = v; else complete = false;
        }

        var construction = new Dictionary<string, string>();
        foreach (var k in DeviceConstructionKeys)
            if (M(k) is { Length: > 0 } v) construction[k] = v;

        var integrity = (M("TestIntegrity") ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries)
            .Select(TrimWs).Where(IsIntegrityFlag).ToList();

        string? measuredAt = null;
        if (M("date") is { } dateRaw && TrimWs(dateRaw) is var date && DateOnly().IsMatch(date))
        {
            var hour = TrimWs(M("hour") ?? "");
            var okHour = HourStart().IsMatch(hour);
            measuredAt = $"{date}T{(okHour ? hour : "00:00:00")}";
        }

        var name = TrimWs(M("fileName1") ?? "");
        return new ParsedCapture
        {
            Name = name.Length == 0 ? fallbackName : name,
            MeasuredAt = measuredAt,
            Comments = M("comments") ?? "",
            Metrics = m,
            Integrity = integrity,
            DeviceDna = complete ? dna : null,
            DeviceConstruction = construction,
            Meta = meta,
            Data = data,
            HasUnloaded = data.Unloaded.Any(v => v is not null),
            HasLoaded = data.Loaded.Any(v => v is not null),
        };
    }

    static double? NonZero(double? v) => v == 0 ? null : v;

    /// The analyser writes its self-checks in capitals ("[P1]Q FULL BW"). Anything else in that column ("n.a.",
    /// "0", a note such as "Info from www") isn't a check, so it's left out.
    internal static bool IsIntegrityFlag(string s) => s.Any(char.IsLetter) && !s.Any(char.IsLower);

    /// The device sometimes reports all-100 Tone DNA for in-guitar captures; treat as saturated/unreliable ("not rated").
    public static bool IsSaturated(ToneDna? dna) => dna is not null && DnaAxes.All.All(a => dna[a] >= 100);
}

/// One file entry from the device's `/serverFiles` page.
public sealed record DeviceFile(string Name, int Size); // Name may contain '#'; "Size bits" on the device page is bytes

public static partial class ListingParser
{
    [GeneratedRegex(@"<a\s+href='/([^']+)'\s+download>[^<]*?Size\s+bits\s*=\s*([0-9]+)\s*</a>", RegexOptions.IgnoreCase)]
    private static partial Regex Entry();

    /// Parses `<a href='/NAME.txt' download>NAME.txt&nbsp&nbspSize bits = 10709</a>`.
    public static List<DeviceFile> Parse(string html)
    {
        var out_ = new List<DeviceFile>();
        foreach (Match m in Entry().Matches(html))
        {
            var name = m.Groups[1].Value;
            if (!name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) || name.Contains('/') || name.Contains("..")) continue;
            if (!int.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var size)) continue;
            out_.Add(new DeviceFile(name, size));
        }
        return out_;
    }
}
