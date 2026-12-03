using System.Globalization;

namespace DiskScout;

public static class SizeParser
{
    private static readonly (string Suffix, long Multiplier)[] Multipliers =
    [
        ("TB", 1024L * 1024 * 1024 * 1024),
        ("GB", 1024L * 1024 * 1024),
        ("MB", 1024L * 1024),
        ("KB", 1024L),
        ("B", 1L)
    ];

    public static long Parse(string sizeStr, long defaultValue = 1024 * 1024)
    {
        if (string.IsNullOrWhiteSpace(sizeStr))
            return defaultValue;

        sizeStr = sizeStr.Trim().ToUpperInvariant();

        foreach (var (suffix, mult) in Multipliers)
        {
            if (sizeStr.EndsWith(suffix))
            {
                // Same result in every locale: "1.5GB" and "1,5GB" both mean one and a half gigabytes.
                var numStr = sizeStr[..^suffix.Length].Trim().Replace(',', '.');
                if (double.TryParse(numStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double val))
                    return (long)(val * mult);
            }
        }

        if (long.TryParse(sizeStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out long bytes))
            return bytes;

        return defaultValue;
    }
}
