namespace Spaceful.Core.FileSystem;

/// <summary>
/// Locations Spaceful will never modify, and which are skipped by default when looking for
/// files to clean up. Analysis (read-only) may still include them so totals stay accurate.
/// </summary>
public sealed class ProtectedLocations
{
    /// <summary>Folder names that are protected when they sit directly under a drive root.</summary>
    private static readonly string[] RootLevelNames =
    [
        "$Recycle.Bin", "System Volume Information", "Recovery", "Config.Msi", "$WinREAgent", "$SysReset",
        "$Windows.~BT", "$Windows.~WS", "$GetCurrent", "Boot", "EFI", "Windows", "Program Files",
        "Program Files (x86)", "ProgramData", "PerfLogs", "MSOCache", "OneDriveTemp",
    ];

    private readonly List<string> _roots = [];
    private readonly List<string> _exactOnly = [];
    private readonly List<string> _defaultSkips = [];

    public ProtectedLocations(IEnumerable<string> protectedRoots, IEnumerable<string> exactOnly, IEnumerable<string> defaultSkips)
    {
        foreach (var root in protectedRoots)
        {
            if (PathSafety.TryNormalize(root, out var n))
            {
                _roots.Add(n);
            }
        }

        foreach (var path in exactOnly)
        {
            if (PathSafety.TryNormalize(path, out var n))
            {
                _exactOnly.Add(n);
            }
        }

        foreach (var path in defaultSkips)
        {
            if (PathSafety.TryNormalize(path, out var n))
            {
                _defaultSkips.Add(n);
            }
        }
    }

    public static ProtectedLocations Default { get; } = CreateDefault();

    private static ProtectedLocations CreateDefault()
    {
        static string F(Environment.SpecialFolder f) => Environment.GetFolderPath(f);

        string profile = F(Environment.SpecialFolder.UserProfile);
        var roots = new List<string>
        {
            F(Environment.SpecialFolder.Windows),
            F(Environment.SpecialFolder.ProgramFiles),
            F(Environment.SpecialFolder.ProgramFilesX86),
            F(Environment.SpecialFolder.CommonApplicationData),
            F(Environment.SpecialFolder.System),
            AppPaths.DataDirectory,
        };

        // Modifying anything under AppData can break installed apps; it is protected for writes
        // and skipped by default by clean-up scans.
        var appData = new[]
        {
            F(Environment.SpecialFolder.ApplicationData),
            F(Environment.SpecialFolder.LocalApplicationData),
            string.IsNullOrEmpty(profile) ? string.Empty : Path.Combine(profile, "AppData"),
        };
        roots.AddRange(appData);

        // The profile folder itself and "C:\Users" may not be deleted, but their contents can be managed.
        var exact = new List<string> { profile };
        if (!string.IsNullOrEmpty(profile) && Path.GetDirectoryName(profile) is { } usersRoot)
        {
            exact.Add(usersRoot);
        }

        return new ProtectedLocations(roots.Where(r => !string.IsNullOrEmpty(r)), exact.Where(e => !string.IsNullOrEmpty(e)), appData);
    }

    /// <summary>
    /// Returns a human-readable reason when the path must not be modified, otherwise null.
    /// </summary>
    public string? GetModificationBlockReason(string path)
    {
        if (!PathSafety.TryNormalize(path, out var p))
        {
            return "The path isn't a valid local path.";
        }

        if (PathSafety.IsDriveRoot(p))
        {
            return "Drive roots can't be modified.";
        }

        foreach (var exact in _exactOnly)
        {
            if (string.Equals(p, exact, StringComparison.OrdinalIgnoreCase))
            {
                return "This folder is part of your Windows user profile.";
            }
        }

        foreach (var root in _roots)
        {
            if (PathSafety.IsSameOrWithin(p, root))
            {
                return "This location belongs to Windows or installed apps and is protected.";
            }
        }

        if (IsUnderProtectedRootName(p))
        {
            return "This location is reserved by Windows and is protected.";
        }

        return null;
    }

    public bool IsProtected(string path) => GetModificationBlockReason(path) is not null;

    /// <summary>
    /// True for folders that clean-up scans (duplicates, large files, organisation) skip by default:
    /// every protected location plus AppData.
    /// </summary>
    public bool ShouldSkipByDefault(string directory)
    {
        if (!PathSafety.TryNormalize(directory, out var p))
        {
            return true;
        }

        if (PathSafety.IsDriveRoot(p))
        {
            return false;
        }

        foreach (var root in _roots)
        {
            if (PathSafety.IsSameOrWithin(p, root))
            {
                return true;
            }
        }

        foreach (var skip in _defaultSkips)
        {
            if (PathSafety.IsSameOrWithin(p, skip))
            {
                return true;
            }
        }

        return IsUnderProtectedRootName(p);
    }

    private static bool IsUnderProtectedRootName(string normalizedPath)
    {
        string? root = Path.GetPathRoot(normalizedPath);
        if (root is null)
        {
            return false;
        }

        string rest = normalizedPath[root.Length..].TrimStart('\\');
        int sep = rest.IndexOf('\\');
        string first = sep < 0 ? rest : rest[..sep];
        foreach (var name in RootLevelNames)
        {
            if (string.Equals(first, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
