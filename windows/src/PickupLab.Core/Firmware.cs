// C# counterpart of Sources/PickupLabCore/Firmware.swift.
using System.Text.Json;

namespace PickupLab.Core;

/// The Tonefinder software Direct Control and Batch Measurement need. `shared/firmware.json` holds the same values for
/// both apps and the release check (scripts/check-firmware.sh); the tests keep them in step.
public static class Firmware
{
    /// The number that is compared: the device's own `version`, which counts Direct Control releases.
    public const string Required = "3.0.2";
    /// Tonewinder's name for the software itself, as the Tonefinder reports it in `firmware`.
    public const string Main = "TF_43";
    /// What users see: both of Tonewinder's names, never the number alone.
    public const string Name = $"{Main} (Direct Control {Required})";
    internal static string NameOf(string main, string version) => version.Length == 0 ? main : main.Length == 0 ? $"Direct Control {version}" : $"{main} (Direct Control {version})";
    public const string Download = "https://github.com/mouldiwarp/pickup-lab/releases/download/tonefinder-3.0.2/Tonefinder_43_DirectControl_302.ino.bin";
    /// The only file Pickup Lab will install (FirmwareUpdate.cs). Built in, so a changed download is never used.
    public const string Sha256 = "1572fdeac26650852b0b53bbd1c035dbcda4363aee51fe7b8c0fde69826b64ff";
    public const int Size = 1_318_944;
    /// The software Pickup Lab can install it over: versions whose own update code has been read.
    internal static readonly string[] UpdatesFrom = ["TF_42", "TF_43_DIRECT_CONTROL_3_0_1"];
    /// Shown with the update.
    public const string TouchscreenNote = "Although the instructions expect the .bin and TFT versions to be the same, this is NOT required for this release";
    public static string FileName => Download[(Download.LastIndexOf('/') + 1)..];

    public const string Title = "The Tonefinder software requires an update to unlock the latest features";
    public const string Short = $"Direct Control and Batch Measurement need Tonefinder software {Name} or later.";

    public const string WaitingTitle = "Connect to your Tonefinder to use this page";
    public const string Waiting = "Pickup Lab first asks the Tonefinder which software it has. It hasn't answered yet. Check that it's on and that its address is right.";

    /// "3.0.2" as numbers, or null if it isn't a version number.
    static int[]? Numbers(string version)
    {
        var parts = version.Split('.');
        return parts.Length <= 4 && parts.All(p => p.Length is >= 1 and <= 6 && p.All(char.IsAsciiDigit)) ? parts.Select(int.Parse).ToArray() : null;
    }

    /// Whether a Tonefinder reporting `version` is new enough. Software from before 3.0.2 reports none.
    public static bool IsEnough(string version)
    {
        if (Numbers(version) is not { } have || Numbers(Required) is not { } need) return false;
        for (var i = 0; i < Math.Max(have.Length, need.Length); i++)
        {
            int a = i < have.Length ? have[i] : 0, b = i < need.Length ? need[i] : 0;
            if (a != b) return a > b;
        }
        return true;
    }
}

/// What is known about the software on the Tonefinder. `Version` is null until it has answered, and empty when it
/// doesn't report one, which means it's too old for Direct Control. `Main` is Tonewinder's name for the software, "TF_43",
/// or empty when it doesn't say.
public sealed record FirmwareState(string? Version, string Main = "")
{
    public static readonly FirmwareState Unknown = new((string?)null);

    /// Only this unlocks Direct Control and Batch Measurement: they stay greyed out until the Tonefinder has said so.
    public bool IsCurrent => Version is { } v && Firmware.IsEnough(v);
    public bool IsOutdated => Version is not null && !IsCurrent;

    /// Reads the version from the body of a status answer. Anything that doesn't give one is older software.
    public static FirmwareState Read(byte[] body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String)
            {
                var main = o.TryGetProperty("firmware", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString()! : "";
                return new(v.GetString()!, System.Text.RegularExpressions.Regex.IsMatch(main, @"\ATF_[0-9]{1,4}\z") ? main : "");
            }
        }
        catch (JsonException) { }
        return new("");
    }

    /// The software's name, when the Tonefinder has given a version.
    public string? Name => Version is null || (Version.Length == 0 && Main.Length == 0) ? null : Firmware.NameOf(Main, Version);

    /// The line in the connection box, for support. Null until the Tonefinder has answered.
    public string? Label => Version is null ? null : Name ?? "Older software (no version given)";

    /// Which software the Tonefinder has, for the update message and the connection test.
    public string Text => Version switch
    {
        null => "The Tonefinder hasn't answered yet.",
        "" when Main.Length == 0 => "Your Tonefinder has older software, which doesn't report its version.",
        _ => IsCurrent ? $"Tonefinder software {Name}." : $"Your Tonefinder has software {Name}.",
    };
}
