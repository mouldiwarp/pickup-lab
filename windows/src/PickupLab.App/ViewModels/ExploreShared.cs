using PickupLab.App.Themes;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

/// Small pieces shared by the Explore pages (Compare, Tone Map, Find Similar, Sound Target, Load Simulator, Pairing).
public static class Explore
{
    /// Tooltip of the "est. DNA" chip (DnaSourceBadge.estimatedHelp in Theme.swift).
    public const string EstimatedHelp = "Estimated by Pickup Lab, not a Tonefinder rating. The Tonefinder left Tone DNA blank for this capture, so Pickup Lab estimated it from the measured frequency response.";

    /// Runs an action after the current binding update finishes (used to reset "typical values" pickers).
    public static void Later(Action a) =>
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(a, System.Windows.Threading.DispatcherPriority.Background);

    public static string Series(int i) => ThemeColors.SeriesAt(i);
}
