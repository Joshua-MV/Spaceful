using System.Diagnostics;
using Spaceful.Core.Diagnostics;
using Spaceful.Core.FileSystem;
using Windows.Storage.Pickers;

namespace Spaceful.App.Infrastructure;

/// <summary>Hand-offs to Windows: opening files, revealing them in Explorer, and folder/file pickers.</summary>
public static class Shell
{
    /// <summary>Full path, so a planted "explorer.exe" next to the app can never be launched instead.</summary>
    public static string ExplorerPath { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    /// <summary>
    /// Opens a file with its default app. Executables, scripts, shortcuts and installers are never
    /// launched from Spaceful — the caller should offer <see cref="Reveal"/> instead.
    /// </summary>
    public static bool TryOpen(string path, out string? error)
    {
        error = null;
        if (!PathSafety.TryNormalize(path, out var p) || !(File.Exists(p) || Directory.Exists(p)))
        {
            error = "This item no longer exists.";
            return false;
        }

        if (File.Exists(p) && FileCategories.IsExecutableOrScript(p))
        {
            error = "Spaceful doesn't open programs, scripts or shortcuts. Use Show in Explorer if you want to run it yourself.";
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo(p) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Error("shell-open", ex);
            error = "Windows couldn't find an app to open this file.";
            return false;
        }
    }

    /// <summary>Opens Explorer with the item selected (or the folder opened).</summary>
    public static void Reveal(string path)
    {
        if (!PathSafety.TryNormalize(path, out var p))
        {
            return;
        }

        try
        {
            var psi = new ProcessStartInfo(ExplorerPath) { UseShellExecute = false };
            if (Directory.Exists(p) && PathSafety.IsDriveRoot(p))
            {
                psi.ArgumentList.Add(p);
            }
            else
            {
                // PathSafety rejects quotes, so the argument cannot be broken out of.
                psi.Arguments = $"/select,\"{p}\"";
            }

            Process.Start(psi)?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Error("shell-reveal", ex);
        }
    }

    public static async Task<string?> PickFolderAsync(IntPtr hwnd)
    {
        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.ComputerFolder };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
        var folder = await picker.PickSingleFolderAsync();
        return folder?.Path is { Length: > 0 } path && PathSafety.TryNormalize(path, out var n) ? n : null;
    }

    public static async Task<string?> PickSaveFileAsync(IntPtr hwnd, string suggestedName, string label, string extension)
    {
        var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = suggestedName };
        picker.FileTypeChoices.Add(label, [extension]);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
        var file = await picker.PickSaveFileAsync();
        return file?.Path;
    }
}
