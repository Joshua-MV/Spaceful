using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Spaceful.Core.Formatting;
using Spaceful.Core.Operations;

namespace Spaceful.App.Infrastructure;

/// <summary>Consistent dialogs. Every destructive action goes through <see cref="ConfirmRecycleAsync"/>.</summary>
public static class Dialogs
{
    private static bool _open;

    public static XamlRoot? Root { get; set; }

    /// <summary>Theme chosen in Settings; dialogs live in a popup layer and must be told explicitly.</summary>
    public static ElementTheme Theme { get; set; } = ElementTheme.Default;

    /// <summary>Creates a TextBlock using a themed style, so colours follow the in-app theme.</summary>
    public static TextBlock Styled(string text, string styleKey) => new()
    {
        Text = text,
        Style = (Style)Application.Current.Resources[styleKey],
    };

    public static ContentDialog Create(string title, object content, string primary, string? close = "Cancel") => new()
    {
        Title = title,
        Content = content,
        PrimaryButtonText = primary,
        CloseButtonText = close,
        DefaultButton = ContentDialogButton.Close,
        XamlRoot = Root,
        RequestedTheme = Theme,
        Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"],
    };

    public static async Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
    {
        if (_open || dialog.XamlRoot is null)
        {
            return ContentDialogResult.None;
        }

        _open = true;
        try
        {
            return await dialog.ShowAsync();
        }
        finally
        {
            _open = false;
        }
    }

    public static async Task<bool> ConfirmAsync(string title, string message, string primary)
    {
        var dialog = Create(title, Styled(message, "SpacefulBodyStyle"), primary);
        dialog.DefaultButton = ContentDialogButton.Primary;
        return await ShowAsync(dialog) == ContentDialogResult.Primary;
    }

    public static Task InfoAsync(string title, string message) =>
        ShowAsync(Create(title, Styled(message, "SpacefulBodyStyle"), "OK", null));

    /// <summary>
    /// Lists exactly what will move to the Recycle Bin and how much space it frees.
    /// Defaults to Cancel so Enter never deletes by accident.
    /// </summary>
    public static async Task<bool> ConfirmRecycleAsync(IReadOnlyList<string> paths, long totalBytes)
    {
        var panel = new StackPanel { Spacing = 12, MaxWidth = 520 };
        panel.Children.Add(Styled(paths.Count == 1
            ? $"This item ({ByteSize.Format(totalBytes)}) will be moved to the Recycle Bin. You can restore it from there."
            : $"These {paths.Count:N0} items ({ByteSize.Format(totalBytes)}) will be moved to the Recycle Bin. You can restore them from there.",
            "SpacefulBodyStyle"));

        var list = new StackPanel { Spacing = 4 };
        foreach (var path in paths.Take(12))
        {
            list.Children.Add(Styled(path, "SpacefulCaptionStyle"));
        }

        if (paths.Count > 12)
        {
            list.Children.Add(Styled($"…and {paths.Count - 12:N0} more", "SpacefulCaptionStyle"));
        }

        panel.Children.Add(new ScrollViewer { Content = list, MaxHeight = 220 });

        var dialog = Create(paths.Count == 1 ? "Move to Recycle Bin?" : $"Move {paths.Count:N0} items to Recycle Bin?", panel, "Move to Recycle Bin");
        return await ShowAsync(dialog) == ContentDialogResult.Primary;
    }

    /// <summary>Explains partial failures without hiding what did succeed.</summary>
    public static Task ReportAsync(string verb, int succeeded, IReadOnlyList<OperationFailure> failures)
    {
        if (failures.Count == 0)
        {
            return Task.CompletedTask;
        }

        var panel = new StackPanel { Spacing = 10, MaxWidth = 520 };
        panel.Children.Add(Styled(succeeded > 0
            ? $"{succeeded:N0} item{(succeeded == 1 ? " was" : "s were")} {verb}. {failures.Count:N0} couldn't be:"
            : $"{failures.Count:N0} item{(failures.Count == 1 ? "" : "s")} couldn't be {verb}:",
            "SpacefulBodyStyle"));

        var list = new StackPanel { Spacing = 8 };
        foreach (var failure in failures.Take(20))
        {
            var row = new StackPanel { Spacing = 1 };
            row.Children.Add(Styled(Path.GetFileName(failure.Path), "SpacefulCellStyle"));
            row.Children.Add(Styled(failure.Reason, "SpacefulSecondaryStyle"));
            list.Children.Add(row);
        }

        panel.Children.Add(new ScrollViewer { Content = list, MaxHeight = 260 });
        return ShowAsync(Create("Some items weren't changed", panel, "OK", null));
    }
}
