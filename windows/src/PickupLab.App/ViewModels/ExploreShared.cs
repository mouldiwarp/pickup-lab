using System.Windows;
using PickupLab.App.Themes;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

/// Small pieces shared by the Explore pages (Compare, Tone Map, Find Similar, Sound Target, Load Simulator, Pairing).
public static class Explore
{
    /// Tooltip of the "est. DNA" chip (DnaSourceBadge.estimatedHelp in Theme.swift).
    public const string EstimatedHelp = "Estimated by Pickup Lab, not a Tonefinder rating. The Tonefinder left Tone DNA blank for this capture, so Pickup Lab estimated it from the measured frequency response.";

    /// Entries for a pickup picker (PickupPicker in Theme.swift): "Choose…" then every visible pickup.
    /// Pickups that only have an in-guitar capture say so.
    public static List<ChoiceItem> PickupChoices(Library lib)
    {
        var list = new List<ChoiceItem> { new("", "Choose…") };
        list.AddRange(lib.Views.Select(v => new ChoiceItem(v.Id, v.HasInGuitar && !v.HasBench ? v.Name + "  (in guitar)" : v.Name)));
        return list;
    }

    /// Runs an action after the current binding update finishes (used to reset "Add pickup" pickers to "Choose…").
    public static void Later(Action a) =>
        Application.Current?.Dispatcher.BeginInvoke(a, System.Windows.Threading.DispatcherPriority.Background);

    public static string Series(int i) => ThemeColors.SeriesAt(i);
}
