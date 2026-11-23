using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Spaceful.App.Controls;

public sealed record Segment(double Value, Brush Fill, string Label);

/// <summary>
/// A thin horizontal bar split into proportional segments over a neutral track.
/// Used for drive capacity and category breakdowns.
/// </summary>
public sealed partial class SegmentBar : Grid
{
    public SegmentBar()
    {
        Height = 8;
        CornerRadius = new CornerRadius(4);
        Loaded += (_, _) => Background = Resolve("SpacefulTrackBrush");
        ActualThemeChanged += (_, _) => Background = Resolve("SpacefulTrackBrush");
    }

    public void SetSegments(IEnumerable<Segment> segments, double total)
    {
        Children.Clear();
        ColumnDefinitions.Clear();
        if (total <= 0)
        {
            return;
        }

        double used = 0;
        int column = 0;
        foreach (var segment in segments.Where(s => s.Value > 0))
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(segment.Value, GridUnitType.Star) });
            var rect = new Border { Background = segment.Fill, Margin = new Thickness(0, 0, 1, 0) };
            ToolTipService.SetToolTip(rect, segment.Label);
            SetColumn(rect, column++);
            Children.Add(rect);
            used += segment.Value;
        }

        if (used < total)
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(total - used, GridUnitType.Star) });
        }
    }

    private Brush Resolve(string key) =>
        new SolidColorBrush(Infrastructure.CategoryBrushes.ThemedColor(key, this, Microsoft.UI.Colors.Gray));
}
