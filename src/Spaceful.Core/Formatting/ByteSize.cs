using System.Globalization;

namespace Spaceful.Core.Formatting;

/// <summary>How byte counts are presented to the user.</summary>
public enum SizeUnitSystem
{
    /// <summary>1 KB = 1024 bytes. Matches Windows Explorer.</summary>
    Binary,

    /// <summary>1 KB = 1000 bytes. Matches drive manufacturers and macOS.</summary>
    Decimal,
}

/// <summary>Human-readable byte formatting.</summary>
public static class ByteSize
{
    private static readonly string[] Units = ["bytes", "KB", "MB", "GB", "TB", "PB"];

    /// <summary>The unit system used by <see cref="Format(long)"/>. Set from user settings at start-up.</summary>
    public static SizeUnitSystem DefaultSystem { get; set; } = SizeUnitSystem.Binary;

    public static string Format(long bytes) => Format(bytes, DefaultSystem);

    public static string Format(long bytes, SizeUnitSystem system)
    {
        if (bytes < 0)
        {
            return "—";
        }

        double step = system == SizeUnitSystem.Binary ? 1024d : 1000d;
        if (bytes < step)
        {
            return bytes == 1 ? "1 byte" : bytes.ToString("N0", CultureInfo.CurrentCulture) + " bytes";
        }

        double value = bytes;
        int unit = 0;
        while (value >= step && unit < Units.Length - 1)
        {
            value /= step;
            unit++;
        }

        // Three significant figures reads best: 9.87 GB, 98.7 GB, 987 GB.
        string format = value >= 100 ? "0" : value >= 10 ? "0.0" : "0.00";
        return value.ToString(format, CultureInfo.CurrentCulture) + " " + Units[unit];
    }

    /// <summary>Converts megabytes in the current unit system to bytes.</summary>
    public static long FromMegabytes(double megabytes, SizeUnitSystem system)
    {
        double factor = system == SizeUnitSystem.Binary ? 1024d * 1024d : 1000d * 1000d;
        return (long)Math.Round(megabytes * factor);
    }

    public static long FromMegabytes(double megabytes) => FromMegabytes(megabytes, DefaultSystem);
}
