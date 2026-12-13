using System.Diagnostics;
using System.IO;

namespace PickupLab.App.Services;

/// Opens files and shows them in Explorer (NSWorkspace.open / reveal on the Mac).
public static class Shell
{
    /// Opens a file with its default app (a PDF in the PDF viewer). Returns the error message, or null.
    public static string? Open(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            return null;
        }
        catch (Exception e) { return e.Message; }
    }

    /// Opens Explorer with the file selected (or the folder, if it's a folder). Returns the error message, or null.
    public static string? Reveal(string path)
    {
        try
        {
            var args = File.Exists(path) ? $"/select,\"{path}\"" : $"\"{path}\"";
            Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
            return null;
        }
        catch (Exception e) { return e.Message; }
    }
}
