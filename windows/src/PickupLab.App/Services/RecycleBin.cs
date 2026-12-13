using System.IO;
using System.Runtime.InteropServices;
using PickupLab.Core;

namespace PickupLab.App.Services;

/// Moves files to the Windows Recycle Bin (the Mac app uses the Trash). Throws if the file wasn't moved,
/// so Store never falls back to a permanent delete.
public sealed class RecycleBin : ITrash
{
    public static readonly RecycleBin Instance = new();

    public void MoveToTrash(string path)
    {
        var full = Path.GetFullPath(path);
        if (!Path.Exists(full)) throw new FileNotFoundException("Not found", full);
        var op = new SHFILEOPSTRUCT
        {
            wFunc = FO_DELETE,
            pFrom = full + "\0\0", // double-null-terminated list
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_SILENT | FOF_WANTNUKEWARNING,
        };
        var r = SHFileOperation(ref op);
        if (r != 0 || op.fAnyOperationsAborted || Path.Exists(full))
            throw new IOException($"Could not move {Path.GetFileName(full)} to the Recycle Bin (code {r}).");
    }

    const uint FO_DELETE = 3;
    const ushort FOF_SILENT = 0x0004, FOF_NOCONFIRMATION = 0x0010, FOF_ALLOWUNDO = 0x0040,
        FOF_NOERRORUI = 0x0400, FOF_WANTNUKEWARNING = 0x4000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);
}
