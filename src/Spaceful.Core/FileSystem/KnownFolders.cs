namespace Spaceful.Core.FileSystem;

/// <summary>Resolves the user's well-known folders through the shell, so redirected folders are honoured.</summary>
public static class KnownFolders
{
    private static readonly Guid DownloadsId = new("374DE290-123F-4565-9164-39C4925E467B");

    public static string UserProfile => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static string Downloads =>
        NativeMethods.TryGetKnownFolder(DownloadsId) ?? Path.Combine(UserProfile, "Downloads");

    public static string Desktop => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

    public static string Documents => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    public static string Pictures => Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);

    public static string Music => Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);

    public static string Videos => Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);

    /// <summary>Quick-access locations shown in the explorer sidebar, skipping any that do not exist.</summary>
    public static IReadOnlyList<(string Name, string Path)> QuickAccess()
    {
        var list = new List<(string, string)>();
        void Add(string name, string path)
        {
            if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
            {
                list.Add((name, path));
            }
        }

        Add("Home", UserProfile);
        Add("Desktop", Desktop);
        Add("Documents", Documents);
        Add("Downloads", Downloads);
        Add("Pictures", Pictures);
        Add("Music", Music);
        Add("Videos", Videos);
        return list;
    }
}
