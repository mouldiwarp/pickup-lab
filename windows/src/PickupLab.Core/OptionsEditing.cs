// The editing rules behind Settings → Dropdowns, as in the Mac's OptionsEditor (Sources/PickupLab/Views/SettingsView.swift).
// Values are never deleted, only archived; renaming changes the label, never the stored value, so pickups that use a value
// keep it. Nothing in the library is re-mapped when a list changes: matching happens when fields are resolved.
namespace PickupLab.Core;

public static class OptionsEditing
{
    /// The lists the editor shows: every list except Options.HiddenFieldIds.
    public static IEnumerable<OptionList> VisibleLists(OptionsConfig o) => o.Lists.Where(l => !Options.HiddenFieldIds.Contains(l.Id));

    /// Values not archived, the count shown next to each list.
    public static int ActiveCount(OptionList list) => list.Items.Count(i => !i.IsArchived);

    /// Adds a typed value. Ignored when empty or when the list already has that value (case-insensitive).
    public static bool AddValue(OptionList list, string text)
    {
        var v = TonefinderParser.TrimWs(text);
        if (v.Length == 0 || list.Items.Any(i => string.Equals(i.Value, v, StringComparison.OrdinalIgnoreCase))) return false;
        list.Items.Add(new OptionItem(v));
        return true;
    }

    /// Adds a device reading that no value matches: the value in title case, the analyser's spelling as an alias.
    public static OptionItem AddDeviceValue(OptionList list, string raw)
    {
        var item = new OptionItem(Capitalized(raw), aliases: [raw]);
        list.Items.Add(item);
        return item;
    }

    /// "a, b ,, c" → [a, b, c].
    public static List<string> ParseAliases(string text) =>
        text.Split(',').Select(TonefinderParser.TrimWs).Where(s => s.Length > 0).ToList();

    public static string FormatAliases(IEnumerable<string> aliases) => string.Join(", ", aliases);

    /// Archived is written only when true, like the Mac.
    public static void SetArchived(OptionItem item, bool archived) => item.Archived = archived ? true : null;

    /// Moves a value within its list. Returns false when either index is out of range or they're equal.
    public static bool Move(OptionList list, int from, int to)
    {
        if (from == to || from < 0 || to < 0 || from >= list.Items.Count || to >= list.Items.Count) return false;
        var item = list.Items[from];
        list.Items.RemoveAt(from);
        list.Items.Insert(to, item);
        return true;
    }

    /// Device readings for this list's device field that no value, label or alias matches, sorted.
    public static List<string> UnmappedDeviceValues(OptionList list, IEnumerable<Capture> captures)
    {
        if (list.DeviceKey is not { } key) return [];
        return captures
            .Select(c => c.DeviceConstruction.TryGetValue(key, out var v) ? TonefinderParser.TrimWs(v) : "")
            .Where(v => v.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .Where(v => Options.Match(list, v) is null)
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    /// Foundation's String.capitalized: a letter is upper-cased when it follows anything but a letter or an apostrophe,
    /// every other letter is lower-cased ("ALNICO 2" → "Alnico 2", "P90HB" → "P90Hb", "o'brien" → "O'brien").
    public static string Capitalized(string s)
    {
        var chars = s.ToCharArray();
        var prev = '\0';
        for (var i = 0; i < chars.Length; i++)
        {
            var c = chars[i];
            if (char.IsLetter(c))
                chars[i] = char.IsLetter(prev) || prev is '\'' or '’' ? char.ToLowerInvariant(c) : char.ToUpperInvariant(c);
            prev = c;
        }
        return new string(chars);
    }

    /// A deep copy, so a draft can be edited without touching the library's loaded lists.
    public static OptionsConfig Copy(OptionsConfig o) => JsonFile.Deserialize<OptionsConfig>(JsonFile.Serialize(o))!;
}
