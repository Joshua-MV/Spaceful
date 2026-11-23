using System.Collections.Frozen;

namespace Spaceful.Core.FileSystem;

/// <summary>
/// Folders that belong to tools rather than people: package caches, version control and build
/// output. Removing a "duplicate" or large file from these silently breaks a project, so clean-up
/// scans (duplicates, large files) skip them by default. Storage analysis still counts them.
/// </summary>
public static class DependencyFolders
{
    private static readonly FrozenSet<string> Names = new[]
    {
        "node_modules", "bower_components", "jspm_packages",
        ".git", ".svn", ".hg", ".bzr",
        "__pycache__", ".venv", "venv", ".tox", ".mypy_cache", ".pytest_cache",
        ".gradle", ".m2", ".nuget", ".cargo", ".rustup",
        ".vs", ".idea", ".vscode",
        ".next", ".nuxt", ".svelte-kit", ".turbo", ".parcel-cache",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static bool IsDependencyFolder(string directoryPath) =>
        Names.Contains(Path.GetFileName(directoryPath.TrimEnd('\\', '/')));
}
