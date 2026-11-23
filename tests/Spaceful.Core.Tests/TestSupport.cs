using System.Diagnostics;
using Spaceful.Core.FileSystem;

namespace Spaceful.Core.Tests;

/// <summary>
/// A throwaway directory under %TEMP%. Every destructive test runs only inside one of these,
/// never against real user files. Deleted (including read-only content) on dispose.
/// </summary>
public sealed class TempTree : IDisposable
{
    public TempTree()
    {
        Root = Path.Combine(Path.GetTempPath(), "SpacefulTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public string Path_(params string[] parts) => Path.Combine([Root, .. parts]);

    public string File(string relative, int size, byte fill = 0x41)
    {
        var bytes = new byte[size];
        Array.Fill(bytes, fill);
        return File(relative, bytes);
    }

    public string File(string relative, byte[] content)
    {
        string full = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        System.IO.File.WriteAllBytes(full, content);
        return full;
    }

    public string Text(string relative, string text) => File(relative, System.Text.Encoding.UTF8.GetBytes(text));

    public string Dir(string relative)
    {
        string full = Path.Combine(Root, relative);
        Directory.CreateDirectory(full);
        return full;
    }

    /// <summary>Creates a directory junction (no admin rights needed).</summary>
    public string Junction(string relative, string target)
    {
        string link = Path.Combine(Root, relative);
        var psi = new ProcessStartInfo("cmd.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.ArgumentList.Add("/c");
        psi.ArgumentList.Add("mklink");
        psi.ArgumentList.Add("/J");
        psi.ArgumentList.Add(link);
        psi.ArgumentList.Add(target);
        using var p = Process.Start(psi)!;
        p.WaitForExit();
        Assert.True(Directory.Exists(link), "Junction could not be created");
        return link;
    }

    /// <summary>Protection rules for tests: the temp tree is treated as an ordinary user folder.</summary>
    public ProtectedLocations Protection(params string[] extraProtected) =>
        new(extraProtected, [], []);

    public void Dispose()
    {
        try
        {
            // Manual walk that never descends into links: recursive enumeration would follow a
            // junction loop (used by the loop tests) until paths hit the length limit.
            var pending = new Stack<string>();
            pending.Push(Root);
            var flat = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true };
            while (pending.Count > 0)
            {
                string dir = pending.Pop();
                foreach (var file in Directory.EnumerateFiles(dir, "*", flat))
                {
                    System.IO.File.SetAttributes(file, FileAttributes.Normal);
                }

                foreach (var sub in Directory.EnumerateDirectories(dir, "*", flat).ToList())
                {
                    var info = new DirectoryInfo(sub);
                    if (info.LinkTarget is not null)
                    {
                        info.Delete(); // removes the link only, never the target
                    }
                    else
                    {
                        pending.Push(sub);
                    }
                }
            }

            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>Keeps Spaceful's log and data out of the real %LOCALAPPDATA%\Spaceful while tests run.</summary>
internal static class TestEnvironment
{
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Initialize() =>
        AppPaths.OverrideForTests(Path.Combine(Path.GetTempPath(), "SpacefulTests", "appdata-" + Environment.ProcessId));
}

/// <summary>Test-only interop (kept out of the shipped product).</summary>
internal static partial class TestNative
{
    [System.Runtime.InteropServices.LibraryImport("kernel32.dll", EntryPoint = "CreateHardLinkW", SetLastError = true, StringMarshalling = System.Runtime.InteropServices.StringMarshalling.Utf16)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    internal static partial bool CreateHardLink(string newFileName, string existingFileName, IntPtr securityAttributes);
}
