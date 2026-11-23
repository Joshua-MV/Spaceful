using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Spaceful.Core.FileSystem;
using Windows.UI;

namespace Spaceful.App.Infrastructure;

/// <summary>Resolves the themed category colours defined in Theme.xaml.</summary>
public static class CategoryBrushes
{
    public static Color ColorFor(FileCategory category, FrameworkElement context)
    {
        string key = $"Cat{category}Color";
        if (TryLookup(context, key, out var value) && value is Color c)
        {
            return c;
        }

        return Color.FromArgb(255, 0x9A, 0x96, 0x90);
    }

    public static SolidColorBrush BrushFor(FileCategory category, FrameworkElement context) => new(ColorFor(category, context));

    public static Color ThemedColor(string key, FrameworkElement context, Color fallback) =>
        TryLookup(context, key, out var value) ? value switch
        {
            Color c => c,
            SolidColorBrush b => b.Color,
            _ => fallback,
        } : fallback;

    /// <summary>Looks up a resource honouring the element's actual theme (not just the app theme).</summary>
    public static bool TryLookup(FrameworkElement context, string key, out object? value)
    {
        value = null;
        var theme = context.ActualTheme == ElementTheme.Dark ? "Dark" : "Light";
        foreach (var dictionary in EnumerateDictionaries(Application.Current.Resources))
        {
            if (dictionary.ThemeDictionaries.TryGetValue(theme, out var themed) &&
                themed is ResourceDictionary td && td.TryGetValue(key, out value))
            {
                return true;
            }
        }

        return Application.Current.Resources.TryGetValue(key, out value);
    }

    private static IEnumerable<ResourceDictionary> EnumerateDictionaries(ResourceDictionary root)
    {
        yield return root;
        foreach (var merged in root.MergedDictionaries)
        {
            foreach (var d in EnumerateDictionaries(merged))
            {
                yield return d;
            }
        }
    }
}
