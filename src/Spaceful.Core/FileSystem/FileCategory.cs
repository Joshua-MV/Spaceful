using System.Collections.Frozen;

namespace Spaceful.Core.FileSystem;

/// <summary>Broad, user-facing file categories used for breakdowns and organisation rules.</summary>
public enum FileCategory
{
    Documents,
    Images,
    Video,
    Audio,
    Archives,
    Installers,
    Code,
    Other,

    /// <summary>Program, game and system data, and anything under Windows, Program Files, ProgramData or AppData. Appended last to keep stored history compatible.</summary>
    AppsAndSystem,
}

/// <summary>Maps file extensions to categories and identifies risky executable types.</summary>
public static class FileCategories
{
    public static IReadOnlyList<FileCategory> All { get; } = Enum.GetValues<FileCategory>();

    private static readonly FrozenDictionary<string, FileCategory> Map = Build();

    /// <summary>
    /// Extensions that run code when opened. Spaceful never launches these from scan results;
    /// it offers "Show in Explorer" instead.
    /// </summary>
    private static readonly FrozenSet<string> Executable = new[]
    {
        ".exe", ".com", ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh",
        ".msi", ".msp", ".msix", ".msixbundle", ".appx", ".appxbundle", ".scr", ".pif", ".cpl", ".hta",
        ".lnk", ".url", ".reg", ".jar", ".dll", ".sys", ".application", ".appref-ms", ".gadget", ".inf",
        ".msc", ".scf", ".chm", ".iso", ".img", ".vhd", ".vhdx", ".library-ms", ".settingcontent-ms",
        ".appinstaller", ".diagcab", ".website", ".xll", ".ws", ".mht", ".mhtml", ".xbap", ".mshxml",
        ".lnk", ".ade", ".adp", ".mde", ".mdb", ".accde", ".application", ".ins", ".isp", ".job", ".sct",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static FileCategory FromExtension(string? extension)
    {
        if (string.IsNullOrEmpty(extension))
        {
            return FileCategory.Other;
        }

        return Map.TryGetValue(extension, out var category) ? category : FileCategory.Other;
    }

    public static FileCategory FromFileName(string fileName) => FromExtension(Path.GetExtension(fileName));

    public static bool IsExecutableOrScript(string fileName) =>
        Executable.Contains(Path.GetExtension(fileName));

    public static string DisplayName(FileCategory category) => category switch
    {
        FileCategory.Documents => "Documents",
        FileCategory.Images => "Images",
        FileCategory.Video => "Video",
        FileCategory.Audio => "Audio",
        FileCategory.Archives => "Archives",
        FileCategory.Installers => "Installers & disk images",
        FileCategory.Code => "Code",
        FileCategory.AppsAndSystem => "Apps & system",
        _ => "Other",
    };

    /// <summary>Folder name used when organising files of this category.</summary>
    public static string FolderName(FileCategory category) => category switch
    {
        FileCategory.Installers => "Installers",
        FileCategory.Other => "Other files",
        _ => DisplayName(category),
    };

    private static FrozenDictionary<string, FileCategory> Build()
    {
        var map = new Dictionary<string, FileCategory>(StringComparer.OrdinalIgnoreCase);

        void Add(FileCategory category, params string[] extensions)
        {
            foreach (var ext in extensions)
            {
                map[ext] = category;
            }
        }

        Add(FileCategory.Documents,
            ".pdf", ".doc", ".docx", ".docm", ".dot", ".dotx", ".odt", ".rtf", ".txt", ".md", ".xls", ".xlsx",
            ".xlsm", ".xlsb", ".ods", ".csv", ".tsv", ".ppt", ".pptx", ".pptm", ".odp", ".pages", ".numbers",
            ".key", ".epub", ".mobi", ".xps", ".oxps", ".one", ".tex", ".log", ".msg", ".eml", ".vsd", ".vsdx", ".pub");
        Add(FileCategory.Images,
            ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".gif", ".bmp", ".tif", ".tiff", ".webp", ".heic", ".heif",
            ".avif", ".svg", ".ico", ".raw", ".cr2", ".cr3", ".nef", ".arw", ".dng", ".orf", ".rw2", ".psd",
            ".ai", ".xcf", ".jxl", ".eps");
        Add(FileCategory.Video,
            ".mp4", ".m4v", ".mov", ".avi", ".mkv", ".wmv", ".webm", ".flv", ".mpg", ".mpeg", ".m2ts", ".mts",
            ".3gp", ".vob", ".ogv");
        Add(FileCategory.Audio,
            ".mp3", ".wav", ".flac", ".aac", ".m4a", ".ogg", ".oga", ".opus", ".wma", ".aiff", ".aif", ".alac", ".mid", ".midi");
        Add(FileCategory.Archives,
            ".zip", ".7z", ".rar", ".tar", ".gz", ".tgz", ".bz2", ".xz", ".zst", ".cab", ".lz", ".lzma", ".z");
        Add(FileCategory.Installers,
            ".exe", ".msi", ".msix", ".msixbundle", ".appx", ".appxbundle", ".iso", ".img", ".dmg", ".pkg", ".apk", ".deb", ".rpm");
        Add(FileCategory.AppsAndSystem,
            ".dll", ".sys", ".mui", ".cat", ".manifest", ".pak", ".rpf", ".vpk", ".ucas", ".utoc", ".bundle", ".assets",
            ".wad", ".forge", ".bsa", ".ba2", ".esm", ".pck", ".cache", ".blob", ".pdb", ".lib", ".so", ".dylib",
            ".etl", ".evtx", ".dmp", ".msp", ".ttf", ".otf", ".woff", ".woff2", ".fon");
        Add(FileCategory.Code,
            ".cs", ".csproj", ".sln", ".slnx", ".xaml", ".js", ".mjs", ".ts", ".tsx", ".jsx", ".py", ".java", ".kt",
            ".c", ".h", ".cpp", ".hpp", ".cc", ".go", ".rs", ".rb", ".php", ".swift", ".json", ".xml", ".yaml",
            ".yml", ".toml", ".ini", ".html", ".htm", ".css", ".scss", ".sql", ".sh", ".ps1", ".psm1", ".bat",
            ".cmd", ".lua", ".dart", ".vue", ".svelte", ".ipynb");

        return map.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }
}
