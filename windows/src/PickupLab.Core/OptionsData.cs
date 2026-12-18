// Seed data from Sources/PickupLabCore/Options.swift. The matching and resolving logic is in Options.cs.
namespace PickupLab.Core;

public sealed record FreeField(string Id, string Label, string? DeviceKey);

/// Standardised dropdown lists for construction details, and how device values map onto them.
public static partial class Options
{
    static OptionItem O(string v, string[]? aliases = null) => new(v, aliases: aliases ?? []);
    static OptionList L(string id, string label, string? deviceKey, List<OptionItem> items) =>
        new() { Id = id, Label = label, DeviceKey = deviceKey, Items = items };

    /// Seed lists. Written to config/options.json on first run; edited in the app after that. A new copy each call.
    public static OptionsConfig Defaults => new() { Lists = [
            L("pickupType", "Pickup type", "pickup_class", [
                O("Humbucker", ["HUMBUCKER", "HB", "HUMBUCKER 50 MM", "HUMBUCKER 7"]),
                O("Wide Range", ["WIDERANGE", "WIDE RANGE", "WIDERANGE CUSTOM"]),
                O("Mini Humbucker", ["MINI HUMBUCKER", "MINI HB"]),
                O("P90", ["P90", "P-90", "P90 NECK", "P90 BRIDGE"]),
                O("P90 (Humbucker size)", ["P90HB", "P90 HB"]),
                O("Tele Bridge", ["TELE BRIDGE", "SC TELE BRIDGE"]),
                O("Tele Neck", ["TELE NECK", "SC TELE NECK"]),
                O("Strat Single Coil", ["SC", "SINGLE COIL", "STRAT"]),
                O("Filtertron", ["FILTERTRON"]),
                O("Gold Foil", ["GOLD FOIL", "GOLDFOIL"]),
                O("Jazzmaster", ["JAZZMASTER", "JM"]),
                O("Lipstick", ["LIPSTICK"]),
            ]),
            L("position", "Position", null, [
                O("Neck", ["NECK", "N"]), O("Middle", ["MIDDLE", "MID", "M"]), O("Bridge", ["BRIDGE", "B"]),
            ]),
            L("magnetType", "Magnet", "magnetType", [
                O("Alnico 2", ["ALNICO 2", "ALNICO2", "A2"]), O("Alnico 3", ["ALNICO 3", "ALNICO3", "A3"]),
                O("Alnico 4", ["ALNICO 4", "ALNICO4", "A4"]), O("Alnico 5", ["ALNICO 5", "ALNICO5", "A5"]),
                O("Alnico 8", ["ALNICO 8", "ALNICO8", "A8"]), O("Ceramic", ["CERAMIC", "C8"]),
                O("Neodymium", ["NEO", "NEODYMIUM"]), O("Cunife", ["CUNIFE"]),
            ]),
            L("magnetShape", "Magnet shape", "magnetShape", [
                O("Bar", ["BAR"]), O("Rod / slug", ["ROD", "SLUG"]), O("Rough-cast bar", ["ROUGH CAST"]),
            ]),
            L("polarity", "Polarity", "polarity", [
                O("North up", ["NORTH", "N"]), O("South up", ["SOUTH", "S"]),
            ]),
            L("wireAWG", "Wire gauge", "wireAWG", [
                O("41 AWG", ["41", "41 AWG"]), O("42 AWG", ["42", "42 AWG", "42 AWG / od=63.5"]),
                O("43 AWG", ["43", "43 AWG", "43 AWG / od=56.6"]), O("44 AWG", ["44", "44 AWG", "44 AWG / od=50.3"]),
            ]),
            L("insulation", "Wire insulation", "insulation", [
                O("Plain enamel", ["PLAIN ENAMEL", "ENAMEL", "PE"]), O("Poly", ["POLY", "POLYURETHANE", "POLYSOL"]),
                O("Heavy Formvar", ["FORMVAR", "HEAVY FORMVAR", "HF"]),
            ]),
            L("windingMode", "Winding", "windingMode", [
                O("Scatter", ["SCATTER"]), O("Machine (constant traverse)", ["CONSTANT MODE", "CONSTANT", "MACHINE"]),
                O("Hand guided", ["HAND"]),
            ]),
            L("cover", "Cover", "materialCoil", [
                O("None", ["NONE", "OPEN"]), O("Nickel silver", ["NICKEL", "NICKEL COVER", "NICKEL SILVER"]),
                O("Chrome", ["CHROME"]), O("Gold", ["GOLD"]), O("Brass", ["BRASS"]), O("Plastic", ["PLASTIC"]),
            ]),
            L("baseplate", "Baseplate", null, [
                O("None"), O("Nickel silver"), O("Brass", ["BRASS BACK PLATE"]), O("Steel"), O("Copper-plated steel"),
            ]),
            L("bobbin", "Bobbin", null, [O("Butyrate"), O("ABS"), O("Forbon / flatwork"), O("3D printed")]),
            L("potting", "Potting", null, [O("Unpotted"), O("Wax"), O("Lacquer"), O("Epoxy")]),
            L("guitarModel", "Guitar model", null, [
                O("Single cut"), O("Double cut"), O("T-style"), O("S-style"), O("Offset"), O("Test rig"),
            ]),
        ] };

        

    /// Free-text construction fields (device value shown when not overridden).
    public static readonly FreeField[] FreeFields =
    [
        new("turns", "Turns", "turns"),
        new("wireTension", "Wire tension", "wireTension"),
        new("fillingFactor", "Fill factor", "fillingFactor"),
        new("heightCoil", "Coil height", "heightCoil"),
        // The size of the core the wire is wound on (one coil's, on a humbucker). The Tonefinder doesn't
        // record it; Pickup Designer uses it to work out the length of each turn.
        new("coreLength", "Core length (mm)", null),
        new("coreWidth", "Core width (mm)", null),
    ];

    /// Fields kept in the database (they mirror what the Tonefinder records) but not shown in the app.
    /// Polarity says little on a humbucker, and guitar model duplicates "Installed in".
    public static readonly IReadOnlySet<string> HiddenFieldIds = new HashSet<string> { "polarity", "guitarModel" };
}
