using System.Globalization;
using Microsoft.UI.Xaml;
using Spaceful.Core.FileSystem;
using Spaceful.Core.Formatting;

namespace Spaceful.App.Infrastructure;

/// <summary>Formatting helpers callable from x:Bind function bindings.</summary>
public static class Fmt
{
    public static string Bytes(long bytes) => ByteSize.Format(bytes);

    public static string Count(long count) => count.ToString("N0", CultureInfo.CurrentCulture);

    public static string Files(long count) => count == 1 ? "1 file" : $"{Count(count)} files";

    public static string Folders(long count) => count == 1 ? "1 folder" : $"{Count(count)} folders";

    public static string Date(DateTime utc) =>
        utc == DateTime.MinValue ? "—" : utc.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture);

    public static string DateAndTime(DateTime utc) =>
        utc == System.DateTime.MinValue ? "—" : utc.ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.CurrentCulture);

    /// <summary>"Just now", "5 minutes ago", "Yesterday", "3 days ago", then a date.</summary>
    public static string Relative(DateTime utc)
    {
        var span = System.DateTime.UtcNow - utc;
        if (span < TimeSpan.FromMinutes(1)) return "Just now";
        if (span < TimeSpan.FromHours(1)) return $"{(int)span.TotalMinutes} min ago";
        if (span < TimeSpan.FromDays(1)) return $"{(int)span.TotalHours} h ago";
        if (span < TimeSpan.FromDays(2)) return "Yesterday";
        if (span < TimeSpan.FromDays(7)) return $"{(int)span.TotalDays} days ago";
        return Date(utc);
    }

    /// <summary><see cref="Relative"/> for use mid-sentence ("analysed just now").</summary>
    public static string RelativeLower(DateTime utc)
    {
        string text = Relative(utc);
        return text.Length > 0 && char.IsUpper(text[0]) && !char.IsDigit(text[0]) && text != Date(utc)
            ? char.ToLower(text[0], CultureInfo.CurrentCulture) + text[1..]
            : text;
    }

    public static string Duration(TimeSpan span) =>
        span.TotalSeconds < 1 ? "under a second" :
        span.TotalMinutes < 1 ? $"{span.TotalSeconds:0.#} seconds" :
        $"{(int)span.TotalMinutes} min {span.Seconds} s";

    public static string Percent(double fraction) => fraction.ToString("P0", CultureInfo.CurrentCulture);

    public static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility Hide(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    public static Visibility ShowIfAny(int count) => count > 0 ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility ShowIfNone(int count) => count == 0 ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility ShowIfText(string? text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;

    public static bool Not(bool value) => !value;

    public static string CategoryName(FileCategory category) => FileCategories.DisplayName(category);

    public static string FolderOf(string path) => System.IO.Path.GetDirectoryName(path) ?? path;

    /// <summary>Segoe Fluent Icons glyph for a file, by category.</summary>
    public static string FileGlyph(string name) => CategoryGlyph(FileCategories.FromFileName(name));

    public static string CategoryGlyph(FileCategory category) => category switch
    {
        FileCategory.Documents => "",
        FileCategory.Images => "",
        FileCategory.Video => "",
        FileCategory.Audio => "",
        FileCategory.Archives => "",
        FileCategory.Installers => "",
        FileCategory.Code => "",
        FileCategory.AppsAndSystem => "",
        _ => "",
    };

    public const string FolderGlyph = "";
}
