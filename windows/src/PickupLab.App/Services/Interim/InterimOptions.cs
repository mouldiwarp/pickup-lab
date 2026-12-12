// TODO(core-merge): replace with Core-A's Options.Match / Options.InferPosition / Options.Resolve (Options.cs).
// Port of Options.resolve in Sources/PickupLabCore/Options.swift.
using System.Text.RegularExpressions;
using PickupLab.Core;

namespace PickupLab.App.Interim;

public static class InterimOptions
{
    static string Norm(string s) => Regex.Replace(s.Trim().ToUpperInvariant(), @"\s+", " ");

    /// Exact (case/space-insensitive) match against value, label or alias.
    public static OptionItem? Match(OptionList list, string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var n = Norm(raw);
        return list.Items.FirstOrDefault(i => Norm(i.Value) == n || Norm(i.Label) == n || i.Aliases.Any(a => Norm(a) == n));
    }

    /// Infer position from a device pickup_class string or a capture name (e.g. "P90 NECK", "TESLA_HB_BRIDGE").
    public static string? InferPosition(params string?[] sources)
    {
        foreach (var s in sources)
        {
            if (s is null) continue;
            var t = s.ToUpperInvariant();
            if (Regex.IsMatch(t, "(^|[^A-Z])NECK([^A-Z]|$)")) return "Neck";
            if (Regex.IsMatch(t, "(^|[^A-Z])BRIDGE([^A-Z]|$)")) return "Bridge";
            if (Regex.IsMatch(t, "(^|[^A-Z])(MID|MIDDLE)([^A-Z]|$)")) return "Middle";
        }
        return null;
    }

    /// Combine device values (normalised through option aliases) with user overrides.
    public static List<ResolvedField> Resolve(OptionsConfig options, IReadOnlyDictionary<string, string> device,
        IReadOnlyDictionary<string, string> overrides, string captureName = "")
    {
        var outList = new List<ResolvedField>();
        foreach (var list in options.Lists)
        {
            var user = overrides.GetValueOrDefault(list.Id) ?? "";
            var deviceRaw = list.DeviceKey is { } k ? device.GetValueOrDefault(k) : null;
            if (user.Length > 0)
                outList.Add(new ResolvedField { Id = list.Id, Label = list.Label, Value = user, Source = FieldSource.User, DeviceRaw = deviceRaw, IsList = true });
            else if (!string.IsNullOrEmpty(deviceRaw))
            {
                var m = Match(list, deviceRaw);
                outList.Add(new ResolvedField
                {
                    Id = list.Id, Label = list.Label, Value = m?.Value ?? deviceRaw, Source = FieldSource.Device,
                    DeviceRaw = deviceRaw, Unmapped = m is null, IsList = true,
                });
            }
            else if (list.Id == "position" && InferPosition(device.GetValueOrDefault("pickup_class"), captureName) is { } p)
                outList.Add(new ResolvedField { Id = list.Id, Label = list.Label, Value = p, Source = FieldSource.Inferred, IsList = true });
            else
                outList.Add(new ResolvedField { Id = list.Id, Label = list.Label, IsList = true });
        }
        foreach (var f in Options.FreeFields)
        {
            var user = overrides.GetValueOrDefault(f.Id) ?? "";
            var deviceRaw = f.DeviceKey is { } k ? device.GetValueOrDefault(k) : null;
            if (user.Length > 0)
                outList.Add(new ResolvedField { Id = f.Id, Label = f.Label, Value = user, Source = FieldSource.User, DeviceRaw = deviceRaw });
            else if (!string.IsNullOrEmpty(deviceRaw))
                outList.Add(new ResolvedField { Id = f.Id, Label = f.Label, Value = deviceRaw, Source = FieldSource.Device, DeviceRaw = deviceRaw });
            else
                outList.Add(new ResolvedField { Id = f.Id, Label = f.Label });
        }
        // On humbuckers the Tonefinder reads polarity on the slug (screw) coil, so say so.
        var type = outList.FirstOrDefault(x => x.Id == "pickupType")?.Value.ToLowerInvariant() ?? "";
        var pol = outList.FindIndex(x => x.Id == "polarity");
        if (type.Contains("humbucker") && pol >= 0) outList[pol] = outList[pol] with { Label = "Polarity (slug coil)" };
        return outList;
    }
}
