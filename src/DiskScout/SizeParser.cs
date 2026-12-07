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

    /// <summary>Like <see cref="TryParse"/>, but falls back to <paramref name="defaultValue"/>.</summary>
    public static long Parse(string sizeStr, long defaultValue = 1024 * 1024) =>
        TryParse(sizeStr, out var bytes) ? bytes : defaultValue;

    /// <summary>
    /// Parses a size such as "500KB", "10MB", "1.5GB" or a plain number of bytes. Fails on an empty
    /// string, an unknown unit ("10XB") and a negative number.
    /// </summary>
    public static bool TryParse(string? sizeStr, out long bytes)
    {
        bytes = 0;
        if (string.IsNullOrWhiteSpace(sizeStr))
            return false;

        sizeStr = sizeStr.Trim().ToUpperInvariant();

        foreach (var (suffix, mult) in Multipliers)
        {
            if (sizeStr.EndsWith(suffix))
            {
                // Same result in every locale: "1.5GB" and "1,5GB" both mean one and a half gigabytes.
                var numStr = sizeStr[..^suffix.Length].Trim().Replace(',', '.');
                if (double.TryParse(numStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double val) &&
                    val >= 0 && val * mult <= long.MaxValue)
                {
                    bytes = (long)(val * mult);
                    return true;
                }
                return false;
            }
        }

        if (long.TryParse(sizeStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out long plain) && plain >= 0)
        {
            bytes = plain;
            return true;
        }

        return false;
    }
}
