namespace Spaceful.Core.FileSystem;

/// <summary>
/// Path validation used before any path is scanned, displayed as a target, or modified.
/// All comparisons are ordinal and case-insensitive, matching NTFS semantics.
/// </summary>
public static class PathSafety
{
    private static readonly char[] Separators = ['\\', '/'];

    /// <summary>
    /// Validates and normalises a user- or system-supplied path. Rejects relative paths,
    /// device namespace paths (\\.\), invalid characters and anything that fails to resolve.
    /// "..", "." and duplicate separators are resolved so later containment checks cannot be
    /// bypassed by traversal sequences.
    /// </summary>
    public static bool TryNormalize(string? path, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(path) || path.Length > 32_000)
        {
            return false;
        }

        if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || path.Contains('"'))
        {
            return false;
        }

        // Device namespace (\\.\PhysicalDrive0, \\?\GLOBALROOT, \\.\pipe\…) is never a valid target.
        if (path.StartsWith(@"\\.\", StringComparison.Ordinal) ||
            path.StartsWith(@"//./", StringComparison.Ordinal) ||
            path.StartsWith(@"\\?\GLOBALROOT", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith(@"\??\", StringComparison.Ordinal))
        {
            return false;
        }

        // Strip the long-path prefix so containment checks compare like with like.
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            path = @"\\" + path[8..];
        }
        else if (path.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            path = path[4..];
        }

        if (!Path.IsPathFullyQualified(path))
        {
            return false;
        }

        try
        {
            normalized = TrimTrailingSeparator(Path.GetFullPath(path));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
        {
            normalized = string.Empty;
            return false;
        }

        // Alternate data streams (file.txt:hidden) are not supported targets.
        int colon = normalized.IndexOf(':', 2);
        return colon < 0;
    }

    public static string Normalize(string path) =>
        TryNormalize(path, out var normalized)
            ? normalized
            : throw new ArgumentException("The path is not a valid, fully qualified local path.", nameof(path));

    /// <summary>Removes a trailing separator unless the path is a root ("C:\").</summary>
    public static string TrimTrailingSeparator(string path)
    {
        string? root = Path.GetPathRoot(path);
        if (root is not null && path.Length <= root.Length)
        {
            return root.Length == 2 && root[1] == ':' ? root + "\\" : root;
        }

        return path.TrimEnd(Separators);
    }

    /// <summary>True when <paramref name="path"/> equals <paramref name="root"/> or is a descendant of it.</summary>
    public static bool IsSameOrWithin(string path, string root)
    {
        if (!TryNormalize(path, out var p) || !TryNormalize(root, out var r))
        {
            return false;
        }

        if (string.Equals(p, r, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string prefix = r.EndsWith('\\') ? r : r + "\\";
        return p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsStrictlyWithin(string path, string root) =>
        IsSameOrWithin(path, root) &&
        !string.Equals(Normalize(path), Normalize(root), StringComparison.OrdinalIgnoreCase);

    public static bool IsDriveRoot(string path)
    {
        if (!TryNormalize(path, out var p))
        {
            return false;
        }

        string? root = Path.GetPathRoot(p);
        return root is not null && string.Equals(TrimTrailingSeparator(root), p, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when a single path segment is a safe file or folder name (no separators or traversal).</summary>
    public static bool IsSafeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or "..")
        {
            return false;
        }

        return name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name.IndexOfAny(Separators) < 0;
    }
}
