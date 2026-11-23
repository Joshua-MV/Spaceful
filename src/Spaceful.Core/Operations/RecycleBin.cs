using System.Runtime.InteropServices;
using Spaceful.Core.FileSystem;

namespace Spaceful.Core.Operations;

/// <summary>Abstraction over the Windows Recycle Bin so safety logic can be tested without touching it.</summary>
public interface IRecycleBin
{
    /// <summary>Moves one file or folder to the Recycle Bin. Returns null on success or a user-facing error.</summary>
    string? Recycle(string path);
}

/// <summary>
/// Sends items to the Recycle Bin through the Windows shell. Uses FOF_ALLOWUNDO so the item is
/// recoverable, and FOF_WANTNUKEWARNING so Windows asks the user before ever deleting permanently
/// (for example when an item is larger than the Recycle Bin).
/// </summary>
public sealed class ShellRecycleBin : IRecycleBin
{
    private readonly Func<IntPtr> _ownerWindow;

    public ShellRecycleBin(Func<IntPtr>? ownerWindow = null) => _ownerWindow = ownerWindow ?? (() => IntPtr.Zero);

    public string? Recycle(string path)
    {
        string? error = null;

        // The shell file-operation engine expects an STA thread.
        var thread = new Thread(() => error = RecycleCore(path));
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return error;
    }

    private string? RecycleCore(string path)
    {
        var op = new NativeMethods.SHFILEOPSTRUCT
        {
            hwnd = _ownerWindow(),
            wFunc = NativeMethods.FO_DELETE,
            pFrom = path + "\0", // the marshaller adds the second terminating null
            fFlags = (ushort)(NativeMethods.FOF_ALLOWUNDO | NativeMethods.FOF_NOCONFIRMATION |
                              NativeMethods.FOF_WANTNUKEWARNING | NativeMethods.FOF_SILENT | NativeMethods.FOF_NOERRORUI),
        };

        int result;
        try
        {
            result = NativeMethods.SHFileOperation(ref op);
        }
        catch (Exception ex) when (ex is COMException or SEHException)
        {
            return "Windows couldn't move this item to the Recycle Bin.";
        }

        if (op.fAnyOperationsAborted != 0)
        {
            return "The operation was cancelled.";
        }

        if (result == 0)
        {
            // SHFileOperation can report success while the item remains (e.g. it was in use and retried).
            return File.Exists(path) || Directory.Exists(path) ? "The item is still in place. It may be open in another app." : null;
        }

        return result switch
        {
            0x20 or 0x21 => "The file is open in another app. Close it and try again.",
            0x05 or 0x78 => "You don't have permission to remove this item.",
            0x02 or 0x7C or 0x402 => "The item no longer exists.",
            _ => "Windows couldn't move this item to the Recycle Bin.",
        };
    }
}
