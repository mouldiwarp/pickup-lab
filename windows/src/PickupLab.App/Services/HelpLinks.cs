using System.IO;

namespace PickupLab.App.Services;

/// Where the help lives: the bundled pages (a Help folder next to PickupLab.exe, built from docs/ by
/// tools/HelpGen) and the online copies on GitHub. Mac: HelpLinks / HelpWindow.folder in HelpWindow.swift.
public static class HelpLinks
{
    public const string Project = "https://github.com/mouldiwarp/pickup-lab";
    public const string OnlineDocs = "https://github.com/mouldiwarp/pickup-lab/tree/main/docs";
    public const string ReportProblem = "https://github.com/mouldiwarp/pickup-lab/issues/new";

    /// The Help folder, or null if it's missing (then help opens online).
    public static string? Folder
    {
        get
        {
            var dir = Path.Combine(AppContext.BaseDirectory, "Help");
            return File.Exists(Path.Combine(dir, "index.html")) ? dir : null;
        }
    }

    /// The online copy of a help topic: "user-guide.html#tone-map" → docs/user-guide.md#tone-map on GitHub.
    public static string Online(string topic)
    {
        var hash = topic.IndexOf('#');
        var page = hash < 0 ? topic : topic[..hash];
        var anchor = hash < 0 ? "" : topic[hash..];
        var source = page switch
        {
            "" or "index.html" => "docs/README.md",
            "changelog.html" => "CHANGELOG.md",
            _ => "docs/" + Path.ChangeExtension(page, ".md"),
        };
        return "https://github.com/mouldiwarp/pickup-lab/blob/main/" + source + anchor;
    }
}
