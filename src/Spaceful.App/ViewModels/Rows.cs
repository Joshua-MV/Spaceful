using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Spaceful.App.Infrastructure;
using Spaceful.Core.FileSystem;

namespace Spaceful.App.ViewModels;

/// <summary>A folder in a ranked list, with its share of the parent total.</summary>
public sealed record FolderRow(string Name, string Path, long Size, long Files, double Fraction)
{
    public override string ToString() => $"{Name}, {SizeText}";

    public string SizeText => Fmt.Bytes(Size);

    public string FilesText => Fmt.Files(Files);

    public double BarWidth => Math.Max(2, Fraction * 120);
}

public sealed record FileRow(string Name, string Path, long Size, DateTime LastWriteUtc)
{
    public override string ToString() => $"{Name}, {SizeText}";

    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? string.Empty;

    public string SizeText => Fmt.Bytes(Size);

    public string ModifiedText => Fmt.Date(LastWriteUtc);

    public string Glyph => Fmt.FileGlyph(Name);
}

public sealed record CategoryRow(FileCategory Category, long Bytes, long Files, double Fraction, Brush Swatch)
{
    public override string ToString() => $"{Name}, {SizeText}";

    public string Name => FileCategories.DisplayName(Category);

    public string SizeText => Fmt.Bytes(Bytes);

    public string FilesText => Fmt.Files(Files);

    public string PercentText => Fmt.Percent(Fraction);
}

public sealed record ExtensionRow(string Extension, long Bytes, long Files, double Fraction)
{
    public override string ToString() => $"{Name}, {SizeText}";

    public string Name => Extension.Length == 0 ? "No extension" : Extension;

    public string SizeText => Fmt.Bytes(Bytes);

    public string FilesText => Fmt.Files(Files);

    public string PercentText => Fmt.Percent(Fraction);
}

public static class Swatches
{
    /// <summary>Resolves a category colour for the window's current theme.</summary>
    public static Brush For(FileCategory category)
    {
        var context = App.MainWindow.Content as FrameworkElement;
        return context is null ? new SolidColorBrush(Microsoft.UI.Colors.Gray) : CategoryBrushes.BrushFor(category, context);
    }
}
