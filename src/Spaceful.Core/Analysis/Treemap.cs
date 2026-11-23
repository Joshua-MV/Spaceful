namespace Spaceful.Core.Analysis;

public readonly record struct TreemapRect(double X, double Y, double Width, double Height)
{
    public double Area => Width * Height;
}

public readonly record struct TreemapItem<T>(T Item, long Weight, TreemapRect Bounds);

/// <summary>
/// Squarified treemap layout (Bruls, Huizing &amp; van Wijk, 2000). Produces rectangles whose areas
/// are proportional to their weights while keeping aspect ratios close to 1 for legibility.
/// </summary>
public static class Treemap
{
    public static List<TreemapItem<T>> Layout<T>(IEnumerable<(T Item, long Weight)> items, TreemapRect bounds)
    {
        var input = items.Where(i => i.Weight > 0).OrderByDescending(i => i.Weight).ToList();
        var output = new List<TreemapItem<T>>(input.Count);
        if (input.Count == 0 || bounds.Width <= 0 || bounds.Height <= 0)
        {
            return output;
        }

        double total = input.Sum(i => (double)i.Weight);
        double scale = bounds.Area / total;
        var areas = input.Select(i => i.Weight * scale).ToList();

        var rect = bounds;
        int start = 0;
        while (start < input.Count)
        {
            double side = Math.Min(rect.Width, rect.Height);
            int end = start + 1;
            double rowSum = areas[start];
            double worst = Worst(areas, start, end, rowSum, side);

            while (end < input.Count)
            {
                double nextSum = rowSum + areas[end];
                double nextWorst = Worst(areas, start, end + 1, nextSum, side);
                if (nextWorst > worst)
                {
                    break;
                }

                rowSum = nextSum;
                worst = nextWorst;
                end++;
            }

            rect = PlaceRow(input, areas, start, end, rowSum, rect, output);
            start = end;
        }

        return output;
    }

    private static double Worst(List<double> areas, int start, int end, double sum, double side)
    {
        double max = double.MinValue, min = double.MaxValue;
        for (int i = start; i < end; i++)
        {
            max = Math.Max(max, areas[i]);
            min = Math.Min(min, areas[i]);
        }

        double s2 = side * side;
        double sum2 = sum * sum;
        return Math.Max(s2 * max / sum2, sum2 / (s2 * min));
    }

    private static TreemapRect PlaceRow<T>(
        List<(T Item, long Weight)> input, List<double> areas, int start, int end, double rowSum,
        TreemapRect rect, List<TreemapItem<T>> output)
    {
        bool horizontal = rect.Width >= rect.Height; // lay the row along the shorter side
        if (horizontal)
        {
            double width = rect.Height > 0 ? rowSum / rect.Height : 0;
            double y = rect.Y;
            for (int i = start; i < end; i++)
            {
                double h = width > 0 ? areas[i] / width : 0;
                output.Add(new TreemapItem<T>(input[i].Item, input[i].Weight, new TreemapRect(rect.X, y, width, h)));
                y += h;
            }

            return new TreemapRect(rect.X + width, rect.Y, Math.Max(0, rect.Width - width), rect.Height);
        }
        else
        {
            double height = rect.Width > 0 ? rowSum / rect.Width : 0;
            double x = rect.X;
            for (int i = start; i < end; i++)
            {
                double w = height > 0 ? areas[i] / height : 0;
                output.Add(new TreemapItem<T>(input[i].Item, input[i].Weight, new TreemapRect(x, rect.Y, w, height)));
                x += w;
            }

            return new TreemapRect(rect.X, rect.Y + height, rect.Width, Math.Max(0, rect.Height - height));
        }
    }
}
