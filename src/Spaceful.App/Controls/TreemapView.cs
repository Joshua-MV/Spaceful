using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Spaceful.App.Infrastructure;
using Spaceful.Core.Analysis;
using Windows.UI;

namespace Spaceful.App.Controls;

public sealed record TreemapEntry(string Label, long Size, object Tag, bool CanOpen);

/// <summary>
/// Interactive squarified treemap. Rectangles are plain Borders on a Canvas (cheap to render,
/// no per-frame work). Cells are capped and tiny ones merged into "Smaller items" so very large
/// folders stay fast and legible. The ranked lists beside it are the accessible equivalent.
/// </summary>
public sealed partial class TreemapView : Grid
{
    private const int MaxCells = 160;
    private const double Gap = 2;
    private readonly Canvas _canvas = new();
    private IReadOnlyList<TreemapEntry> _entries = [];

    public TreemapView()
    {
        Children.Add(_canvas);
        SizeChanged += (_, _) => Render();
        ActualThemeChanged += (_, _) => Render();
        AutomationProperties.SetName(this, "Storage map");
    }

    /// <summary>Raised when the user opens a cell whose entry has CanOpen = true.</summary>
    public event EventHandler<TreemapEntry>? EntryInvoked;

    /// <summary>Raised when the user clicks a cell that can't be opened (e.g. premium-locked).</summary>
    public event EventHandler<TreemapEntry>? EntryBlocked;

    public void SetEntries(IReadOnlyList<TreemapEntry> entries)
    {
        _entries = entries;
        Render();
    }

    private void Render()
    {
        _canvas.Children.Clear();
        double width = ActualWidth, height = ActualHeight;
        if (width < 20 || height < 20 || _entries.Count == 0)
        {
            return;
        }

        var ordered = _entries.Where(e => e.Size > 0).OrderByDescending(e => e.Size).ToList();
        long total = ordered.Sum(e => e.Size);
        var visible = new List<TreemapEntry>();
        long rest = 0;
        foreach (var entry in ordered)
        {
            // Merge cells too small to see or click into a single "smaller items" cell.
            if (visible.Count >= MaxCells || (double)entry.Size / total < 0.0015)
            {
                rest += entry.Size;
            }
            else
            {
                visible.Add(entry);
            }
        }

        if (rest > 0)
        {
            visible.Add(new TreemapEntry("Smaller items", rest, this, false));
        }

        var layout = Treemap.Layout(visible.Select(v => (v, v.Size)), new TreemapRect(0, 0, width, height));
        var palette = Palette();
        var text = CategoryBrushes.ThemedColor("SpacefulTextPrimaryBrush", this, Color.FromArgb(255, 30, 30, 30));
        bool dark = ActualTheme == ElementTheme.Dark;

        for (int i = 0; i < layout.Count; i++)
        {
            var (entry, size, r) = (layout[i].Item, layout[i].Weight, layout[i].Bounds);
            double w = Math.Max(0, r.Width - Gap), h = Math.Max(0, r.Height - Gap);
            if (w < 1 || h < 1)
            {
                continue;
            }

            bool isRest = ReferenceEquals(entry.Tag, this);
            var baseColor = isRest ? CategoryBrushes.ThemedColor("SpacefulTrackBrush", this, Color.FromArgb(255, 200, 200, 200)) : palette[i % palette.Length];
            var fill = new SolidColorBrush(baseColor);
            var cell = new Border
            {
                Width = w,
                Height = h,
                Background = fill,
                CornerRadius = new CornerRadius(w > 12 && h > 12 ? 4 : 1),
                Padding = new Thickness(10, 8, 8, 6),
            };
            Canvas.SetLeft(cell, r.X + Gap / 2);
            Canvas.SetTop(cell, r.Y + Gap / 2);

            string percent = Fmt.Percent((double)size / total);
            string tip = $"{entry.Label}\n{Fmt.Bytes(size)} · {percent}" + (entry.CanOpen ? "\nClick to open" : string.Empty);
            ToolTipService.SetToolTip(cell, tip);
            AutomationProperties.SetName(cell, $"{entry.Label}, {Fmt.Bytes(size)}, {percent}");

            if (w > 76 && h > 38)
            {
                var labelColor = isRest ? text : (dark ? Color.FromArgb(255, 0x16, 0x16, 0x17) : Color.FromArgb(255, 0xFC, 0xFB, 0xFA));
                var stack = new StackPanel { Spacing = 1 };
                stack.Children.Add(new TextBlock
                {
                    Text = entry.Label,
                    FontSize = 13,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = new SolidColorBrush(labelColor),
                });
                if (h > 56)
                {
                    stack.Children.Add(new TextBlock
                    {
                        Text = Fmt.Bytes(size),
                        FontSize = 12,
                        Foreground = new SolidColorBrush(labelColor) { Opacity = 0.82 },
                    });
                }

                cell.Child = stack;
            }

            if (!isRest)
            {
                cell.PointerEntered += (_, _) => cell.Opacity = 0.86;
                cell.PointerExited += (_, _) => cell.Opacity = 1;
                cell.Tapped += (_, e) =>
                {
                    e.Handled = true;
                    if (entry.CanOpen)
                    {
                        EntryInvoked?.Invoke(this, entry);
                    }
                    else
                    {
                        EntryBlocked?.Invoke(this, entry);
                    }
                };
            }

            _canvas.Children.Add(cell);
        }
    }

    /// <summary>A restrained, ordered palette: muted tones that stay distinguishable side by side.</summary>
    private Color[] Palette()
    {
        bool dark = ActualTheme == ElementTheme.Dark;
        string[] hex = dark
            ? ["#7DB8A3", "#8EA3B8", "#C99A7E", "#B9A983", "#9C8FB0", "#88AE8F", "#B58C9C", "#8FB3B8", "#A8A091", "#C2B08A"]
            : ["#4E8C79", "#62788F", "#B07B60", "#A08D5E", "#7D7093", "#6A9271", "#9A6A7C", "#5F9095", "#8A8274", "#A8925E"];
        return hex.Select(Parse).ToArray();
    }

    private static Color Parse(string hex) => Color.FromArgb(
        255,
        Convert.ToByte(hex.Substring(1, 2), 16),
        Convert.ToByte(hex.Substring(3, 2), 16),
        Convert.ToByte(hex.Substring(5, 2), 16));
}
